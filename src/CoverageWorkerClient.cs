using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.Threading;

namespace CodeCoverage
{
    // Owned by the package on the UI thread. Deserialize snapshots off the UI thread.
    internal sealed class CoverageWorkerClient : IDisposable
    {
        private readonly JoinableTaskFactory joinableTasks;
        private readonly string solutionDirectory;
        private Process process;
        private StreamWriter input;
        private WorkerRequest configuration;
        private int revision;

        public CoverageWorkerClient(string solutionDirectory, JoinableTaskFactory joinableTasks)
        {
            this.solutionDirectory = solutionDirectory;
            this.joinableTasks = joinableTasks;
        }

        public void Configure(string resultsDirectory, string pathMappings)
        {
            configuration = new WorkerRequest
            {
                Action = "configure",
                SolutionDirectory = solutionDirectory,
                ResultsDirectory = resultsDirectory,
                ReportPathMappings = pathMappings,
                ParallelTestResultWindowSeconds = CoverageStyle.ParallelTestResultWindowSeconds,
                RetainMissingResultsSeconds = CoverageStyle.RetainMissingResultsSeconds,
                ExcludeGeneratedFiles = CoverageStyle.ExcludeGeneratedFiles,
                GeneratedFilePatterns = CoverageStyle.GeneratedFilePatterns,
                DiffBaseReference = CoverageStyle.DiffBaseReference,
                MinimumSolutionLineCoverage = CoverageStyle.MinimumSolutionLineCoverage,
                MinimumSolutionBranchCoverage = CoverageStyle.MinimumSolutionBranchCoverage,
                Revision = ++revision
            };
            Send(configuration);
        }

        public void RefreshNow() => Send(new WorkerRequest { Action = "refresh" });
        public void CancelTest() => Send(new WorkerRequest { Action = "cancel" });
        public void Clear() => Send(new WorkerRequest { Action = "clear" });

        public void Export(string path, FileCoverageSummary[] files) => Send(new WorkerRequest
        {
            Action = "export",
            ExportPath = path,
            ExportFiles = files
        });

        public void RunTest(string command) => Send(new WorkerRequest
        {
            Action = "run",
            SolutionDirectory = solutionDirectory,
            TestCommand = command,
            TestCommandTimeoutSeconds = CoverageStyle.TestCommandTimeoutSeconds
        });

        private void Send(WorkerRequest request)
        {
            try
            {
                if (process == null || process.HasExited)
                {
                    Dispose();
                    Start();
                    if (request != configuration) input.WriteLine(WorkerProtocol.Write(configuration));
                }
                input.WriteLine(WorkerProtocol.Write(request));
            }
            catch (Exception error)
            {
                Dispose();
                var message = "Could not start or contact the Neo-Test worker. Install the x64 .NET 11 runtime. " + error.Message;
                if (request.Action == "run") CoverageStore.SetTestRunStatus(message, false);
                CoverageStore.SetStatus(message);
            }
        }

        private void Start()
        {
            var extensionDirectory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var worker = Path.Combine(extensionDirectory, "Worker", "NeoTest.Worker.dll");
            if (!File.Exists(worker)) throw new FileNotFoundException("The extension is missing NeoTest.Worker.dll.", worker);
            var dotnet = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet", "dotnet.exe");
            if (!File.Exists(dotnet)) throw new FileNotFoundException("The .NET host was not found.", dotnet);
            var started = Process.Start(new ProcessStartInfo(dotnet, "\"" + worker + "\"")
            {
                WorkingDirectory = solutionDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            });
            process = started ?? throw new InvalidOperationException("The .NET host did not start.");
            _ = Task.Run(() => ReadUpdatesAsync(started));
            input = new StreamWriter(started.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
        }

        private async Task ReadUpdatesAsync(Process source)
        {
            string failure;
            using (source)
            {
                try
                {
                    var readErrors = source.StandardError.ReadToEndAsync();
                    string line;
                    while ((line = await source.StandardOutput.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        var update = WorkerProtocol.Read<WorkerUpdate>(line);
                        await joinableTasks.RunAsync(async () =>
                        {
                            await joinableTasks.SwitchToMainThreadAsync();
                            if (source != process || (update.Revision != 0 && revision != update.Revision)) return;
                            if (update.TestRunStatus != null)
                                CoverageStore.SetTestRunStatus(update.TestRunStatus, update.IsTestRunning ?? false);
                            if (update.TestRunOutput != null)
                                CoverageStore.SetTestRunOutput(update.TestRunOutput);
                            if (update.CompletedTests.HasValue && update.TotalTests.HasValue)
                                CoverageStore.SetTestRunProgress(update.CompletedTests.Value, update.TotalTests.Value);
                            if (update.Results != null)
                            {
                                DiffCoverage.Replace(update.ChangedLines);
                                CoverageStore.Replace(update.Results, new DateTime(update.GeneratedUtcTicks, DateTimeKind.Utc), update.Status);
                            }
                            else if (update.Status != null) CoverageStore.SetStatus(update.Status);
                        }).Task.ConfigureAwait(false);
                    }
                    failure = (await readErrors.ConfigureAwait(false)).Trim();
                }
                catch (Exception error) { failure = error.Message; }

                await joinableTasks.RunAsync(async () =>
                {
                    await joinableTasks.SwitchToMainThreadAsync();
                    if (source != process) return;
                    Dispose();
                    if (CoverageStore.IsTestRunning)
                        CoverageStore.SetTestRunStatus("The test command was interrupted because the Neo-Test worker stopped.", false);
                    CoverageStore.SetStatus("The Neo-Test worker stopped. Refresh coverage to restart it."
                        + (string.IsNullOrEmpty(failure) ? string.Empty : " " + failure));
                }).Task.ConfigureAwait(false);
            }
        }

        public void Dispose()
        {
            process = null;
            // Closing stdin lets the worker dispose its watcher and stop any active test process.
            try { input?.Dispose(); }
            catch (IOException) { }
            input = null;
        }
    }
}
