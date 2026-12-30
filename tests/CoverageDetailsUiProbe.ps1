param($clientPath, $snapshotPath, $vsDirectory, $bench)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore, PresentationFramework
$ide = Join-Path $vsDirectory 'Common7\IDE'
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
public static class NeoTestProbeAssemblyLoader
{
    public static void Register(string ide)
    {
        var directories = new[] { ide, Path.Combine(ide, "PublicAssemblies"), Path.Combine(ide, "PrivateAssemblies"),
            Path.Combine(ide, @"CommonExtensions\Microsoft\Editor") };
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            var name = new AssemblyName(args.Name).Name;
            if (!name.StartsWith("Microsoft.VisualStudio.", StringComparison.Ordinal)
                && !name.StartsWith("Microsoft.Internal.VisualStudio.", StringComparison.Ordinal)
                && name != "EnvDTE" && name != "StreamJsonRpc" && name != "Nerdbank.Streams")
                return null;
            foreach (var directory in directories)
            {
                var path = Path.Combine(directory, name + ".dll");
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
    }
}
'@
[NeoTestProbeAssemblyLoader]::Register($ide)

function Assert-Ui($condition, $message) {
    if (!$condition) { throw $message }
}
function Find-NodeText($parent, $node, $text) {
    if ($parent -is [Windows.Controls.TextBlock] -and $parent.DataContext -eq $node -and $parent.Text -eq $text) { return $parent }
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($parent); $i++) {
        $found = Find-NodeText ([Windows.Media.VisualTreeHelper]::GetChild($parent, $i)) $node $text
        if ($found) { return $found }
    }
    return $null
}
function Find-Text($parent, $text) {
    if ($parent -is [Windows.Controls.TextBlock] -and $parent.Text -eq $text) { return $parent }
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($parent); $i++) {
        $found = Find-Text ([Windows.Media.VisualTreeHelper]::GetChild($parent, $i)) $text
        if ($found) { return $found }
    }
    return $null
}
function Find-ResizeGrip($parent, $name) {
    if ($parent -is [Windows.Controls.Primitives.Thumb] -and [Windows.Automation.AutomationProperties]::GetName($parent) -eq "Resize $name column") { return $parent }
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($parent); $i++) {
        $found = Find-ResizeGrip ([Windows.Media.VisualTreeHelper]::GetChild($parent, $i)) $name
        if ($found) { return $found }
    }
    return $null
}
function Find-NodeIcon($parent, $node) {
    if ($parent -is [Windows.Shapes.Path] -and $parent.DataContext -eq $node -and $null -ne $parent.Data) { return $parent }
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($parent); $i++) {
        $found = Find-NodeIcon ([Windows.Media.VisualTreeHelper]::GetChild($parent, $i)) $node
        if ($found) { return $found }
    }
    return $null
}
function Find-NamedVisual($parent, $name) {
    if ($parent -is [Windows.FrameworkElement] -and $parent.Name -eq $name) { return $parent }
    for ($i = 0; $i -lt [Windows.Media.VisualTreeHelper]::GetChildrenCount($parent); $i++) {
        $found = Find-NamedVisual ([Windows.Media.VisualTreeHelper]::GetChild($parent, $i)) $name
        if ($found) { return $found }
    }
    return $null
}

