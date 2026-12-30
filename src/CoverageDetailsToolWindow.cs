using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using Shape = System.Windows.Shapes.Shape;
using System.Windows.Automation;
using EnvDTE;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;

namespace CodeCoverage
{
    [System.Runtime.InteropServices.Guid("EEF5060F-9DD5-4357-9DD4-E0C26DD7B113")]
    internal sealed class CoverageDetailsToolWindow : ToolWindowPane
    {
        public CoverageDetailsToolWindow() : base(null)
        {
            Caption = "Neo-Test Coverage Details";
            Content = new CoverageDetailsControl();
        }

        public override void OnToolWindowCreated()
        {
            base.OnToolWindowCreated();
            ThreadHelper.ThrowIfNotOnUIThread();
            var commands = GetService(typeof(IMenuCommandService)) as IMenuCommandService;
            commands?.AddCommand(new MenuCommand((_, __) => ((CoverageDetailsControl)Content).FocusSearch(),
                new CommandID(VSConstants.GUID_VSStandardCommandSet97, (int)VSConstants.VSStd97CmdID.Find)));
        }
    }

    internal sealed class CoverageDetailsControl : UserControl
    {
        internal static readonly RoutedCommand OpenSelectedFileCommand = new RoutedCommand(nameof(OpenSelectedFileCommand), typeof(CoverageDetailsControl));

