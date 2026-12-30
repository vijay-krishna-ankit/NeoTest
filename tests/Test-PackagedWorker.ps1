param([string]$Configuration = 'Release')

$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\worker\obj\smoke-$([Guid]::NewGuid())"))
$vsix = Join-Path $PSScriptRoot "..\src\bin\$Configuration\net481\Neo-Test.vsix"
$package = Join-Path $root 'package'
$solution = Join-Path $root 'solution'
$results = Join-Path $solution 'TestResults'
$null = New-Item -ItemType Directory -Path $results -Force
$process = $null

function Assert-Worker([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw $Message }
}

function Send-Worker($Request) {
    $json = $Request | ConvertTo-Json -Compress -Depth 6
    Write-Verbose $json
    $process.StandardInput.WriteLine($json)
    $process.StandardInput.Flush()
}

function Read-Worker([scriptblock]$Match) {
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    do {
        $line = $process.StandardOutput.ReadLineAsync()
        if (!$line.Wait([Math]::Max(1, ($deadline - [DateTime]::UtcNow).TotalMilliseconds))) {
            throw 'Timed out waiting for the worker.'
        }
        if ($null -eq $line.Result) { throw "Worker closed its output. $($process.StandardError.ReadToEnd())" }
        $update = $line.Result | ConvertFrom-Json
        if ($null -ne $update.Status) { Write-Verbose $update.Status }
        if (& $Match $update) {
            $script:lastMatchingJson = $line.Result
            return $update
        }
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'The worker did not produce the expected update.'
}

try {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path $vsix).Path, $package)
    $worker = Join-Path $package 'Worker\NeoTest.Worker.dll'
    $runtime = Get-Content (Join-Path $package 'Worker\NeoTest.Worker.runtimeconfig.json') -Raw | ConvertFrom-Json
    Assert-Worker ($runtime.runtimeOptions.tfm -eq 'net11.0') 'The packaged worker does not target .NET 11.'
    Assert-Worker (Test-Path (Join-Path $package 'NeoTest.pkgdef')) 'The VSIX is missing its in-process package registration.'
    [xml]$manifest = Get-Content (Join-Path $package 'extension.vsixmanifest') -Raw
    Assert-Worker ($manifest.PackageManifest.Assets.Asset.Type -contains 'Microsoft.VisualStudio.MefComponent') 'The VSIX does not register its editor margins.'
    $settings = Get-Content (Join-Path $package 'registration.json') -Raw | ConvertFrom-Json
    $packageRegistration = Get-Content (Join-Path $package 'NeoTest.pkgdef') -Raw
    Assert-Worker ($packageRegistration.Contains('"CodeBase"="$PackageFolder$\NeoTest.dll"')) 'Visual Studio must be able to locate NeoTest.dll in the installed VSIX.'
    Assert-Worker ($settings.categories.neoTest.title -eq 'Neo-Test' -and $packageRegistration.Contains('\SettingsManifests\')) 'The VSIX is missing its Unified Settings registration.'
    Assert-Worker ($packageRegistration.Contains('\SettingsObservers\') -and !$packageRegistration.Contains('\ToolsOptionsPages\')) 'The VSIX must register the Unified Settings observer without a legacy options page.'

    $source = Join-Path $solution 'Sample.cs'
    $test = Join-Path $solution 'SampleTest.cs'
    Set-Content -LiteralPath $source -Value @('// one', '// two')
    Set-Content -LiteralPath $test -Value '// test'
    git -C $solution init -q
    git -C $solution add Sample.cs
    git -C $solution -c user.name=NeoTest -c user.email=neotest@example.invalid -c commit.gpgsign=false commit -qm initial
    Assert-Worker ($LASTEXITCODE -eq 0) 'Could not create the Git fixture.'
    Set-Content -LiteralPath $source -Value @('// one', '// changed')
    Set-Content (Join-Path $results 'a.cobertura.xml') '<coverage><class filename="X:/agent/Sample.cs"><line number="1" hits="3" branch="true" condition-coverage="50% (1/2)"/><line number="2" hits="0"/></class><class filename="X:/agent/Skip.g.cs"><line number="1" hits="1"/></class></coverage>'
    Set-Content (Join-Path $results 'b.opencover.xml') '<CoverageSession><File uid="1" fullPath="X:/agent/Sample.cs"/><SequencePoint fileid="1" sl="1" vc="7"/><BranchPoint fileid="1" sl="1" vc="1"/></CoverageSession>'
    Set-Content (Join-Path $results 'c.trx') @"
<TestRun><UnitTestResult outcome="Failed" testName="Fixture"><StackTrace>
   at Sample in X:/agent/Sample.cs:line 2
   at SampleTest in X:/agent/SampleTest.cs:line 1
</StackTrace></UnitTestResult></TestRun>
"@

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = [Diagnostics.ProcessStartInfo]::new((Get-Command dotnet).Source, ('"' + $worker + '"'))
    $process.StartInfo.UseShellExecute = $false
    $process.StartInfo.CreateNoWindow = $true
    $process.StartInfo.RedirectStandardInput = $true
    $process.StartInfo.StandardInputEncoding = [Text.UTF8Encoding]::new($false)
    $process.StartInfo.RedirectStandardOutput = $true
    $process.StartInfo.RedirectStandardError = $true
    $process.StartInfo.StandardOutputEncoding = [Text.Encoding]::UTF8
    $null = $process.Start()
    $workerSettings = @{
        Action = 'configure'; SolutionDirectory = $solution; ResultsDirectory = 'TestResults'
        ReportPathMappings = "X:/agent=>$solution"; Revision = 1
        ParallelTestResultWindowSeconds = 15; RetainMissingResultsSeconds = 2
        ExcludeGeneratedFiles = $true; GeneratedFilePatterns = '*.g.cs'
        DiffBaseReference = 'HEAD'; MinimumSolutionLineCoverage = 75
    }
    Send-Worker $workerSettings
    $initial = Read-Worker { param($u) $null -ne $u.Results }
    $summary = $initial.Results.PSObject.Properties[$source].Value
    Assert-Worker ($summary.Covered -contains 1 -and $summary.Reportable -contains 2 -and $summary.Failed -contains 2) 'Coverage or failure markers were lost.'
    Assert-Worker ($summary.LineHits.'1' -eq 7 -and $summary.Branches.'1'.Total -eq 2) 'Coverage reports did not merge their hits and branches.'
    Assert-Worker ($summary.FailureNavigation.'2'.TestPath -eq $test) 'Failed marker did not retain its navigation target.'
    Assert-Worker ($null -eq $initial.Results.PSObject.Properties[(Join-Path $solution 'Skip.g.cs')]) 'Generated file filtering was lost.'
    Assert-Worker ($initial.ChangedLines.PSObject.Properties[$source].Value -contains 2) 'Git changed lines were not returned.'
    Assert-Worker ($initial.Status -like '*Quality gates failed*') 'Expected the solution quality gate to fail.'

    # Windows PowerShell loads the packaged client on .NET Framework and reads the worker's actual JSON.
    $payload = Join-Path $root 'snapshot.json'
    Set-Content -LiteralPath $payload -Value $lastMatchingJson -Encoding utf8
    $frameworkProbe = @'
param([string]$Client, [string]$Payload, [string]$Source)
$ErrorActionPreference = 'Stop'
$assembly = [Reflection.Assembly]::LoadFrom($Client)
$hasMenu = $assembly.GetManifestResourceNames() -contains 'Menus.ctmenu'
foreach ($name in $assembly.GetManifestResourceNames() | Where-Object { $_ -like '*.resources' }) {
    $reader = [Resources.ResourceReader]::new($assembly.GetManifestResourceStream($name))
    try { $hasMenu = $hasMenu -or ($reader.GetEnumerator() | Where-Object Key -eq 'Menus.ctmenu') }
    finally { $reader.Dispose() }
}
if (!$hasMenu) { throw 'The packaged NeoTest.dll is missing its Visual Studio menu resource.' }
$protocol = $assembly.GetType('CodeCoverage.WorkerProtocol', $true)
$update = $assembly.GetType('CodeCoverage.WorkerUpdate', $true)
$read = $protocol.GetMethod('Read').MakeGenericMethod($update)
$snapshot = $read.Invoke($null, @([IO.File]::ReadAllText($Payload)))
if (!$snapshot.Results[$Source].Failed.Contains(2) -or $snapshot.Results[$Source].LineHits[1] -ne 7) {
    throw 'The .NET Framework client could not read the worker snapshot.'
}
'@
    $arguments = @((Join-Path $package 'NeoTest.dll'), $payload, $source) |
        ForEach-Object { "'" + $_.Replace("'", "''") + "'" }
    & powershell.exe -NoProfile -NonInteractive -Command ("& { $frameworkProbe } " + ($arguments -join ' '))
    Assert-Worker ($LASTEXITCODE -eq 0) 'The packaged .NET Framework client failed the snapshot compatibility check.'

    $workerSettings.Revision++
    $workerSettings.MinimumSolutionLineCoverage = 40
    Send-Worker $workerSettings
    $null = Read-Worker { param($u) $u.Revision -eq 2 -and $u.Status -like '*Quality gates passed*' }
    foreach ($extension in 'csv', 'md', 'html') {
        $output = Join-Path $root "coverage.$extension"
        Send-Worker @{ Action = 'export'; ExportPath = $output; ExportFiles = @(@{
            Path = $source; CoveredLines = 1; TotalLines = 2; CoveredBranches = 1; TotalBranches = 2
        }) }
        $null = Read-Worker { param($u) $u.Status -like 'Coverage report exported*' }
        Assert-Worker ((Get-Content $output -Raw) -like '*Sample.cs*') "Missing coverage rows in $extension export."
    }

    Send-Worker @{ Action = 'run'; SolutionDirectory = $solution; TestCommand = 'echo ##NEOTEST_PROGRESS## 0/2 & echo ##NEOTEST_PROGRESS## 1/2 & echo ##NEOTEST_PROGRESS## 2/2 & exit /b 0'; TestCommandTimeoutSeconds = 5 }
    $null = Read-Worker { param($u) $u.CompletedTests -eq 0 -and $u.TotalTests -eq 2 }
    $null = Read-Worker { param($u) $u.CompletedTests -eq 1 -and $u.TotalTests -eq 2 }
    $null = Read-Worker { param($u) $u.CompletedTests -eq 2 -and $u.TotalTests -eq 2 }
    $successUpdate = Read-Worker { param($u) $u.Status -eq 'Test command completed.' }
    Assert-Worker ($successUpdate.IsTestRunning -eq $false -and $successUpdate.TestRunStatus -eq $successUpdate.Status) 'Completed command did not end its run progress.'
    Send-Worker @{ Action = 'run'; SolutionDirectory = $solution; TestCommand = 'echo smoke & exit /b 3'; TestCommandTimeoutSeconds = 5 }
    $failureUpdate = Read-Worker { param($u) $u.Status -like 'Test command exited with code 3.*smoke*' }
    Assert-Worker ($failureUpdate.TestRunStatus -eq $failureUpdate.Status -and $failureUpdate.IsTestRunning -eq $false) 'Failed command did not end its run progress.'
    $slowCommand = 'powershell.exe -NoProfile -NonInteractive -Command "Write-Output live-progress; Start-Sleep -Seconds 20"'
    Send-Worker @{ Action = 'run'; SolutionDirectory = $solution; TestCommand = $slowCommand; TestCommandTimeoutSeconds = 25 }
    $runningUpdate = Read-Worker { param($u) $u.Status -like 'Running configured test command*' }
    Assert-Worker ($runningUpdate.IsTestRunning -eq $true -and $runningUpdate.TestRunStatus -eq $runningUpdate.Status) 'Running command did not publish progress state.'
    $null = Read-Worker { param($u) $u.TestRunOutput -eq 'live-progress' }
    Send-Worker @{ Action = 'cancel' }
    $cancelUpdate = Read-Worker { param($u) $u.Status -like 'The configured test command was cancelled*' }
    Assert-Worker ($cancelUpdate.IsTestRunning -eq $false) 'Cancelled command did not stop its progress indicator.'
    Send-Worker @{ Action = 'run'; SolutionDirectory = $solution; TestCommand = $slowCommand; TestCommandTimeoutSeconds = 1 }
    $null = Read-Worker { param($u) $u.Status -like 'The configured test command timed out*' }

    Send-Worker @{ Action = 'refresh' }
    $null = Read-Worker { param($u) $u.Status -like 'Loaded 2 coverage report(s)*' }
    Remove-Item -LiteralPath (Join-Path $results 'a.cobertura.xml'), (Join-Path $results 'b.opencover.xml')
    $null = Read-Worker { param($u) $u.Status -like 'Coverage reports were removed; retaining*' }
    $null = Read-Worker { param($u) $u.Status -like 'No supported coverage report*' -and $null -ne $u.Results }
    $process.StandardInput.Close()
    Assert-Worker ($process.WaitForExit(5000) -and $process.ExitCode -eq 0) 'Worker failed to exit cleanly after stdin closed.'
    Write-Output 'Packaged worker smoke test passed.'
}
finally {
    if ($null -ne $process) {
        if (!$process.HasExited) { $process.Kill() }
        $process.Dispose()
    }
    $resolvedRoot = (Resolve-Path -LiteralPath $root).Path
    $scratchDirectory = (Resolve-Path (Join-Path $PSScriptRoot '..\worker\obj')).Path
    if ($resolvedRoot.StartsWith($scratchDirectory + '\smoke-', [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
    }
}
