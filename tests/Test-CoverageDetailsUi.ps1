#Requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$VisualStudioDirectory,
    [string]$Configuration = 'Release',
    [string]$ResultsDirectory = 'TestResults',
    [string]$ReportPathMappings = ''
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$bench = Join-Path $root 'test-bench'
$client = Join-Path $root "src/bin/$Configuration/net481/NeoTest.dll"
$worker = Join-Path $root "worker/bin/$Configuration/net11.0/NeoTest.Worker.dll"
if (!(Get-ChildItem -LiteralPath (Join-Path $bench $ResultsDirectory) -Recurse -File -Filter '*.xml' -ErrorAction SilentlyContinue)) {
    throw 'Generate a test-bench coverage report before running the UI check.'
}

$start = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source, ('"' + $worker + '"'))
$start.UseShellExecute = $false
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
$start.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
$process = [Diagnostics.Process]::Start($start)
$snapshotPath = Join-Path $root "test-bench/obj/coverage-ui-$([Guid]::NewGuid()).json"
try {
    $process.StandardInput.WriteLine((@{
        Action = 'configure'; Revision = 1; SolutionDirectory = $bench; ResultsDirectory = $ResultsDirectory
        ReportPathMappings = $ReportPathMappings; DiffBaseReference = 'HEAD'; ParallelTestResultWindowSeconds = 15
    } | ConvertTo-Json -Compress))
    $process.StandardInput.Flush()
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        $read = $process.StandardOutput.ReadLineAsync()
        if (!$read.Wait([Math]::Max(1, ($deadline - [DateTime]::UtcNow).TotalMilliseconds)) -or !$read.Result) {
            throw 'Neo-Test did not return a coverage snapshot from the bench reports.'
        }
        $line = $read.Result
        $snapshot = $line | ConvertFrom-Json
    } while ($null -eq $snapshot.Results)
    Set-Content -LiteralPath $snapshotPath -Value $line -Encoding utf8

    # Load the production controls in an STA Windows PowerShell process on .NET Framework.
    $probePath = (Join-Path $PSScriptRoot 'CoverageDetailsUiProbe.ps1').Replace("'", "''")
    $arguments = @($client, $snapshotPath, $VisualStudioDirectory, $bench) |
        ForEach-Object { "'" + $_.Replace("'", "''") + "'" }
    $command = "try { & ([scriptblock]::Create([IO.File]::ReadAllText('$probePath'))) " + ($arguments -join ' ') + ' } catch { [Console]::Error.WriteLine($_.Exception.ToString()); [Console]::Error.WriteLine($_.ScriptStackTrace); exit 1 }'
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($command))
    & powershell.exe -NoProfile -NonInteractive -STA -EncodedCommand $encoded
    if ($LASTEXITCODE -ne 0) { throw 'The coverage UI verification failed.' }
} finally {
    $process.StandardInput.Close()
    if (!$process.WaitForExit(5000)) { $process.Kill() }
    $process.Dispose()
    if ([IO.File]::Exists($snapshotPath)) { [IO.File]::Delete($snapshotPath) }
}
