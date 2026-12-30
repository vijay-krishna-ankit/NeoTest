#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Full', 'Smoke', 'Failure', 'Slow', 'Clear')]
    [string]$Scenario = 'Full',
    [ValidateSet('Both', 'Cobertura', 'OpenCover')]
    [string]$Format = 'Both',
    [ValidateSet('TestResults', 'AlternateResults')]
    [string]$ResultsDirectory = 'TestResults',
    [ValidateSet('Primary', 'Secondary')]
    [string]$Slot = 'Primary',
    [string]$File,
    [switch]$RemotePaths,
    [ValidateRange(0, 600)]
    [int]$DelaySeconds = 0,
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Bench.Tests/Bench.Tests.csproj'
$published = Join-Path $PSScriptRoot "$ResultsDirectory/NeoTestBench"
$suffixes = 'cobertura.xml', 'opencover.xml', 'trx'

if ($Scenario -eq 'Clear') {
    foreach ($name in 'Primary', 'Secondary') {
        foreach ($suffix in $suffixes) {
            $report = Join-Path $published "$name.$suffix"
            if (Test-Path -LiteralPath $report -PathType Leaf) {
                Remove-Item -LiteralPath $report
            }
        }
    }
    return
}

$filter = switch ($Scenario) {
    'Full' { 'TestCategory=Smoke|TestCategory=Full' }
    'Smoke' { 'TestCategory=Smoke' }
    'Failure' { 'TestCategory=Smoke|TestCategory=IntentionalFailure' }
    'Slow' { 'TestCategory=LongRunning' }
}

if ($File) {
    $category = switch ([IO.Path]::GetFileName($File)) {
        'DiscountCalculator.cs' { 'DiscountCalculator' }
        'StockReservation.cs' { 'StockReservation' }
        'ReceiptLabels.g.cs' { 'ReceiptLabels' }
        'ShippingQuote.cs' { 'ShippingQuote' }
        default { throw "Open a bench source file before running its tests. No test category was defined for '$File'." }
    }
    $filter = "($filter)&TestCategory=$category"
}

if ($DelaySeconds -gt 0) {
    Write-Output "Waiting $DelaySeconds seconds before running the bench tests."
    Start-Sleep -Seconds $DelaySeconds
}

# Stage the collector attachments outside the watched results directory.
$scratch = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'obj/bench-runs'))
$run = Join-Path $scratch ([Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run -Force
$previousFailureSetting = $env:NEOTEST_BENCH_FAIL
$previousUiLanguage = $env:DOTNET_CLI_UI_LANGUAGE
$previousVsLanguage = $env:VSLANG
try {
    $env:NEOTEST_BENCH_FAIL = if ($Scenario -eq 'Failure') { '1' } else { '0' }
    # The bench emits optional Neo-Test progress records based on its discovered
    # tests and the console logger's per-test results. Force a known logger language.
    $env:DOTNET_CLI_UI_LANGUAGE = 'en-US'
    $env:VSLANG = '1033'
    $settings = Join-Path $PSScriptRoot 'coverlet.runsettings'
    $discoveryArgs = @('test', $project, '-m:1', '--list-tests', '--filter', $filter, '--settings', $settings)
    if ($NoRestore) { $discoveryArgs += '--no-restore' }
    Write-Output 'Discovering tests for progress…'
    $discovery = @(& dotnet @discoveryArgs)
    $discoveryExitCode = $LASTEXITCODE
    $knownTests = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $listing = $false
    $validListing = $discoveryExitCode -eq 0
    foreach ($line in $discovery) {
        if ($line -eq 'The following Tests are available:') { $listing = $true; continue }
        if (!$listing) { continue }
        if ($line -match '^\s{4}([A-Za-z_][A-Za-z0-9_]*)\s*$') {
            if (!$knownTests.Add($Matches[1])) { $validListing = $false }
        } elseif ($line -match '^\s*$') { continue }
        else { $validListing = $false; break }
    }
    if (!$listing -or !$validListing) { $knownTests.Clear() }
    $completedTests = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    if ($knownTests.Count -gt 0) { Write-Output "##NEOTEST_PROGRESS## 0/$($knownTests.Count)" }
    $testArgs = @('test', $project, '-m:1', '--filter', $filter, '--settings', $settings,
        '--collect', 'XPlat Code Coverage', '--results-directory', $run, '--logger', 'trx;LogFileName=bench.trx',
        '--logger', 'console;verbosity=normal')
    if ($NoRestore) { $testArgs += '--no-restore' }
    & dotnet @testArgs | ForEach-Object {
        $line = "$_"
        Write-Output $line
        if ($knownTests.Count -gt 0 -and $line -match '^\s*(Passed|Failed|Skipped)\s+(.+?)\s+\[[^\]]+\]\s*$') {
            $name = $Matches[2]
            if ($knownTests.Contains($name) -and $completedTests.Add($name)) {
                Write-Output "##NEOTEST_PROGRESS## $($completedTests.Count)/$($knownTests.Count)"
            }
        }
    }
    $testExitCode = $LASTEXITCODE

    $reports = @{}
    foreach ($suffix in $suffixes) {
        if ($Format -eq 'Cobertura' -and $suffix -eq 'opencover.xml') { continue }
        if ($Format -eq 'OpenCover' -and $suffix -eq 'cobertura.xml') { continue }
        $report = Get-ChildItem -LiteralPath $run -Recurse -File -Filter "*.$suffix" |
            Select-Object -First 1
        if (!$report) { throw "The test run did not produce a .$suffix report. See the test output above." }
        $reports[$suffix] = $report.FullName
    }

    if ($RemotePaths) {
        $remote = 'X:\NeoTestBench'
        $localForward = $PSScriptRoot.Replace('\', '/')
        foreach ($path in $reports.Values) {
            $xml = [System.Xml.Linq.XDocument]::Load($path)
            foreach ($element in $xml.Descendants()) {
                foreach ($attribute in $element.Attributes()) {
                    if ($attribute.Name.LocalName -in 'fullPath', 'filename') {
                        $attribute.Value = $attribute.Value.Replace($PSScriptRoot, $remote).Replace($localForward, $remote)
                    }
                }
                if ($element.Name.LocalName -in 'source', 'StackTrace') {
                    $element.Value = $element.Value.Replace($PSScriptRoot, $remote).Replace($localForward, $remote)
                }
            }
            $xml.Save($path)
        }
        Write-Output "Neo-Test Report path mappings: $remote=>$PSScriptRoot"
    }

    $null = New-Item -ItemType Directory -Path $published -Force
    foreach ($suffix in $suffixes) {
        $destination = Join-Path $published "$Slot.$suffix"
        if ($reports.ContainsKey($suffix)) {
            $temporary = "$destination.$([Guid]::NewGuid().ToString('N')).tmp"
            Copy-Item -LiteralPath $reports[$suffix] -Destination $temporary
            [IO.File]::Move($temporary, $destination, $true)
        }
        elseif (Test-Path -LiteralPath $destination -PathType Leaf) {
            Remove-Item -LiteralPath $destination
        }
    }
    Write-Output "Published $Scenario reports to $published ($Slot)."
}
finally {
    $env:NEOTEST_BENCH_FAIL = $previousFailureSetting
    $env:DOTNET_CLI_UI_LANGUAGE = $previousUiLanguage
    $env:VSLANG = $previousVsLanguage
    $resolved = (Resolve-Path -LiteralPath $run).Path
    $resolvedScratch = (Resolve-Path -LiteralPath $scratch).Path
    if ([IO.Path]::GetDirectoryName($resolved) -eq $resolvedScratch) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}

exit $testExitCode
