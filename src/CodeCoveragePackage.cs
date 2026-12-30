using System;
using System.ComponentModel.Design;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Threading;
using EnvDTE;
using Task = System.Threading.Tasks.Task;

namespace CodeCoverage
{
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true, RegisterUsing = RegistrationMethod.CodeBase)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideSettingsManifest]
    [ProvideSettingsObserver(typeof(CoverageSettingsObserver))]
    [ProvideToolWindow(typeof(CoverageDetailsToolWindow))]
    [ProvideAutoLoad(Microsoft.VisualStudio.Shell.Interop.UIContextGuids80.SolutionExists, PackageAutoLoadFlags.BackgroundLoad)]
    [System.Runtime.InteropServices.Guid(PackageGuids.PackageString)]
    public sealed class CodeCoveragePackage : AsyncPackage
    {
        private CoverageWorkerClient worker;
        private DTE dte;
        private SolutionEvents solutionEvents;

        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            var commandService = await GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            commandService?.AddCommand(new MenuCommand(
                (_, __) => { worker?.Clear(); CoverageStore.Clear(); },
                new CommandID(PackageGuids.CommandSet, 0x0100)));
            commandService?.AddCommand(new MenuCommand((_, __) => OpenCoverageDetails(),
                new CommandID(PackageGuids.CommandSet, 0x0101)));
            commandService?.AddCommand(new MenuCommand((_, __) => RunTestsWithCoverage(),
                new CommandID(PackageGuids.CommandSet, 0x0102)));
            commandService?.AddCommand(new MenuCommand((_, __) => CoverageNavigator.MoveToNext(CoverageLineState.Uncovered),
                new CommandID(PackageGuids.CommandSet, 0x0103)));
            commandService?.AddCommand(new MenuCommand((_, __) => CoverageNavigator.MoveToNext(CoverageLineState.Failed),
                new CommandID(PackageGuids.CommandSet, 0x0104)));
            commandService?.AddCommand(new MenuCommand((_, __) => CoverageExporter.Export(worker),
                new CommandID(PackageGuids.CommandSet, 0x0105)));
            commandService?.AddCommand(new MenuCommand((_, __) => CancelTestCommand(),
                new CommandID(PackageGuids.CommandSet, 0x0106)));
            commandService?.AddCommand(new MenuCommand((_, __) => RunTestsForCurrentFile(),
                new CommandID(PackageGuids.CommandSet, 0x0107)));
            commandService?.AddCommand(new MenuCommand((_, __) => RefreshCoverage(),
                new CommandID(PackageGuids.CommandSet, 0x0108)));
            commandService?.AddCommand(new MenuCommand((_, __) => OpenSettings(),
                new CommandID(PackageGuids.CommandSet, 0x0109)));

            dte = await GetServiceAsync(typeof(DTE)) as DTE;
            if (dte != null)
            {
                solutionEvents = dte.Events.SolutionEvents;
                solutionEvents.Opened += OnSolutionOpened;
                solutionEvents.AfterClosing += OnSolutionAfterClosing;
                CoverageStyle.Changed += OnCoverageStyleChanged;
                CoverageStore.CoverageCategoryDropped += OnCoverageCategoryDropped;
                CoverageStore.RefreshRequested += OnRefreshRequested;
                RecreateWatcher();
            }
        }

        protected override void Dispose(bool disposing)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (disposing)
            {
                CoverageStyle.Changed -= OnCoverageStyleChanged;
                CoverageStore.CoverageCategoryDropped -= OnCoverageCategoryDropped;
                CoverageStore.RefreshRequested -= OnRefreshRequested;
                if (solutionEvents != null)
                {
                    solutionEvents.Opened -= OnSolutionOpened;
                    solutionEvents.AfterClosing -= OnSolutionAfterClosing;
                }
                worker?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void OnSolutionOpened()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            RecreateWatcher();
        }

        private void OnSolutionAfterClosing()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            worker?.Dispose();
            worker = null;
            CoverageStore.SetTestRunStatus(string.Empty, false);
            CoverageStore.Clear();
            CoverageStore.SetStatus("Open a solution to watch for coverage reports.");
        }

        private void OnCoverageStyleChanged(object sender, EventArgs e)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            worker?.Configure(NormalizeResultsDirectory(CoverageStyle.ResultsDirectory),
                CoverageStyle.ReportPathMappings);
        }

        private void RecreateWatcher()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            worker?.Dispose();
            worker = null;
            CoverageStore.SetTestRunStatus(string.Empty, false);
            var solutionPath = dte?.Solution?.FullName;
            if (string.IsNullOrWhiteSpace(solutionPath)) return;
            worker = new CoverageWorkerClient(System.IO.Path.GetDirectoryName(solutionPath), JoinableTaskFactory);
            OnCoverageStyleChanged(this, EventArgs.Empty);
        }

        private void RunTestsForCurrentFile()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var path = dte?.ActiveDocument?.FullName;
            if (string.IsNullOrWhiteSpace(path))
            {
                CoverageStore.SetStatus("Open a source file before running tests for the current file.");
                return;
            }
            var template = CoverageStyle.CurrentFileTestCommand;
            if (string.IsNullOrWhiteSpace(template))
                template = GetBenchCurrentFileTestCommand(dte?.Solution?.FullName, CoverageStyle.ResultsDirectory);
            if (string.IsNullOrWhiteSpace(template))
            {
                const string message = "Set Current file test command in Tools → Options → Neo-Test → Test execution. Use {file} and {name} placeholders.";
                CoverageStore.SetStatus(message);
                VsShellUtilities.ShowMessageBox(this, message, "Neo-Test",
                    OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                return;
            }
            var fileArgument = "\"" + path.Replace("\"", "\"\"") + "\"";
            var command = template
                .Replace("{file}", fileArgument)
                .Replace("{name}", System.IO.Path.GetFileName(path));
            RunTestsWithCoverage(command);
        }

        private void RunTestsWithCoverage(string command = null)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            OpenCoverageDetails();
            var testCommand = command ?? CoverageStyle.TestCommand;
            if (command == null && string.IsNullOrWhiteSpace(testCommand))
                testCommand = GetBenchTestCommand(dte?.Solution?.FullName, CoverageStyle.ResultsDirectory);
            if (string.IsNullOrWhiteSpace(testCommand))
            {
                const string message = "Set Test command in Tools → Options → Neo-Test → Test execution before running tests with coverage.";
                CoverageStore.SetTestRunStatus(message, false);
                CoverageStore.SetStatus(message);
                VsShellUtilities.ShowMessageBox(this, message, "Neo-Test",
                    OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                return;
            }

            if (worker == null)
            {
                const string message = "Open a solution before running tests with coverage.";
                CoverageStore.SetTestRunStatus(message, false);
                CoverageStore.SetStatus(message);
                VsShellUtilities.ShowMessageBox(this, message, "Neo-Test",
                    OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
                return;
            }
            CoverageStore.SetTestRunStatus("Starting configured test command…", true);
            worker.RunTest(testCommand);
        }

        internal static string GetBenchTestCommand(string solutionPath, string resultsDirectory)
        {
            if (string.IsNullOrWhiteSpace(solutionPath)
                || !string.Equals(System.IO.Path.GetFileName(solutionPath), "NeoTest.Bench.slnx", StringComparison.OrdinalIgnoreCase))
                return null;
            var directory = System.IO.Path.GetDirectoryName(solutionPath);
            if (!System.IO.File.Exists(System.IO.Path.Combine(directory, "Invoke-Bench.ps1"))
                || !System.IO.File.Exists(System.IO.Path.Combine(directory, "Bench.Tests", "Bench.Tests.csproj")))
                return null;
            if (string.Equals(resultsDirectory, "TestResults", StringComparison.OrdinalIgnoreCase))
                return @"pwsh -NoProfile -File .\Invoke-Bench.ps1 -Scenario Full";
            if (string.Equals(resultsDirectory, "AlternateResults", StringComparison.OrdinalIgnoreCase))
                return @"pwsh -NoProfile -File .\Invoke-Bench.ps1 -Scenario Full -ResultsDirectory AlternateResults";
            return null;
        }

        internal static string GetBenchCurrentFileTestCommand(string solutionPath, string resultsDirectory)
        {
            var command = GetBenchTestCommand(solutionPath, resultsDirectory);
            return command == null ? null : command + " -File {file}";
        }

        private void CancelTestCommand()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (worker == null) CoverageStore.SetStatus("No configured test command is running.");
            else worker.CancelTest();
        }

        private void RefreshCoverage()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (worker == null)
            {
                CoverageStore.SetStatus("Open a solution before refreshing coverage reports.");
                return;
            }
            worker.RefreshNow();
        }

        private void OnRefreshRequested(object sender, EventArgs e)
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                RefreshCoverage();
            }).FileAndForget("CodeCoverage/RefreshRequested");
        }

        private void OnCoverageCategoryDropped(object sender, CoverageCategoryChangedEventArgs e)
        {
            if (!CoverageStyle.NotifyOnCoverageCategoryDrop || e.Paths.Count == 0) return;
            JoinableTaskFactory.RunAsync(async () =>
            {
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                if (DisposalToken.IsCancellationRequested) return;
                var fileNames = string.Join(", ", e.Paths.Take(3).Select(System.IO.Path.GetFileName));
                var suffix = e.Paths.Count > 3 ? " and " + (e.Paths.Count - 3) + " more" : string.Empty;
                VsShellUtilities.ShowMessageBox(this, "Coverage dropped to a lower category for " + fileNames + suffix + ".",
                    "Neo-Test", OLEMSGICON.OLEMSGICON_WARNING, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
            }).FileAndForget("CodeCoverage/CoverageCategoryDrop");
        }

        private static string NormalizeResultsDirectory(string value)
        {
            var directory = string.IsNullOrWhiteSpace(value) ? "TestResults" : value.Trim();
            if (directory == "." || System.IO.Path.IsPathRooted(directory)) return "TestResults";
            try
            {
                var segments = directory.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                return segments.Any(segment => segment == "." || segment == "..") ? "TestResults" : directory;
            }
            catch (ArgumentException) { return "TestResults"; }
            catch (NotSupportedException) { return "TestResults"; }
        }

        private void OpenCoverageDetails()
        {
            JoinableTaskFactory.RunAsync(async () =>
            {
                var window = await ShowToolWindowAsync(typeof(CoverageDetailsToolWindow), 0, true, DisposalToken);
                await JoinableTaskFactory.SwitchToMainThreadAsync();
                var frame = window?.Frame as IVsWindowFrame;
                frame?.Show();
            }).FileAndForget("CodeCoverage/OpenCoverageDetails");
        }

        private void OpenSettings()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            dte?.ExecuteCommand("Tools.Options");
        }
    }
}