        private readonly ObservableCollection<CoverageTreeNode> rows = new ObservableCollection<CoverageTreeNode>();
        private readonly Dictionary<string, CoverageTreeNode> rowCache = new Dictionary<string, CoverageTreeNode>(StringComparer.OrdinalIgnoreCase);
        private readonly List<CoverageTreeNode> allProjects = new List<CoverageTreeNode>();
        private readonly CoverageColumnWidths columnWidths = new CoverageColumnWidths();
        private readonly TreeView tree = new TreeView { Name = "CoverageTree", Margin = new Thickness(8, 0, 8, 8) };
        private readonly TextBox search = new TextBox { Name = "CoverageSearch", Margin = new Thickness(8, 0, 8, 4), ToolTip = "Search projects, files, and methods (Ctrl+F)" };
        private readonly MenuItem excludeTests = Filter("Exclude test projects", "Omit test projects from the solution totals");
        private readonly MenuItem failedOnly = Filter("Failed", "Show files with failed test locations");
        private readonly MenuItem belowTarget = Filter("Below target", "Use the project's line or branch target, or the warning badge threshold if no project target is set");
        private readonly MenuItem staleOnly = Filter("Stale", "Show files modified since the report");
        private readonly MenuItem changedOnly = Filter("Changed", "Show files with Git changes");
        private readonly MenuItem pinnedOnly = Filter("Pinned", "Show pinned files");
        private readonly MenuItem uncoveredOnly = Filter("Uncovered lines", "Show files with at least one uncovered line");
        private readonly MenuItem uncoveredBranchesOnly = Filter("Uncovered branches", "Show files with at least one uncovered branch");
        private readonly MenuItem fullyCoveredOnly = Filter("Fully covered lines", "Show files with reportable lines and no uncovered lines");
        private readonly Button filterButton = new Button { Content = "Filters", Name = "CoverageFilters" };
        private readonly Button pinSelected = new Button { Content = "Pin", IsEnabled = false };
        private readonly Button copySummary = new Button { Content = "Copy visible summary", IsEnabled = false };
        private readonly Button refresh = new Button { Content = "Refresh", ToolTip = "Rescan coverage reports" };
        private readonly Button expandAll = new Button { ToolTip = "Expand all projects and files" };
        private readonly Button collapseAll = new Button { ToolTip = "Collapse all projects and files" };
        private readonly Button clearSearch = new Button { ToolTip = "Clear search", IsEnabled = false };
        private readonly TextBlock filterText = new TextBlock { Text = "Filters" };
        private readonly TextBlock pinText = new TextBlock { Text = "Pin" };
        private readonly ComboBox sort = new ComboBox { Width = 150, ToolTip = "Sort coverage results" };
        private readonly TextBlock emptyState = new TextBlock { Margin = new Thickness(8, 3, 8, 4), TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock visibleSummary = new TextBlock { Name = "VisibleCoverageSummary", Margin = new Thickness(8, 3, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock status = new TextBlock { Margin = new Thickness(8, 3, 8, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock testRunStatus = new TextBlock { Name = "CoverageTestRunStatus", TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock testRunCount = new TextBlock { Name = "CoverageTestRunCount", Margin = new Thickness(0, 3, 0, 0) };
        private readonly TextBlock testRunOutput = new TextBlock { Name = "CoverageTestRunOutput", Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ProgressBar testRunProgress = new ProgressBar { Name = "CoverageTestRunProgress", Height = 3, Margin = new Thickness(0, 5, 0, 0) };
        private readonly StackPanel testRunPanel = new StackPanel { Margin = new Thickness(8, 2, 8, 6), Visibility = Visibility.Collapsed };
        private readonly Func<Dictionary<string, string>> getProjectFiles;
        private readonly Action<string> openFile;

        public CoverageDetailsControl() : this(GetProjectFiles, OpenFile)
        {
        }

        internal CoverageDetailsControl(Func<Dictionary<string, string>> getProjectFiles, Action<string> openFile)
        {
            this.getProjectFiles = getProjectFiles;
            this.openFile = openFile;

            var layout = new DockPanel { LastChildFill = true };
            VisualStudioTheme.ApplyToolWindowSurface(layout);
            foreach (var button in new[] { filterButton, refresh, pinSelected, copySummary, expandAll, collapseAll, clearSearch })
                VisualStudioTheme.ApplyCoverageControlStyle(button, VsResourceKeys.ThemedDialogButtonStyleKey);
            SetButtonContent(filterButton, "Filter", filterText, "Filters");
            SetButtonContent(refresh, "Refresh", new TextBlock { Text = "Refresh" }, "Refresh");
            SetButtonContent(pinSelected, "Pin", pinText, "Pin");
            SetButtonContent(copySummary, "Copy", new TextBlock { Text = "Copy summary" }, "Copy visible summary");
            SetButtonContent(expandAll, "Expand", new TextBlock { Text = "Expand" }, "Expand all");
            SetButtonContent(collapseAll, "Collapse", new TextBlock { Text = "Collapse" }, "Collapse all");
            SetButtonContent(clearSearch, "Clear", null, "Clear search");
            clearSearch.MinWidth = 0;
            clearSearch.Width = 30;
            clearSearch.Padding = new Thickness(4);
            VisualStudioTheme.ApplyCoverageControlStyle(search, VsResourceKeys.ThemedDialogTextBoxStyleKey);
            VisualStudioTheme.ApplyCoverageControlStyle(sort, VsResourceKeys.ThemedDialogComboBoxStyleKey);
            sort.SetResourceReference(ItemsControl.ItemContainerStyleProperty, VsResourceKeys.ComboBoxItemStyleKey);
            VisualStudioTheme.ApplyCoverageControlStyle(tree, VsResourceKeys.ThemedDialogTreeViewStyleKey);
            foreach (var text in new[] { emptyState, visibleSummary, status, testRunStatus, testRunCount, testRunOutput })
                VisualStudioTheme.ApplyToolWindowText(text);
            testRunProgress.SetResourceReference(Control.ForegroundProperty, SystemColors.HighlightBrushKey);
            AutomationProperties.SetName(testRunProgress, "Neo-Test external test command progress");
            AutomationProperties.SetLiveSetting(testRunStatus, AutomationLiveSetting.Polite);
            testRunPanel.Children.Add(testRunStatus);
            testRunPanel.Children.Add(testRunCount);
            testRunPanel.Children.Add(testRunOutput);
            testRunPanel.Children.Add(testRunProgress);
            AutomationProperties.SetName(search, "Search coverage projects, files, and methods");
            AutomationProperties.SetName(sort, "Sort coverage results");
            AutomationProperties.SetName(tree, "Coverage results");

            var toolbar = new WrapPanel { Name = "CoverageToolbar", Margin = new Thickness(8, 4, 4, 4) };
            foreach (var control in new Control[] { sort, refresh, expandAll, collapseAll, pinSelected, copySummary })
            {
                control.Margin = new Thickness(0, 0, 4, 4);
                toolbar.Children.Add(control);
            }
            filterButton.ContextMenu = new ContextMenu { Placement = PlacementMode.Bottom, PlacementTarget = filterButton };
            VisualStudioTheme.ApplyCoverageControlStyle(filterButton.ContextMenu, VsResourceKeys.ContextMenuStyleKey);
            foreach (var item in new[] { uncoveredOnly, uncoveredBranchesOnly, fullyCoveredOnly, excludeTests, failedOnly, belowTarget, staleOnly, changedOnly, pinnedOnly })
            {
                item.StaysOpenOnClick = true;
                item.Checked += (_, __) => ApplyFilter();
                item.Unchecked += (_, __) => ApplyFilter();
                filterButton.ContextMenu.Items.Add(item);
            }
            filterButton.ContextMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear filters" };
            clear.Click += (_, __) => ClearFilters();
            filterButton.ContextMenu.Items.Add(clear);
            filterButton.Click += (_, __) => filterButton.ContextMenu.IsOpen = true;

            sort.Items.Add("Name");
            sort.Items.Add("Lowest line %");
            sort.Items.Add("Lowest branch %");
            sort.Items.Add("Most uncovered lines");
            sort.Items.Add("Highest line %");
            sort.SelectedIndex = 0;
            sort.SelectionChanged += (_, __) => ApplyFilter();
            search.TextChanged += (_, __) => { clearSearch.IsEnabled = search.Text.Length > 0; ApplyFilter(); };
            clearSearch.Click += (_, __) => { search.Clear(); search.Focus(); };
            pinSelected.Click += (_, __) => ToggleSelectedPin();
            copySummary.Click += (_, __) => CopyVisibleSummary();
            refresh.Click += (_, __) => CoverageStore.RequestRefresh();
            expandAll.Click += (_, __) => SetExpanded(true);
            collapseAll.Click += (_, __) => SetExpanded(false);

            var searchLabel = new Label { Content = "_Search coverage", Target = search, Padding = new Thickness(8, 3, 8, 2) };
            VisualStudioTheme.ApplyCoverageControlStyle(searchLabel, VsResourceKeys.ThemedDialogLabelStyleKey);
            var searchRow = new DockPanel();
            filterButton.Margin = new Thickness(0, 0, 8, 4);
            DockPanel.SetDock(filterButton, Dock.Right);
            searchRow.Children.Add(filterButton);
            clearSearch.Margin = new Thickness(0, 0, 4, 4);
            DockPanel.SetDock(clearSearch, Dock.Right);
            searchRow.Children.Add(clearSearch);
            searchRow.Children.Add(search);
            foreach (var child in new UIElement[] { searchLabel, searchRow, toolbar, testRunPanel, emptyState })
            {
                DockPanel.SetDock(child, Dock.Top);
                layout.Children.Add(child);
            }
            foreach (var footer in new[] { status, visibleSummary })
            {
                footer.SetBinding(ToolTipProperty, new Binding(nameof(TextBlock.Text)) { Source = footer });
                DockPanel.SetDock(footer, Dock.Bottom);
                layout.Children.Add(footer);
            }
            var table = new DockPanel();
            var headers = new Grid { Margin = new Thickness(28, 0, 8, 0), Height = 30, ClipToBounds = false };
            var titles = new[] { "Symbol", "Line coverage", "Branch coverage", "Uncovered lines", "Status" };
            var headerBackground = new Rectangle { Name = "CoverageHeaderBackground", Opacity = 0.09, IsHitTestVisible = false, Margin = new Thickness(-20, 0, 0, 0) };
            headerBackground.SetResourceReference(Shape.FillProperty, EnvironmentColors.ToolWindowTextBrushKey);
            Grid.SetColumnSpan(headerBackground, titles.Length + 1);
            headers.Children.Add(headerBackground);
            var headerBottom = new Rectangle { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0.3, IsHitTestVisible = false, Margin = new Thickness(-20, 0, 0, 0) };
            headerBottom.SetResourceReference(Shape.FillProperty, EnvironmentColors.ToolWindowTextBrushKey);
            Grid.SetColumnSpan(headerBottom, titles.Length + 1);
            headers.Children.Add(headerBottom);
            for (var i = 0; i < titles.Length; i++)
            {
                var index = i;
                var definition = new ColumnDefinition();
                BindingOperations.SetBinding(definition, ColumnDefinition.WidthProperty, new Binding(CoverageColumnWidths.Properties[i])
                    { Source = columnWidths, Converter = CoverageWidthConverter.GridLength });
                headers.ColumnDefinitions.Add(definition);
                var title = new TextBlock { Text = titles[i], FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(i == 0 ? 0 : 6, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                if (i == 4) title.ToolTip = "Project coverage targets, failed test locations, and stale results. A dash means no status applies.";
                VisualStudioTheme.ApplyToolWindowText(title);
                Grid.SetColumn(title, i);
                headers.Children.Add(title);
                var divider = new Rectangle { Width = 1, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 5, 0, 5), Opacity = 0.22, IsHitTestVisible = false };
                divider.SetResourceReference(Shape.FillProperty, EnvironmentColors.ToolWindowTextBrushKey);
                Grid.SetColumn(divider, i);
                headers.Children.Add(divider);
                var grip = new Thumb { Width = 8, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.SizeWE,
                    Background = Brushes.Transparent, Focusable = true, ToolTip = "Drag or use left/right arrows to resize " + titles[i] };
                var gripTemplate = new ControlTemplate(typeof(Thumb));
                var gripSurface = new FrameworkElementFactory(typeof(Border), "GripSurface");
                gripSurface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
                gripTemplate.VisualTree = gripSurface;
                foreach (var property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
                {
                    var activeGrip = new Trigger { Property = property, Value = true };
                    activeGrip.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(SystemColors.HighlightBrushKey), "GripSurface"));
                    activeGrip.Setters.Add(new Setter(UIElement.OpacityProperty, 0.5, "GripSurface"));
                    gripTemplate.Triggers.Add(activeGrip);
                }
                grip.Template = gripTemplate;
                AutomationProperties.SetName(grip, "Resize " + titles[i] + " column");
                grip.DragDelta += (_, e) => columnWidths.Adjust(index, e.HorizontalChange);
                grip.KeyDown += (_, e) => { if (e.Key == Key.Left || e.Key == Key.Right) { columnWidths.Adjust(index, e.Key == Key.Left ? -10 : 10); e.Handled = true; } };
                Grid.SetColumn(grip, i);
                headers.Children.Add(grip);
            }
            headers.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            DockPanel.SetDock(headers, Dock.Top);
            table.Children.Add(headers);
            table.Children.Add(tree);
            var horizontal = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = table
            };
            layout.Children.Add(horizontal);
            Content = layout;

            tree.ItemsSource = rows;
            tree.ItemTemplate = CreateTemplate(columnWidths);
            ScrollViewer.SetHorizontalScrollBarVisibility(tree, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(tree, ScrollBarVisibility.Auto);
            tree.SelectedItemChanged += (_, __) => UpdatePinButton();
            tree.MouseDoubleClick += OnTreeMouseDoubleClick;

            InputBindings.Add(new KeyBinding(ApplicationCommands.Find, Key.F, ModifierKeys.Control));
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Find, (_, __) => FocusSearch(),
                (_, e) => e.CanExecute = true));
            tree.InputBindings.Add(new KeyBinding(OpenSelectedFileCommand, Key.Enter, ModifierKeys.None));
            tree.CommandBindings.Add(new CommandBinding(OpenSelectedFileCommand,
                (_, __) => OpenNode(tree.SelectedItem as CoverageTreeNode),
                (_, e) => e.CanExecute = tree.SelectedItem is CoverageTreeNode node && node.FilePath != null));

            Loaded += (_, __) =>
            {
                if (tree.ReadLocalValue(ItemsControl.ItemContainerStyleProperty) == DependencyProperty.UnsetValue)
                    ApplyTreeItemStyle();
                CoverageStore.Changed += OnCoverageChanged;
                CoverageStore.TestRunChanged += OnTestRunChanged;
                CoverageStyle.Changed += OnCoverageChanged;
                Refresh();
            };
            Unloaded += (_, __) =>
            {
                CoverageStore.Changed -= OnCoverageChanged;
                CoverageStore.TestRunChanged -= OnTestRunChanged;
                CoverageStyle.Changed -= OnCoverageChanged;
            };
        }

        private void ApplyTreeItemStyle()
        {
            var baseStyle = tree.TryFindResource(VsResourceKeys.ThemedDialogTreeViewItemStyleKey) as Style;
            var itemStyle = new Style(typeof(TreeViewItem), baseStyle);
            itemStyle.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension(EnvironmentColors.ToolWindowTextBrushKey)));
            itemStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            itemStyle.Setters.Add(new Setter(TreeViewItem.IsExpandedProperty, new Binding(nameof(CoverageTreeNode.IsExpanded)) { Mode = BindingMode.TwoWay }));
            itemStyle.Setters.Add(new Setter(AutomationProperties.NameProperty, new Binding(nameof(CoverageTreeNode.AccessibleText))));
            tree.ItemContainerStyle = itemStyle;
        }

        private static void SetButtonContent(Button button, string icon, TextBlock label, string accessibleName)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var glyph = new System.Windows.Shapes.Path { Width = 13, Height = 13, Stretch = Stretch.Uniform,
                Data = CoverageActionIcons.Get(icon), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, label == null ? 0 : 6, 0), IsHitTestVisible = false };
            glyph.SetResourceReference(Shape.FillProperty, SystemColors.HighlightBrushKey);
            glyph.SetBinding(UIElement.OpacityProperty, new Binding(nameof(IsEnabled)) { Source = button, Converter = CoverageEnabledOpacityConverter.Instance });
            content.Children.Add(glyph);
            if (label != null) { label.VerticalAlignment = VerticalAlignment.Center; content.Children.Add(label); }
            button.Content = content;
            button.Padding = new Thickness(8, 4, 8, 4);
            AutomationProperties.SetName(button, accessibleName);
        }

        private void SetExpanded(bool expanded)
        {
            foreach (var root in rows)
            {
                root.IsExpanded = true;
                foreach (var project in root.Children) SetExpandedRecursively(project, expanded);
            }
        }

        private static void SetExpandedRecursively(CoverageTreeNode node, bool expanded)
        {
            node.IsExpanded = expanded;
            foreach (var child in node.Children) SetExpandedRecursively(child, expanded);
        }

        internal void FocusSearch()
        {
            search.Focus();
            search.SelectAll();
        }

        private static MenuItem Filter(string title, string description) =>
            new MenuItem { Header = title, IsCheckable = true, ToolTip = description };

        private void ClearFilters()
        {
            search.Clear();
            foreach (var item in new[] { uncoveredOnly, uncoveredBranchesOnly, fullyCoveredOnly, excludeTests, failedOnly, belowTarget, staleOnly, changedOnly, pinnedOnly })
                item.IsChecked = false;
        }

        private void OnCoverageChanged(object sender, EventArgs e)
        {
            if (Dispatcher.CheckAccess())
            {
                if (IsLoaded) Refresh();
                return;
            }
            ThreadHelper.JoinableTaskFactory.Run(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (IsLoaded) Refresh();
            });
        }

