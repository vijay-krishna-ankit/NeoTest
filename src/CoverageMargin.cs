using System;
using System.ComponentModel.Composition;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using EnvDTE;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Editor;
using Microsoft.VisualStudio.Utilities;
using Microsoft.VisualStudio.Shell;

namespace CodeCoverage
{
    [Export(typeof(IWpfTextViewMarginProvider))]
    [Name(CoverageMargin.MarginName)]
    [Order(After = PredefinedMarginNames.LineNumber)]
    [MarginContainer(PredefinedMarginNames.Left)]
    [GridUnitType(GridUnitType.Pixel)]
    [GridCellLength(7)]
    [ContentType("text")]
    [TextViewRole(PredefinedTextViewRoles.Document)]
    internal sealed class CoverageMarginProvider : IWpfTextViewMarginProvider
    {
        [Import]
        internal ITextDocumentFactoryService DocumentFactory { get; set; }

        public IWpfTextViewMargin CreateMargin(IWpfTextViewHost host, IWpfTextViewMargin marginContainer)
        {
            ActivityLog.LogInformation("Neo-Test", "Creating the coverage rail for an editor view.");
            return new CoverageMargin(host.TextView, DocumentFactory);
        }
    }

    internal sealed class CoverageMargin : IWpfTextViewMargin
    {
        internal const string MarginName = "NeoTest.CoverageRail";
        private const double BarWidth = 4;
        private const double RailWidth = 7;
        private readonly IWpfTextView view;
        private readonly ITextDocumentFactoryService documentFactory;
        private readonly Canvas canvas = new Canvas { Width = RailWidth, ClipToBounds = true };
        private bool disposed;

        public CoverageMargin(IWpfTextView view, ITextDocumentFactoryService documentFactory)
        {
            this.view = view;
            this.documentFactory = documentFactory;
            AutomationProperties.SetName(canvas, "Code coverage markers");
            view.LayoutChanged += OnLayoutChanged;
            canvas.Loaded += OnLoaded;
            canvas.MouseLeftButtonUp += OnMouseLeftButtonUp;
            CoverageStore.Changed += OnCoverageChanged;
            CoverageStyle.Changed += OnStyleChanged;
        }

        public FrameworkElement VisualElement => canvas;
        public double MarginSize => RailWidth;
        public bool Enabled => !disposed;
        public ITextViewMargin GetTextViewMargin(string marginName) => marginName == MarginName ? this : null;

        private void OnLayoutChanged(object sender, TextViewLayoutChangedEventArgs e) => Redraw();
        private void OnLoaded(object sender, RoutedEventArgs e) => Redraw();
        private void OnCoverageChanged(object sender, EventArgs e) => ScheduleRedraw();
        private void OnStyleChanged(object sender, EventArgs e) => ScheduleRedraw();

