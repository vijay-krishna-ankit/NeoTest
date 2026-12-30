using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities.UnifiedSettings;

namespace CodeCoverage
{
    [Guid("DCD9197B-8F08-4E4A-8E30-58B814E6A28F")]
    internal sealed class CoverageSettingsObserver : SettingsObserver
    {
        private bool reloadPending;

        public CoverageSettingsObserver(SettingsObserverArguments args)
            : base(args, callOnMainThread: true)
        {
        }

        protected override string[] ObservedMonikerPatterns { get; } = new[] { "neoTest.*" };

        protected override void SettingChanged(string moniker)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (reloadPending || DisposalToken.IsCancellationRequested) return;
            reloadPending = true;

            // A profile update may change several settings in a single notification.
            JoinableTaskFactory.RunAsync(async () =>
            {
                await TaskScheduler.Default;
                await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
                reloadPending = false;
                if (!DisposalToken.IsCancellationRequested) Reload();
            }).FileAndForget("CodeCoverage/ReloadSettings");
        }

        private void Reload()
        {
            var good = Math.Max(1, Math.Min(100, Read("badge.goodCoverageThreshold", 80)));
            var warning = Math.Max(0, Math.Min(good - 1, Read("badge.warningCoverageThreshold", 50)));
            CoverageStyle.SetOptions(
                ReadColor("appearance.coveredLineColor", Color.FromArgb(255, 46, 160, 67)),
                ReadColor("appearance.uncoveredLineColor", Color.FromArgb(255, 128, 128, 128)),
                ReadColor("appearance.failedTestLineColor", Color.FromArgb(255, 220, 53, 69)),
                good, warning,
                Read("filtering.alwaysIncludeProjects", ""),
                Read("filtering.alwaysExcludeProjects", ""));
            CoverageStyle.ExcludeGeneratedFiles = Read("filtering.excludeGeneratedFiles", true);
            CoverageStyle.GeneratedFilePatterns = Read("filtering.generatedFilePatterns", "*.g.cs;*.g.i.cs;*.designer.cs;*.generated.cs;AssemblyInfo.cs");
            CoverageStyle.TestCommand = Read("testExecution.testCommand", "");
            CoverageStyle.CurrentFileTestCommand = Read("testExecution.currentFileTestCommand", "");
            CoverageStyle.TestCommandTimeoutSeconds = Math.Max(10, Math.Min(3600, Read("testExecution.testCommandTimeoutSeconds", 600)));
            CoverageStyle.ResultsDirectory = Read("reports.resultsDirectory", "TestResults");
            CoverageStyle.ParallelTestResultWindowSeconds = Math.Max(1, Math.Min(120, Read("reports.parallelTestResultWindowSeconds", 15)));
            CoverageStyle.ReportPathMappings = Read("reports.reportPathMappings", "");
            CoverageStyle.RetainMissingResultsSeconds = Math.Max(0, Math.Min(300, Read("reports.retainMissingResultsSeconds", 30)));
            CoverageStyle.NotifyOnCoverageCategoryDrop = Read("notifications.notifyOnCoverageCategoryDrop", true);
            CoverageStyle.ProjectCoverageThresholds = Read("qualityGates.projectCoverageThresholds", "");
            CoverageStyle.MinimumSolutionLineCoverage = Math.Max(0, Math.Min(100, Read("qualityGates.minimumSolutionLineCoverage", 0)));
            CoverageStyle.MinimumSolutionBranchCoverage = Math.Max(0, Math.Min(100, Read("qualityGates.minimumSolutionBranchCoverage", 0)));
            var diffBase = Read("diff.diffBaseReference", "HEAD");
            CoverageStyle.DiffBaseReference = string.IsNullOrWhiteSpace(diffBase) ? "HEAD" : diffBase.Trim();
            CoveragePathMapper.Configure(CoverageStyle.ReportPathMappings);
            CoverageStyle.NotifyChanged();
        }

        private T Read<T>(string key, T fallback) =>
            TryGetSettingValue<T>("neoTest." + key, out var value, SettingReadOptions.RequireRegistration)
                ? value : fallback;

        private Color ReadColor(string key, Color fallback)
        {
            var value = Read<string>(key, null);
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            try
            {
                // Accept both hexadecimal values and the legacy profile's RGB or ARGB strings.
                return (Color)TypeDescriptor.GetConverter(typeof(Color)).ConvertFromInvariantString(value);
            }
            catch (ArgumentException) { return fallback; }
            catch (FormatException) { return fallback; }
            catch (NotSupportedException) { return fallback; }
        }
    }

    internal static class CoverageStyle
    {
        private static Color coveredColor = Color.FromArgb(255, 46, 160, 67);
        private static Color uncoveredColor = Color.FromArgb(255, 128, 128, 128);
        private static Color failedColor = Color.FromArgb(255, 220, 53, 69);
        public static event EventHandler Changed;
        public static Color CoveredColor => coveredColor;
        public static Color UncoveredColor => uncoveredColor;
        public static Color FailedColor => failedColor;
        public static int GoodCoverageThreshold { get; private set; } = 80;
        public static int WarningCoverageThreshold { get; private set; } = 50;
        public static string AlwaysIncludeProjects { get; private set; } = string.Empty;
        public static string AlwaysExcludeProjects { get; private set; } = string.Empty;
        public static string TestCommand { get; set; } = string.Empty;
        public static string CurrentFileTestCommand { get; set; } = string.Empty;
        public static string ReportPathMappings { get; set; } = string.Empty;
        public static string DiffBaseReference { get; set; } = "HEAD";
        public static int MinimumSolutionLineCoverage { get; set; }
        public static int MinimumSolutionBranchCoverage { get; set; }
        public static int TestCommandTimeoutSeconds { get; set; } = 600;
        public static string ResultsDirectory { get; set; } = "TestResults";
        public static int ParallelTestResultWindowSeconds { get; set; } = 15;
        public static int RetainMissingResultsSeconds { get; set; } = 30;
        public static bool ExcludeGeneratedFiles { get; set; } = true;
        public static string GeneratedFilePatterns { get; set; } = "*.g.cs;*.g.i.cs;*.designer.cs;*.generated.cs;AssemblyInfo.cs";
        public static bool NotifyOnCoverageCategoryDrop { get; set; } = true;
        public static string ProjectCoverageThresholds { get; set; } = string.Empty;

        public static void SetOptions(Color covered, Color uncovered, Color failed, int goodThreshold, int warningThreshold,
            string alwaysIncludeProjects, string alwaysExcludeProjects)
        {
            coveredColor = covered;
            uncoveredColor = uncovered;
            failedColor = failed;
            GoodCoverageThreshold = goodThreshold;
            WarningCoverageThreshold = warningThreshold;
            AlwaysIncludeProjects = alwaysIncludeProjects ?? string.Empty;
            AlwaysExcludeProjects = alwaysExcludeProjects ?? string.Empty;
        }

        public static void NotifyChanged() => Changed?.Invoke(null, EventArgs.Empty);
    }
}