        private void OnTestRunChanged(object sender, EventArgs e)
        {
            if (Dispatcher.CheckAccess())
            {
                if (IsLoaded) UpdateTestRunDisplay();
                return;
            }
            ThreadHelper.JoinableTaskFactory.Run(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (IsLoaded) UpdateTestRunDisplay();
            });
        }

        private void OnTreeMouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left) return;
            var current = e.OriginalSource as DependencyObject;
            while (current is Visual && !(current is TreeViewItem)) current = VisualTreeHelper.GetParent(current);
            if (current is TreeViewItem item && OpenNode(item.DataContext as CoverageTreeNode))
                e.Handled = true;
        }

        private bool OpenNode(CoverageTreeNode node)
        {
            if (node?.FilePath == null) return false;
            openFile(node.FilePath);
            return true;
        }

        private static void OpenFile(string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(DTE)) as DTE;
            dte?.ItemOperations.OpenFile(path)?.Activate();
        }

        private void Refresh()
        {
            UpdateTestRunDisplay();
            status.Text = CoverageStore.Status;
            var generated = CoverageStore.ResultsGeneratedUtc;
            if (generated != DateTime.MinValue)
                status.Text += " Last coverage result: " + generated.ToLocalTime().ToString("g") + ".";

            var paths = getProjectFiles();
            var grouped = CoverageStore.GetFileSummaries()
                .GroupBy(summary => paths.TryGetValue(summary.Path, out var project) ? project : "Other files", StringComparer.OrdinalIgnoreCase);
            var sourceKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "solution" };
            allProjects.Clear();
            foreach (var group in grouped)
            {
                var files = group.Select(file => new CoverageTreeNode("file:" + file.Path, Path.GetFileName(file.Path),
                    file.CoveredLines, file.TotalLines, file.CoveredBranches, file.TotalBranches, file.FailureCount, file.IsStale, file.Path)).ToList();
                var project = CoverageTreeNode.Aggregate("project:" + group.Key, group.Key, files);
                foreach (var file in files)
                {
                    foreach (var method in CoverageStore.GetMethods(file.FilePath))
                    {
                        var detail = method.Value;
                        var node = new CoverageTreeNode("method:" + file.FilePath + "|" + method.Key, detail.Name,
                            detail.Covered.Count, detail.Reportable.Count,
                            detail.Branches.Values.Sum(branch => branch.Covered), detail.Branches.Values.Sum(branch => branch.Total),
                            0, file.IsStale, file.FilePath);
                        file.Children.Add(node);
                        sourceKeys.Add(node.Key);
                    }
                    project.Children.Add(file);
                    sourceKeys.Add(file.Key);
                }
                sourceKeys.Add(project.Key);
                allProjects.Add(project);
            }
            foreach (var key in rowCache.Keys.Where(key => !sourceKeys.Contains(key)).ToList())
                rowCache.Remove(key);
            ApplyFilter();
        }

        private void UpdateTestRunDisplay()
        {
            var runStatus = CoverageStore.TestRunStatus;
            testRunPanel.Visibility = string.IsNullOrEmpty(runStatus) ? Visibility.Collapsed : Visibility.Visible;
            testRunStatus.Text = runStatus;
            testRunOutput.Text = CoverageStore.TestRunOutput;
            testRunOutput.ToolTip = testRunOutput.Text;
            testRunOutput.Visibility = string.IsNullOrEmpty(testRunOutput.Text) ? Visibility.Collapsed : Visibility.Visible;
            var completed = CoverageStore.CompletedTests;
            var total = CoverageStore.TotalTests;
            var hasCount = completed.HasValue && total.HasValue && total.Value > 0;
            testRunCount.Visibility = hasCount ? Visibility.Visible : Visibility.Collapsed;
            testRunCount.Text = hasCount ? $"Tests: {completed.Value} / {total.Value} ({completed.Value * 100.0 / total.Value:0.#}%)" : string.Empty;
            testRunProgress.IsIndeterminate = CoverageStore.IsTestRunning && !hasCount;
            testRunProgress.Minimum = 0;
            testRunProgress.Maximum = hasCount ? total.Value : 1;
            testRunProgress.Value = hasCount ? completed.Value : 0;
            testRunProgress.Visibility = CoverageStore.IsTestRunning || hasCount ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ApplyFilter()
        {
            var query = search.Text.Trim();
            var scopedProjects = allProjects.Where(project => !excludeTests.IsChecked || !ShouldExcludeProject(project.Name)).ToList();
            var solution = CoverageTreeNode.Aggregate("solution",
                excludeTests.IsChecked ? "Solution (excluding test projects)" : "Solution", scopedProjects);
            solution.IsExpanded = true;

            var visibleFiles = new List<CoverageTreeNode>();
            foreach (var project in Sort(scopedProjects))
            {
                var matches = Sort(project.Children.Where(file => MatchesFilters(file, query, project.Name))).ToList();
                if (matches.Count == 0) continue;

                // File filters only affect which children are shown.
                var filtered = project.WithTarget(ProjectCoverageThresholds.Evaluate(project.Name,
                    project.CoveredLines, project.TotalLines, project.CoveredBranches, project.TotalBranches));
                foreach (var file in matches) filtered.Children.Add(file);
                solution.Children.Add(filtered);
                visibleFiles.AddRange(matches);
            }

            var fileCount = scopedProjects.Sum(project => project.Children.Count);
            var filteredCount = new[] { uncoveredOnly, uncoveredBranchesOnly, fullyCoveredOnly, excludeTests, failedOnly, belowTarget, staleOnly, changedOnly, pinnedOnly }.Count(item => item.IsChecked);
            filterText.Text = filteredCount == 0 ? "Filters" : $"Filters ({filteredCount})";
            emptyState.Text = allProjects.Count == 0 ? "Run tests with coverage to populate this view."
                : scopedProjects.Count == 0 ? "No projects are included. Check the project exclusion filter."
                : visibleFiles.Count == 0 ? "No files match the current filters." : string.Empty;
            emptyState.Visibility = emptyState.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var visible = CoverageTreeNode.Aggregate("visible", "Visible files", visibleFiles);
            visibleSummary.Text = $"Visible files: {visibleFiles.Count} of {fileCount}. {visible.CoverageText}";
            visibleSummary.Visibility = visibleFiles.Count != fileCount ? Visibility.Visible : Visibility.Collapsed;
            copySummary.IsEnabled = visibleFiles.Count > 0;

            var selected = tree.SelectedItem as CoverageTreeNode;
            var hadKeyboardFocus = tree.IsKeyboardFocusWithin;
            var scroll = FindVisual<ScrollViewer>(tree);
            var offset = scroll?.VerticalOffset ?? 0;
            var updated = scopedProjects.Count == 0 ? Array.Empty<CoverageTreeNode>() : new[] { solution };
            if (SyncRows(rows, updated) && tree.IsLoaded)
            {
                tree.UpdateLayout();
                if (selected != null && tree.SelectedItem != selected)
                {
                    var container = FindRow(tree, selected);
                    if (container != null)
                    {
                        container.IsSelected = true;
                        if (hadKeyboardFocus) container.Focus();
                    }
                }
                scroll?.ScrollToVerticalOffset(offset);
            }
            UpdatePinButton();
        }

        private bool SyncRows(ObservableCollection<CoverageTreeNode> current, IReadOnlyList<CoverageTreeNode> incoming)
        {
            if (current.Count == 0 && incoming.Count == 0) return false;
            var structureChanged = false;
            var keep = new HashSet<string>(incoming.Select(row => row.Key), StringComparer.OrdinalIgnoreCase);
            for (var i = current.Count - 1; i >= 0; i--)
            {
                if (keep.Contains(current[i].Key)) continue;
                current.RemoveAt(i);
                structureChanged = true;
            }

            for (var i = 0; i < incoming.Count; i++)
            {
                var item = incoming[i];
                var matching = current.FirstOrDefault(candidate => string.Equals(candidate.Key, item.Key, StringComparison.OrdinalIgnoreCase));
                if (matching != null) rowCache[item.Key] = matching;
                if (!rowCache.TryGetValue(item.Key, out var row))
                {
                    row = item.WithTarget(item.ThresholdStatus);
                    rowCache.Add(item.Key, row);
                }
                row.UpdateFrom(item);
                structureChanged |= SyncRows(row.Children, item.Children);
                if (i < current.Count && current[i] == row) continue;
                if (current.Contains(row)) current.Move(current.IndexOf(row), i);
                else current.Insert(i, row);
                structureChanged = true;
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < current.Count; i++)
                if (!seen.Add(current[i].Key)) { current.RemoveAt(i--); structureChanged = true; }
            return structureChanged;
        }

        private static T FindVisual<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent is T result) return result;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = FindVisual<T>(VisualTreeHelper.GetChild(parent, i));
                if (child != null) return child;
            }
            return null;
        }

        private static TreeViewItem FindRow(ItemsControl parent, CoverageTreeNode node)
        {
            if (parent.ItemContainerGenerator.ContainerFromItem(node) is TreeViewItem found) return found;
            foreach (var item in parent.Items)
            {
                if (!(parent.ItemContainerGenerator.ContainerFromItem(item) is TreeViewItem child) || !child.IsExpanded) continue;
                var nested = FindRow(child, node);
                if (nested != null) return nested;
            }
            return null;
        }

        private bool MatchesFilters(CoverageTreeNode file, string query, string projectName) =>
            (query.Length == 0 || projectName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                || file.Children.Any(method => method.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                || file.FilePath.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            && (!failedOnly.IsChecked || file.FailureCount > 0)
            && (!belowTarget.IsChecked || ProjectCoverageThresholds.IsFileBelowTarget(projectName,
                file.CoveredLines, file.TotalLines, file.CoveredBranches, file.TotalBranches))
            && (!staleOnly.IsChecked || file.IsStale)
            && (!changedOnly.IsChecked || DiffCoverage.HasChangedLines(file.FilePath))
            && (!uncoveredOnly.IsChecked || file.TotalLines > file.CoveredLines)
            && (!uncoveredBranchesOnly.IsChecked || file.TotalBranches > file.CoveredBranches)
            && (!fullyCoveredOnly.IsChecked || (file.TotalLines > 0 && file.TotalLines == file.CoveredLines))
            && (!pinnedOnly.IsChecked || CoveragePins.Contains(file.FilePath));

        private void UpdatePinButton()
        {
            var path = (tree.SelectedItem as CoverageTreeNode)?.FilePath;
            pinSelected.IsEnabled = path != null;
            pinText.Text = path != null && CoveragePins.Contains(path) ? "Unpin" : "Pin";
            AutomationProperties.SetName(pinSelected, pinText.Text);
        }

        private void ToggleSelectedPin()
        {
            if (!(tree.SelectedItem is CoverageTreeNode node) || node.FilePath == null) return;
            var pinned = CoveragePins.Toggle(node.FilePath);
            CoverageStore.SetStatus((pinned ? "Pinned " : "Unpinned ") + node.Name + " for this Visual Studio session.");
        }

        private void CopyVisibleSummary()
        {
            var files = rows.SelectMany(solution => solution.Children).SelectMany(project => project.Children).ToList();
            var visible = CoverageTreeNode.Aggregate("visible", "Visible files", files);
            Clipboard.SetText($"Neo-Test visible coverage ({files.Count} files): {visible.CoverageText}");
            CoverageStore.SetStatus("Copied the visible coverage summary to the clipboard.");
        }

        private IEnumerable<CoverageTreeNode> Sort(IEnumerable<CoverageTreeNode> nodes)
        {
            switch (sort.SelectedIndex)
            {
                case 1: return nodes.OrderBy(node => node.LinePercent).ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase);
                case 2: return nodes.OrderBy(node => node.BranchPercent).ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase);
                case 3: return nodes.OrderByDescending(node => node.TotalLines - node.CoveredLines).ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase);
                case 4: return nodes.OrderByDescending(node => node.LinePercent).ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase);
                default: return nodes.OrderBy(node => node.Name, StringComparer.OrdinalIgnoreCase);
            }
        }

        private static bool ShouldExcludeProject(string projectName)
        {
            if (MatchesProjectPattern(projectName, CoverageStyle.AlwaysIncludeProjects)) return false;
            return MatchesProjectPattern(projectName, CoverageStyle.AlwaysExcludeProjects) || IsTestProjectName(projectName);
        }

        private static bool MatchesProjectPattern(string projectName, string patterns)
        {
            return patterns.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(pattern => pattern.Trim())
                .Any(pattern => System.Text.RegularExpressions.Regex.IsMatch(projectName,
                    "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace("\\*", ".*") + "$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        }

        private static bool IsTestProjectName(string projectName) =>
            projectName.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0;

        private static Dictionary<string, string> GetProjectFiles()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var dte = Package.GetGlobalService(typeof(DTE)) as DTE;
            if (dte?.Solution == null) return map;
            foreach (Project project in dte.Solution.Projects) AddProjectFiles(project, map, project.Name);
            return map;
        }

        private static void AddProjectFiles(Project project, IDictionary<string, string> map, string projectName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (project == null) return;
            try
            {
                foreach (ProjectItem item in project.ProjectItems)
                {
                    AddProjectItem(item, map, projectName);
                    if (item.SubProject != null) AddProjectFiles(item.SubProject, map, item.SubProject.Name);
                }
            }
            catch (System.Runtime.InteropServices.COMException) { }
        }

        private static void AddProjectItem(ProjectItem item, IDictionary<string, string> map, string projectName)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var path = item.FileNames[1];
                if (File.Exists(path)) map[Path.GetFullPath(path)] = projectName;
            }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.COMException) { }
            try
            {
                foreach (ProjectItem child in item.ProjectItems) AddProjectItem(child, map, projectName);
            }
            catch (System.Runtime.InteropServices.COMException) { }
        }


        private static HierarchicalDataTemplate CreateTemplate(CoverageColumnWidths widths)
        {
            var template = new HierarchicalDataTemplate(typeof(CoverageTreeNode)) { ItemsSource = new Binding(nameof(CoverageTreeNode.Children)) };
            var row = new FrameworkElementFactory(typeof(Grid));
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            panel.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 5, 4, 6));
            var symbol = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            symbol.SetValue(FrameworkElement.WidthProperty, 14.0);
            symbol.SetValue(FrameworkElement.HeightProperty, 14.0);
            symbol.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            symbol.SetValue(Shape.StretchProperty, Stretch.Uniform);
            symbol.SetBinding(System.Windows.Shapes.Path.DataProperty, new Binding(nameof(CoverageTreeNode.SymbolDescription)) { Converter = CoverageIconConverter.Instance });
            symbol.SetBinding(Shape.FillProperty, new Binding(nameof(Control.Foreground)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(TreeViewItem), 1) });
            symbol.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(CoverageTreeNode.SymbolDescription)));
            panel.AppendChild(symbol);
            var title = CreateRowText(nameof(CoverageTreeNode.Name));
            var symbolWidth = new MultiBinding { Converter = CoverageWidthConverter.Symbol };
            symbolWidth.Bindings.Add(new Binding(nameof(CoverageColumnWidths.Symbol)) { Source = widths });
            symbolWidth.Bindings.Add(new Binding(nameof(CoverageTreeNode.Depth)));
            title.SetBinding(TextBlock.FontWeightProperty, new Binding(nameof(CoverageTreeNode.FontWeight)));
            title.SetBinding(FrameworkElement.ToolTipProperty, new Binding(nameof(CoverageTreeNode.SymbolTooltip)));
            var titleCell = new FrameworkElementFactory(typeof(Grid));
            titleCell.SetBinding(FrameworkElement.WidthProperty, symbolWidth);
            titleCell.AppendChild(title);
            titleCell.AppendChild(CreateColumnDivider());
            panel.AppendChild(titleCell);
            panel.AppendChild(CreateCoverageMeter(nameof(CoverageTreeNode.LineCoverage), nameof(CoverageTreeNode.LinePercent), widths, nameof(CoverageColumnWidths.Line)));
            panel.AppendChild(CreateCoverageMeter(nameof(CoverageTreeNode.BranchCoverage), nameof(CoverageTreeNode.BranchPercent), widths, nameof(CoverageColumnWidths.Branch)));
            var uncovered = CreateRowText(nameof(CoverageTreeNode.UncoveredLines));
            panel.AppendChild(CreateTextCell(uncovered, widths, nameof(CoverageColumnWidths.Uncovered)));
            var statusText = CreateRowText(nameof(CoverageTreeNode.StatusText));
            panel.AppendChild(CreateTextCell(statusText, widths, nameof(CoverageColumnWidths.Status)));
            row.AppendChild(panel);
            var rowDivider = new FrameworkElementFactory(typeof(Rectangle));
            rowDivider.SetValue(FrameworkElement.HeightProperty, 1.0);
            rowDivider.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Bottom);
            rowDivider.SetValue(UIElement.OpacityProperty, 0.16);
            rowDivider.SetValue(UIElement.IsHitTestVisibleProperty, false);
            rowDivider.SetResourceReference(Shape.FillProperty, EnvironmentColors.ToolWindowTextBrushKey);
            row.AppendChild(rowDivider);
            template.VisualTree = row;
            return template;
        }

        private static FrameworkElementFactory CreateColumnDivider()
        {
            var line = new FrameworkElementFactory(typeof(Rectangle));
            line.SetValue(FrameworkElement.WidthProperty, 1.0);
            line.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            line.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 0, 0));
            line.SetValue(UIElement.OpacityProperty, 0.16);
            line.SetValue(UIElement.IsHitTestVisibleProperty, false);
            line.SetResourceReference(Shape.FillProperty, EnvironmentColors.ToolWindowTextBrushKey);
            return line;
        }

        private static FrameworkElementFactory CreateTextCell(FrameworkElementFactory text, CoverageColumnWidths widths, string widthProperty)
        {
            var cell = new FrameworkElementFactory(typeof(Grid));
            cell.SetBinding(FrameworkElement.WidthProperty, new Binding(widthProperty) { Source = widths });
            text.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 8, 0));
            cell.AppendChild(text);
            cell.AppendChild(CreateColumnDivider());
            return cell;
        }

        private static FrameworkElementFactory CreateCoverageMeter(string textProperty, string percentProperty, CoverageColumnWidths widths, string widthProperty)
        {
            var cell = new FrameworkElementFactory(typeof(Grid));
            cell.SetBinding(FrameworkElement.WidthProperty, new Binding(widthProperty) { Source = widths });
            var column = new FrameworkElementFactory(typeof(StackPanel));
            column.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 0, 0));
            column.AppendChild(CreateRowText(textProperty));
            var track = new FrameworkElementFactory(typeof(Grid));
            track.SetBinding(FrameworkElement.WidthProperty, new Binding(widthProperty) { Source = widths, Converter = CoverageWidthConverter.Track });
            track.SetValue(FrameworkElement.HeightProperty, 4.0);
            track.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 3, 0, 0));
            track.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            var background = new FrameworkElementFactory(typeof(Rectangle));
            background.SetResourceReference(Shape.FillProperty, SystemColors.ControlTextBrushKey);
            background.SetValue(UIElement.OpacityProperty, 0.2);
            track.AppendChild(background);
            var fill = new FrameworkElementFactory(typeof(Rectangle));
            fill.SetResourceReference(Shape.FillProperty, SystemColors.HighlightBrushKey);
            fill.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            var fillWidth = new MultiBinding { Converter = CoverageWidthConverter.Meter };
            fillWidth.Bindings.Add(new Binding(widthProperty) { Source = widths });
            fillWidth.Bindings.Add(new Binding(percentProperty));
            fill.SetBinding(FrameworkElement.WidthProperty, fillWidth);
            track.AppendChild(fill);
            column.AppendChild(track);
            cell.AppendChild(column);
            cell.AppendChild(CreateColumnDivider());
            return cell;
        }

        private static FrameworkElementFactory CreateRowText(string property)
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            text.SetBinding(TextBlock.TextProperty, new Binding(property));
            text.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(TreeViewItem), 1)
            });
            return text;
        }
    }

    internal sealed class CoverageEnabledOpacityConverter : IValueConverter
    {
        public static readonly CoverageEnabledOpacityConverter Instance = new CoverageEnabledOpacityConverter();
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is bool enabled && enabled ? 1.0 : 0.35;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    internal static class CoverageActionIcons
    {
        private static readonly Dictionary<string, Geometry> Icons = new Dictionary<string, Geometry>
        {
            ["Filter"] = Geometry.Parse("M1,2 L15,2 10,8 10,13 6,15 6,8 Z"),
            ["Refresh"] = Geometry.Parse("M8,1 A7,7 0 0 1 14,5 L16,5 13,9 10,5 12,5 A5,5 0 0 0 3,6 L1,6 A7,7 0 0 1 8,1 M3,7 L6,11 4,11 A5,5 0 0 0 13,10 L15,10 A7,7 0 0 1 2,11 L0,11 Z"),
            ["Pin"] = Geometry.Parse("M5,1 L12,1 11,5 14,8 14,10 9,10 9,15 7,16 7,10 2,10 2,8 5,5 Z"),
            ["Copy"] = Geometry.Parse("M5,1 L14,1 14,12 12,12 12,3 5,3 Z M2,4 L10,4 10,15 2,15 Z M4,6 L4,13 8,13 8,6 Z"),
            ["Expand"] = Geometry.Parse("M1,2 L15,2 15,4 1,4 Z M3,6 L13,6 13,8 3,8 Z M7,9 L9,9 9,12 12,12 12,14 9,14 9,16 7,16 7,14 4,14 4,12 7,12 Z"),
            ["Collapse"] = Geometry.Parse("M1,2 L15,2 15,4 1,4 Z M3,6 L13,6 13,8 3,8 Z M4,12 L12,12 12,14 4,14 Z"),
            ["Clear"] = Geometry.Parse("M3,2 L8,7 13,2 14,3 9,8 14,13 13,14 8,9 3,14 2,13 7,8 2,3 Z")
        };
        public static Geometry Get(string name) => Icons[name];
    }

    internal sealed class CoverageColumnWidths : INotifyPropertyChanged
    {
        public static readonly string[] Properties = { nameof(Symbol), nameof(Line), nameof(Branch), nameof(Uncovered), nameof(Status) };
        private readonly double[] values = { 240, 145, 145, 140, 180 };
        private static readonly double[] Minimum = { 150, 90, 90, 90, 90 };
        public event PropertyChangedEventHandler PropertyChanged;
        public double Symbol => values[0];
        public double Line => values[1];
        public double Branch => values[2];
        public double Uncovered => values[3];
        public double Status => values[4];
        public void Adjust(int index, double delta)
        {
            values[index] = Math.Max(Minimum[index], Math.Min(1600, values[index] + delta));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(Properties[index]));
        }
    }

    internal sealed class CoverageWidthConverter : IValueConverter, IMultiValueConverter
    {
        public static readonly CoverageWidthConverter GridLength = new CoverageWidthConverter(0);
        public static readonly CoverageWidthConverter Track = new CoverageWidthConverter(1);
        public static readonly CoverageWidthConverter Symbol = new CoverageWidthConverter(2);
        public static readonly CoverageWidthConverter Meter = new CoverageWidthConverter(3);
        private readonly int kind;
        private CoverageWidthConverter(int kind) { this.kind = kind; }
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            var width = value is double number ? number : 0;
            return kind == 0 ? (object)new GridLength(width) : Math.Max(0, width - 15);
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length < 2 || !(values[0] is double width)) return 0.0;
            if (kind == 2) return Math.Max(0, width - 20 - (values[1] is int depth ? depth * 19 : 0));
            var percentage = values[1] is double percent ? Math.Max(0, Math.Min(100, percent)) : 0;
            return Math.Max(0, width - 15) * percentage / 100;
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => targetTypes.Select(_ => Binding.DoNothing).ToArray();
    }

    internal sealed class CoverageIconConverter : IValueConverter
    {
        public static readonly CoverageIconConverter Instance = new CoverageIconConverter();
        private static readonly Dictionary<string, Geometry> Icons = new Dictionary<string, Geometry>
        {
            ["Solution"] = Geometry.Parse("M1,2 L7,2 7,4 1,4 Z M2,5 L8,5 8,10 2,10 Z M4,7 L6,7 6,8 4,8 Z M9,5 L15,5 15,10 9,10 Z M11,7 L13,7 13,8 11,8 Z M5,11 L11,11 11,15 5,15 Z"),
            ["Project"] = Geometry.Parse("M1,3 L6,3 8,5 15,5 15,13 1,13 Z M3,7 L3,11 13,11 13,7 Z"),
            ["File"] = Geometry.Parse("M3,1 L10,1 14,5 14,15 3,15 Z M5,3 L5,13 12,13 12,6 9,6 9,3 Z"),
            ["Method"] = Geometry.Parse("M8,1 L15,8 8,15 1,8 Z M8,4 L4,8 8,12 12,8 Z")
        };
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Icons.TryGetValue(value as string ?? string.Empty, out var icon) ? icon : null;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }

    internal sealed class CoverageTreeNode : INotifyPropertyChanged
    {
        private bool isExpanded;
        public CoverageTreeNode(string key, string name, int coveredLines, int totalLines, int coveredBranches, int totalBranches,
            int failureCount, bool isStale, string filePath = null, string thresholdStatus = "")
        {
            Key = key;
            Name = name;
            CoveredLines = coveredLines;
            TotalLines = totalLines;
            CoveredBranches = coveredBranches;
            TotalBranches = totalBranches;
            FilePath = filePath;
            FailureCount = failureCount;
            IsStale = isStale;
            ThresholdStatus = thresholdStatus;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public string Key { get; }
        public string Name { get; private set; }
        public int CoveredLines { get; private set; }
        public int TotalLines { get; private set; }
        public int CoveredBranches { get; private set; }
        public int TotalBranches { get; private set; }
        public string FilePath { get; }
        public int FailureCount { get; private set; }
        public bool IsStale { get; private set; }
        public string ThresholdStatus { get; private set; }
        public bool IsExpanded
        {
            get => isExpanded;
            set { if (isExpanded == value) return; isExpanded = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded))); }
        }
        public double LinePercent => TotalLines == 0 ? 0 : CoveredLines * 100.0 / TotalLines;
        public double BranchPercent => TotalBranches == 0 ? 0 : CoveredBranches * 100.0 / TotalBranches;
        public double LineBarWidth => Math.Max(0, Math.Min(130, LinePercent * 1.3));
        public double BranchBarWidth => Math.Max(0, Math.Min(130, BranchPercent * 1.3));
        public string UncoveredLines => TotalLines == 0 ? "—" : $"{TotalLines - CoveredLines} / {TotalLines}";
        public string SymbolDescription => Key == "solution" ? "Solution" : Key.StartsWith("project:", StringComparison.Ordinal) ? "Project" : Key.StartsWith("method:", StringComparison.Ordinal) ? "Method" : "File";
        public string SymbolTooltip => SymbolDescription == "Method" ? Key.Substring(Key.IndexOf('|') + 1).Replace("::", ".") : FilePath ?? Name;
        public int Depth => SymbolDescription == "Project" ? 1 : SymbolDescription == "File" ? 2 : SymbolDescription == "Method" ? 3 : 0;
        public string AccessibleText => Name + ". " + CoverageText + ". " + UncoveredLines + " uncovered lines. " + StatusText;
        public FontWeight FontWeight => FilePath == null ? FontWeights.SemiBold : FontWeights.Normal;
        public ObservableCollection<CoverageTreeNode> Children { get; } = new ObservableCollection<CoverageTreeNode>();

        public string CoverageText => $"Line {FormatCoverage(CoveredLines, TotalLines)} · Branch {FormatCoverage(CoveredBranches, TotalBranches)}";
        public string LineCoverage => FormatCoverage(CoveredLines, TotalLines);
        public string BranchCoverage => FormatCoverage(CoveredBranches, TotalBranches);
        public string StatusText { get { var value = string.Join(" · ", new[] { ThresholdStatus,
            FailureCount > 0 ? $"{FailureCount} failed line{(FailureCount == 1 ? "" : "s")}" : string.Empty, IsStale ? "Stale" : string.Empty }.Where(item => item.Length > 0)); return value.Length == 0 ? "—" : value; } }
        public string DetailText => CoverageText
            + (ThresholdStatus.Length > 0 ? " · " + ThresholdStatus : string.Empty)
            + (FailureCount > 0 ? $" · {FailureCount} failed line{(FailureCount == 1 ? "" : "s")}" : string.Empty)
            + (IsStale ? " · Stale" : string.Empty);

        public static CoverageTreeNode Aggregate(string key, string name, IReadOnlyCollection<CoverageTreeNode> nodes) =>
            new CoverageTreeNode(key, name, nodes.Sum(node => node.CoveredLines), nodes.Sum(node => node.TotalLines),
                nodes.Sum(node => node.CoveredBranches), nodes.Sum(node => node.TotalBranches),
                nodes.Sum(node => node.FailureCount), nodes.Any(node => node.IsStale));

        public CoverageTreeNode WithTarget(string target) =>
            new CoverageTreeNode(Key, Name, CoveredLines, TotalLines, CoveredBranches, TotalBranches, FailureCount, IsStale, FilePath, target)
            { IsExpanded = IsExpanded };

        public void UpdateFrom(CoverageTreeNode source)
        {
            if (Name == source.Name && CoveredLines == source.CoveredLines && TotalLines == source.TotalLines
                && CoveredBranches == source.CoveredBranches && TotalBranches == source.TotalBranches
                && FailureCount == source.FailureCount && IsStale == source.IsStale && ThresholdStatus == source.ThresholdStatus)
                return;
            Name = source.Name;
            CoveredLines = source.CoveredLines;
            TotalLines = source.TotalLines;
            CoveredBranches = source.CoveredBranches;
            TotalBranches = source.TotalBranches;
            FailureCount = source.FailureCount;
            IsStale = source.IsStale;
            ThresholdStatus = source.ThresholdStatus;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        private static string FormatCoverage(int covered, int total) =>
            total == 0 ? "—" : $"{covered * 100.0 / total:0.0}% ({covered}/{total})";
    }
}