        private void ScheduleRedraw()
        {
            if (disposed) return;
            ThreadHelper.JoinableTaskFactory.Run(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (!disposed) Redraw();
            });
        }

        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(e.OriginalSource is FrameworkElement target) || !(target.Tag is int lineNumber)) return;
            var test = CoverageStore.GetFirstFailedTest(GetDocumentPath(), lineNumber);
            if (test == null) return;
            FailedTestNavigator.Open(test);
            e.Handled = true;
        }

        private void Redraw()
        {
            if (disposed) return;
            canvas.Children.Clear();
            if (!documentFactory.TryGetTextDocument(view.TextDataModel.DocumentBuffer, out var document)) return;
            var coveredBrush = CreateBrush(CoverageStyle.CoveredColor);
            var uncoveredBrush = CreateBrush(CoverageStyle.UncoveredColor);
            var failedBrush = CreateBrush(CoverageStyle.FailedColor);
            var highContrast = SystemParameters.HighContrast;
            var isStale = CoverageStore.IsStale(document.FilePath);
            Border activeBar = null;
            var activeBarStart = 0d;
            var previousCoveredLine = -2;
            CoverageLineState activeBarState = CoverageLineState.None;
            var activeBarIsChanged = false;
            foreach (var textLine in view.TextViewLines)
            {
                var lineNumber = textLine.Start.GetContainingLine().LineNumber + 1;
                var top = textLine.Top - view.ViewportTop;
                var state = CoverageStore.GetState(document.FilePath, lineNumber);
                var isChanged = CoverageStore.IsChangedLine(document.FilePath, lineNumber);
                if (state == CoverageLineState.None)
                {
                    activeBar = null;
                    previousCoveredLine = -2;
                    activeBarState = CoverageLineState.None;
                    activeBarIsChanged = false;
                    continue;
                }

                // Consecutive covered source lines intentionally share one uninterrupted marker.
                // A wrapped display line has the same source line number and therefore remains in the run.
                if (activeBar != null
                    && activeBarState == state
                    && activeBarIsChanged == isChanged
                    && (lineNumber == previousCoveredLine || lineNumber == previousCoveredLine + 1))
                {
                    activeBar.Height = Math.Max(1, top + textLine.Height - activeBarStart);
                }
                else
                {
                    activeBarStart = top;
                    var brush = highContrast ? SystemColors.WindowTextBrush
                        : state == CoverageLineState.Failed ? failedBrush
                        : state == CoverageLineState.Covered ? coveredBrush : uncoveredBrush;
                    activeBar = new Border
                    {
                        IsHitTestVisible = false,
                        Width = BarWidth,
                        Height = Math.Max(1, textLine.Height),
                        // Failed runs use a double rail. In High Contrast, uncovered runs use a single rail.
                        Background = state != CoverageLineState.Failed && (!highContrast || state == CoverageLineState.Covered)
                            ? brush : null,
                        CornerRadius = new CornerRadius(1),
                        Opacity = isStale && !highContrast ? 0.42 : 1,
                        BorderThickness = state == CoverageLineState.Failed ? new Thickness(1, 0, 1, 0)
                            : highContrast && state == CoverageLineState.Uncovered ? new Thickness(1, 0, 0, 0) : new Thickness(0),
                        BorderBrush = brush
                    };
                    Canvas.SetTop(activeBar, activeBarStart);
                    canvas.Children.Add(activeBar);
                }

                if (isChanged && lineNumber != previousCoveredLine)
                {
                    var tick = new Rectangle
                    {
                        Width = RailWidth - BarWidth,
                        Height = 2,
                        Fill = highContrast ? SystemColors.WindowTextBrush
                            : state == CoverageLineState.Uncovered ? failedBrush : coveredBrush,
                        IsHitTestVisible = false
                    };
                    Canvas.SetLeft(tick, BarWidth);
                    Canvas.SetTop(tick, top + Math.Max(0, (textLine.Height - tick.Height) / 2));
                    canvas.Children.Add(tick);
                }
                AddLineTarget(canvas, document.FilePath, lineNumber, state, isStale, top, textLine.Height);
                previousCoveredLine = lineNumber;
                activeBarState = state;
                activeBarIsChanged = isChanged;
            }
        }

        internal static void AddLineTarget(Canvas surface, string path, int lineNumber, CoverageLineState state,
            bool isStale, double top, double height)
        {
            // Hit targets are separate from the painted runs, including wrapped display lines.
            var description = $"Line {lineNumber}. " + CreateToolTip(path, lineNumber, state, isStale);
            var target = new Border
            {
                Width = RailWidth,
                Height = Math.Max(1, height),
                Background = Brushes.Transparent,
                ToolTip = description,
                Tag = lineNumber,
                Cursor = state == CoverageLineState.Failed ? Cursors.Hand : null
            };
            AutomationProperties.SetName(target, description);
            Panel.SetZIndex(target, 1);
            Canvas.SetTop(target, top);
            surface.Children.Add(target);
        }

        private static SolidColorBrush CreateBrush(System.Drawing.Color color)
        {
            var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(color.A, color.R, color.G, color.B));
            brush.Freeze();
            return brush;
        }

        private static string CreateToolTip(string path, int lineNumber, CoverageLineState state, bool isStale)
        {
            var description = state == CoverageLineState.Failed
                ? "A related test failed. Click to open the first failing test."
                : state == CoverageLineState.Covered ? "Covered by the latest test run." : "Not covered by the latest test run.";
            var details = CoverageStore.GetLineDetails(path, lineNumber);
            if (details != null)
            {
                description += " Hits: " + details.Hits + ".";
                if (details.TotalBranches > 0)
                    description += " Branches: " + details.CoveredBranches + "/" + details.TotalBranches + ".";
            }
            if (CoverageStore.IsChangedLine(path, lineNumber)) description += " This is a changed source line.";
            return isStale ? description + " Coverage is stale because the source changed after the run." : description;
        }

        private string GetDocumentPath()
            => documentFactory.TryGetTextDocument(view.TextDataModel.DocumentBuffer, out var document) ? document.FilePath : null;

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            view.LayoutChanged -= OnLayoutChanged;
            canvas.Loaded -= OnLoaded;
            canvas.MouseLeftButtonUp -= OnMouseLeftButtonUp;
            CoverageStore.Changed -= OnCoverageChanged;
            CoverageStyle.Changed -= OnStyleChanged;
        }
    }

    internal static class FailedTestNavigator
    {
        public static void Open(FailedTestLocation failure)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var dte = Package.GetGlobalService(typeof(DTE)) as DTE;
            if (dte == null || string.IsNullOrWhiteSpace(failure.TestPath)) return;

            var window = dte.ItemOperations.OpenFile(failure.TestPath);
            window.Activate();
            if (dte.ActiveDocument?.Object("TextDocument") is TextDocument document)
                document.Selection.GotoLine(failure.TestLine, true);
        }
    }
}
