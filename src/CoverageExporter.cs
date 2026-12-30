using System.Linq;
using Microsoft.VisualStudio.Shell;
using Microsoft.Win32;

namespace CodeCoverage
{
    internal static class CoverageExporter
    {
        public static void Export(CoverageWorkerClient worker)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (worker == null)
            {
                CoverageStore.SetStatus("Open a solution before exporting coverage.");
                return;
            }
            var dialog = new SaveFileDialog
            {
                Title = "Export Coverage Report",
                Filter = "CSV (*.csv)|*.csv|Markdown (*.md)|*.md|HTML (*.html)|*.html",
                FileName = "coverage-report",
                DefaultExt = ".csv",
                AddExtension = true
            };
            if (dialog.ShowDialog() == true)
                worker.Export(dialog.FileName, CoverageStore.GetFileSummaries().ToArray());
        }
    }
}