$client = [Reflection.Assembly]::LoadFrom($clientPath)
$protocol = $client.GetType('CodeCoverage.WorkerProtocol', $true)
$update = $client.GetType('CodeCoverage.WorkerUpdate', $true)
$snapshot = $protocol.GetMethod('Read').MakeGenericMethod($update).Invoke($null, @([IO.File]::ReadAllText($snapshotPath)))
$store = $client.GetType('CodeCoverage.CoverageStore', $true)
$timestamp = [DateTime]::new($snapshot.GeneratedUtcTicks, [DateTimeKind]::Utc)
$null = $store.GetMethod('Replace').Invoke($null, @($snapshot.Results, $timestamp, 'Bench results'))
$style = $client.GetType('CodeCoverage.CoverageStyle', $true)
$style.GetProperty('ProjectCoverageThresholds').SetValue($null, 'Bench.Core=>95,95')
$paths = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($path in $snapshot.Results.Keys) {
    $relative = $path.Substring($bench.TrimEnd('\').Length).TrimStart('\')
    $paths[$path] = $relative.Split('\')[0]
}
$projectMap = [Func[Collections.Generic.Dictionary[string,string]]]{ ,$paths }
$script:openedPath = $null
$open = [Action[string]]{ param($path) $script:openedPath = $path }
$type = $client.GetType('CodeCoverage.CoverageDetailsControl', $true)
$flags = [Reflection.BindingFlags]'Instance, NonPublic'
$constructor = $type.GetConstructors($flags) | Where-Object { $_.GetParameters().Length -eq 2 }
$control = $constructor.Invoke(@($projectMap, $open))
function Field($name) { $type.GetField($name, $flags).GetValue($control) }
$tree = Field 'tree'
$search = Field 'search'
$window = New-Object Windows.Window -Property @{
    Content = $control; Width = 290; Height = 540; Left = -20000; Top = -20000; ShowInTaskbar = $false
    WindowStartupLocation = 'Manual'; WindowStyle = 'ToolWindow'
}
try {
    $window.Show()
    $window.UpdateLayout()
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('Running configured test command…', $true))
    $null = $store.GetMethod('SetTestRunOutput').Invoke($null, @('Running bench tests'))
    $null = $store.GetMethod('SetStatus').Invoke($null, @('Reading updated coverage reports…'))
    $window.UpdateLayout()
    Assert-Ui ((Field 'testRunPanel').Visibility -eq [Windows.Visibility]::Visible -and (Field 'testRunProgress').IsIndeterminate -and
        (Field 'testRunStatus').Text -like 'Running configured test command*' -and (Field 'testRunOutput').Text -eq 'Running bench tests') 'Run progress disappeared when the coverage watcher updated.'
    $null = $store.GetMethod('SetTestRunProgress').Invoke($null, @(1, 2))
    $window.UpdateLayout()
    Assert-Ui (!(Field 'testRunProgress').IsIndeterminate -and (Field 'testRunProgress').Value -eq 1 -and
        (Field 'testRunProgress').Maximum -eq 2 -and (Field 'testRunCount').Text -eq 'Tests: 1 / 2 (50%)') 'Counted run progress did not show 1/2 and 50%.'
    $null = $store.GetMethod('SetTestRunProgress').Invoke($null, @(2, 2))
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('Test command completed.', $false))
    $window.UpdateLayout()
    Assert-Ui ((Field 'testRunPanel').Visibility -eq [Windows.Visibility]::Visible -and (Field 'testRunProgress').Visibility -eq [Windows.Visibility]::Visible -and
        (Field 'testRunCount').Text -eq 'Tests: 2 / 2 (100%)' -and (Field 'testRunStatus').Text -eq 'Test command completed.') 'Completed counted run did not show 100%.'
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('', $false))
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('Running configured test command…', $true))
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('Test command completed.', $false))
    Assert-Ui ((Field 'testRunProgress').Visibility -eq [Windows.Visibility]::Collapsed) 'A command without counts displayed a misleading completion percentage.'
    $null = $store.GetMethod('SetTestRunStatus').Invoke($null, @('', $false))
    $window.UpdateLayout()
    $root = $tree.Items[0]
    $core = $root.Children | Where-Object Name -eq 'Bench.Core'
    Assert-Ui ($null -ne $core -and $root.TotalLines -gt $core.TotalLines) 'Bench project grouping failed.'
    $fullLines = $root.TotalLines
    $coreLines = $core.TotalLines
    $targetStatus = $core.ThresholdStatus
    $search.Text = 'StockReservation'
    $window.UpdateLayout()
    Assert-Ui ($tree.Items[0].TotalLines -eq $fullLines -and $core.TotalLines -eq $coreLines -and
        $core.ThresholdStatus -eq $targetStatus -and $core.Children.Count -eq 1) 'Searching changed a total or project target.'
    Assert-Ui ((Field 'visibleSummary').Text -like 'Visible files: 1 of *') 'Missing separately labelled filtered totals.'
    $search.Text = 'No matching bench file'
    Assert-Ui ($tree.Items[0].TotalLines -eq $fullLines) 'Zero matches hid the solution total.'
    $search.Text = ''
    (Field 'excludeTests').IsChecked = $true
    Assert-Ui ($root.TotalLines -lt $fullLines) 'Explicit test-project exclusion did not change solution scope.'
    (Field 'excludeTests').IsChecked = $false

    foreach ($pair in @(@('uncoveredOnly', 'Uncovered lines'), @('uncoveredBranchesOnly', 'Uncovered branches'), @('fullyCoveredOnly', 'Fully covered lines'))) {
        (Field $pair[0]).IsChecked = $true
        $filteredFiles = @($tree.Items[0].Children | ForEach-Object { $_.Children })
        Assert-Ui ($filteredFiles.Count -gt 0 -and $tree.Items[0].TotalLines -eq $fullLines) "$($pair[1]) filter hid files or changed the solution total."
        foreach ($filteredFile in $filteredFiles) {
            if ($pair[0] -eq 'uncoveredOnly') { Assert-Ui ($filteredFile.TotalLines -gt $filteredFile.CoveredLines) 'Uncovered-lines filter included a fully covered file.' }
            if ($pair[0] -eq 'uncoveredBranchesOnly') { Assert-Ui ($filteredFile.TotalBranches -gt $filteredFile.CoveredBranches) 'Uncovered-branches filter included a fully covered file.' }
            if ($pair[0] -eq 'fullyCoveredOnly') { Assert-Ui ($filteredFile.TotalLines -gt 0 -and $filteredFile.TotalLines -eq $filteredFile.CoveredLines) 'Fully-covered filter included an uncovered file.' }
        }
        (Field $pair[0]).IsChecked = $false
    }
    foreach ($name in @('filterButton','refresh','expandAll','collapseAll','pinSelected','copySummary','clearSearch')) {
        $button = Field $name
        Assert-Ui ($button.Content -is [Windows.Controls.StackPanel] -and @($button.Content.Children | Where-Object { $_ -is [Windows.Shapes.Path] -and $null -ne $_.Data }).Count -eq 1) "$name has no icon."
    }
    Assert-Ui (((Field 'clearSearch').Content.Children[0].Opacity) -lt ((Field 'refresh').Content.Children[0].Opacity)) 'Disabled toolbar icons are not visually subdued.'

    $filterButton = Field 'filterButton'
    $copy = Field 'copySummary'
    $toolbar = $copy.Parent
    $window.UpdateLayout()
    $headerBackground = Find-NamedVisual $control 'CoverageHeaderBackground'
    Assert-Ui ($null -ne $headerBackground -and $headerBackground.TranslatePoint([Windows.Point]::new(0,0), $tree).X -le 1) 'Header background leaves a gap at the left edge of the grid.'
    Assert-Ui ($toolbar.ActualWidth -lt 300 -and $copy.TranslatePoint([Windows.Point]::new(0,0), $toolbar).Y -gt 0) 'Toolbar did not wrap in a narrow window.'
    Assert-Ui ($filterButton.ContextMenu.Items.Count -ge 6 -and [Windows.Controls.ScrollViewer]::GetHorizontalScrollBarVisibility($tree) -eq 'Disabled') 'Compact filter or tree layout is missing.'

    $rootContainer = $tree.ItemContainerGenerator.ContainerFromItem($root)
    $rootContainer.IsExpanded = $true
    $window.UpdateLayout()
    $coreContainer = $rootContainer.ItemContainerGenerator.ContainerFromItem($core)
    $coreContainer.IsExpanded = $true
    $window.UpdateLayout()
    $file = $core.Children | Where-Object Name -eq 'StockReservation.cs'
    $reserve = @($file.Children | Where-Object { $_.Name -like 'Reserve(*' })
    Assert-Ui ($reserve.Count -eq 1) 'Expected one Reserve method when Cobertura and OpenCover describe the same method.'
    Assert-Ui ($reserve[0].TotalLines -eq $file.TotalLines -and $reserve[0].CoveredLines -eq $file.CoveredLines -and
        $reserve[0].TotalBranches -eq $file.TotalBranches -and $reserve[0].CoveredBranches -eq $file.CoveredBranches) 'Method coverage does not match the bench source file.'
    foreach ($project in $root.Children) {
        Assert-Ui (@($root.Children | Where-Object Key -eq $project.Key).Count -eq 1) 'Duplicate project rows appeared after refreshing and filtering.'
    }
    (Field 'rowCache').Clear()
    $null = $type.GetMethod('Refresh', $flags).Invoke($control, @())
    foreach ($project in $root.Children) {
        Assert-Ui (@($root.Children | Where-Object Key -eq $project.Key).Count -eq 1) 'Refreshing after cache invalidation duplicated a project.'
    }
    $search.Text = 'Reserve('
    Assert-Ui (@($tree.Items[0].Children | ForEach-Object { $_.Children } | Where-Object Name -eq 'StockReservation.cs').Count -eq 1) 'Method search did not find the containing file.'
    $search.Text = ''
    (Field 'expandAll').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    $window.UpdateLayout()
    Assert-Ui ($root.IsExpanded -and $core.IsExpanded -and $file.IsExpanded) 'Expand all did not expand the hierarchy.'
    (Field 'collapseAll').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    $window.UpdateLayout()
    Assert-Ui ($root.IsExpanded -and !$core.IsExpanded -and !$file.IsExpanded) 'Collapse all did not collapse projects and files.'
    $coreContainer.IsExpanded = $true
    $window.UpdateLayout()
    $fileContainer = $coreContainer.ItemContainerGenerator.ContainerFromItem($file)
    $fileContainer.IsExpanded = $true
    $window.UpdateLayout()
    $lineCells = @($root, $core, $file, $reserve[0]) | ForEach-Object { Find-NodeText $tree $_ $_.LineCoverage }
    Assert-Ui ($lineCells.Count -eq 4 -and @($lineCells | Where-Object { $null -eq $_ }).Count -eq 0) 'Coverage cells are missing from the expanded hierarchy.'
    $positions = @($lineCells | ForEach-Object { $_.TranslatePoint([Windows.Point]::new(0, 0), $tree).X })
    Assert-Ui (($positions | Measure-Object -Maximum).Maximum - ($positions | Measure-Object -Minimum).Minimum -le 2) ("Coverage columns are not aligned across hierarchy levels: " + ($positions -join ', '))
    $lineHeader = Find-Text $control 'Line coverage'
    $headerX = $lineHeader.TranslatePoint([Windows.Point]::new(0, 0), $tree).X
    Assert-Ui ([Math]::Abs($headerX - $positions[0]) -le 2) "Line header is not aligned with coverage cells: header $headerX, cell $($positions[0])."
    foreach ($name in @('Symbol', 'Line coverage', 'Branch coverage', 'Uncovered lines', 'Status')) {
        Assert-Ui ($null -ne (Find-ResizeGrip $control $name)) "Missing resize handle for $name."
    }
    $grip = Find-ResizeGrip $control 'Symbol'
    $drag = [Windows.Controls.Primitives.DragDeltaEventArgs]::new(80, 0)
    $drag.RoutedEvent = [Windows.Controls.Primitives.Thumb]::DragDeltaEvent
    $grip.RaiseEvent($drag)
    $window.UpdateLayout()
    $newPositions = @($lineCells | ForEach-Object { $_.TranslatePoint([Windows.Point]::new(0, 0), $tree).X })
    $newHeader = $lineHeader.TranslatePoint([Windows.Point]::new(0, 0), $tree).X
    Assert-Ui ([Math]::Abs(($newPositions[0] - $positions[0]) - 80) -le 2 -and [Math]::Abs($newHeader - $newPositions[0]) -le 2 -and (($newPositions | Measure-Object -Maximum).Maximum - ($newPositions | Measure-Object -Minimum).Minimum -le 2)) 'Resizing did not keep the header and hierarchy columns aligned.'
    $widths = Field 'columnWidths'
    foreach ($entry in @(@('Line coverage', 'Line'), @('Branch coverage', 'Branch'), @('Uncovered lines', 'Uncovered'), @('Status', 'Status'))) {
        $before = $widths.($entry[1])
        $drag = [Windows.Controls.Primitives.DragDeltaEventArgs]::new(25, 0)
        $drag.RoutedEvent = [Windows.Controls.Primitives.Thumb]::DragDeltaEvent
        (Find-ResizeGrip $control $entry[0]).RaiseEvent($drag)
        Assert-Ui ($widths.($entry[1]) -eq ($before + 25)) "Resizing $($entry[0]) did not update its width."
    }
    $window.UpdateLayout()
    foreach ($node in @($root, $core, $file, $reserve[0])) {
        Assert-Ui ($null -ne (Find-NodeIcon $tree $node)) "No icon was rendered for $($node.SymbolDescription)."
    }
    Assert-Ui ($file.SymbolDescription -eq 'File' -and $reserve[0].SymbolDescription -eq 'Method' -and $file.StatusText -eq '—') 'Icon type or empty status is incorrect.'
    Assert-Ui ($core.ThresholdStatus -like 'Target*') 'Configured project-target status is missing.'
    $testStatus = $file.GetType().GetConstructors()[0].Invoke(@('file:status', 'Status', 1, 2, 0, 0, 1, $true, 'status.cs', ''))
    Assert-Ui ($testStatus.StatusText -eq '1 failed line · Stale') 'Failed-line and stale status indicators are missing.'
    Assert-Ui ($file.UncoveredLines -eq "$($file.TotalLines - $file.CoveredLines) / $($file.TotalLines)" -and $file.LineBarWidth -ge 0 -and $file.LineBarWidth -le 130) 'Coverage meter does not reflect its line counts.'
    $fileContainer.IsSelected = $true
    $find = $control.InputBindings | Where-Object { $_.Key -eq 'F' -and $_.Modifiers -eq 'Control' }
    $find.Command.Execute($null, $control)
    Assert-Ui ($search.IsKeyboardFocusWithin -or [Windows.Input.FocusManager]::GetFocusedElement($window) -eq $search) 'Ctrl+F command did not focus coverage search.'
    $enter = $tree.InputBindings | Where-Object Key -eq 'Enter'
    Assert-Ui ($enter.Command.CanExecute($null, $tree)) 'Enter command was unavailable for the selected file.'
    $enter.Command.Execute($null, $tree)
    Assert-Ui ($script:openedPath -eq $file.FilePath) 'Enter did not open the selected bench file.'
    $null = $type.GetMethod('Refresh', $flags).Invoke($control, @())
    Assert-Ui ($tree.SelectedItem -eq $file -and $coreContainer.IsExpanded) 'Refresh lost selection or expansion.'
    (Field 'sort').SelectedIndex = 1
    Assert-Ui ($tree.SelectedItem -eq $file) 'Sorting lost selection.'
    $window.Height = 285
    $window.UpdateLayout()
    $findVisual = $type.GetMethod('FindVisual', [Reflection.BindingFlags]'Static, NonPublic')
    $scroll = $findVisual.MakeGenericMethod([Windows.Controls.ScrollViewer]).Invoke($null, @($tree.PSObject.BaseObject))
    Assert-Ui ($scroll.ScrollableHeight -gt 0) 'The narrow tree did not expose vertical scrolling.'
    $scroll.ScrollToEnd()
    $window.UpdateLayout()
    $offset = $scroll.VerticalOffset
    $null = $type.GetMethod('Refresh', $flags).Invoke($control, @())
    $window.UpdateLayout()
    Assert-Ui ($offset -gt 0 -and $scroll.VerticalOffset -eq $offset) 'Refresh moved the coverage tree scroll position.'

    $margin = $client.GetType('CodeCoverage.CoverageMargin', $true)
    $state = $client.GetType('CodeCoverage.CoverageLineState', $true)
    $method = $margin.GetMethod('AddLineTarget', [Reflection.BindingFlags]'Static, NonPublic')
    $canvas = [Windows.Controls.Canvas]::new()
    $path = Join-Path $bench 'Bench.Core\DiscountCalculator.cs'
    $lines = $snapshot.Results[$path]
    $pair = @($lines.Covered | Sort-Object | Where-Object { $lines.Covered.Contains($_ + 1) -and
        ($lines.LineHits[$_] -ne $lines.LineHits[$_ + 1] -or $lines.Branches.ContainsKey($_) -ne $lines.Branches.ContainsKey($_ + 1)) })
    Assert-Ui ($pair.Count -gt 0) 'Bench report lacks adjacent covered lines with different details.'
    for ($i = 0; $i -lt 2; $i++) {
        $line = [int]($pair[0] + $i)
        $null = $method.Invoke($null, @($canvas.PSObject.BaseObject, $path.PSObject.BaseObject, $line,
            [Enum]::Parse($state, 'Covered'), $false, [double]($i * 20), [double]20))
        $target = $canvas.Children[$i]
        Assert-Ui ($target.ToolTip -like "Line $line.*Hits: $($lines.LineHits[$line]).*" -and $target.Tag -eq $line) 'Rail target did not carry its own bench line details.'
        if ($lines.Branches.ContainsKey($line)) {
            $branch = $lines.Branches[$line]
            Assert-Ui ($target.ToolTip -like "*Branches: $($branch.Covered)/$($branch.Total).*") 'Rail tooltip did not report the line branch counts.'
        }
    }
    $window.Content = $canvas
    $window.UpdateLayout()
    $firstHit = $canvas.InputHitTest([Windows.Point]::new(2, 10))
    $secondHit = $canvas.InputHitTest([Windows.Point]::new(2, 30))
    Assert-Ui ($firstHit.Tag -eq $pair[0] -and $secondHit.Tag -eq ($pair[0] + 1)) (
        "Pointer hit testing returned lines '$($firstHit.Tag)' and '$($secondHit.Tag)' for adjacent targets starting at line $($pair[0]).")
    Write-Output 'Bench WPF checks passed: totals, compact layout, keyboard commands, refresh state, and per-line tooltips.'
} finally {
    $window.Close()
}
