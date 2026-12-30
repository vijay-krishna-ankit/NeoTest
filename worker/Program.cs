using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CodeCoverage;

Console.InputEncoding = new UTF8Encoding(false);
Console.OutputEncoding = new UTF8Encoding(false);
var outputLock = new object();
CoverageReportWatcher watcher = null;
CancellationTokenSource testCancellation = null;
Task test = Task.CompletedTask;

void Publish(WorkerUpdate update)
{
    lock (outputLock) Console.WriteLine(WorkerProtocol.Write(update));
}

void SetStatus(string status) => Publish(new WorkerUpdate { Status = status });
void SetTestStatus(string status, bool running, string output = null) => Publish(new WorkerUpdate
{
    Status = status,
    TestRunStatus = status,
    TestRunOutput = output,
    IsTestRunning = running
});

try
{
    while (await Console.In.ReadLineAsync() is { } line)
    {
        var request = WorkerProtocol.Read<WorkerRequest>(line);
        switch (request.Action)
        {
            case "configure":
                var previous = watcher;
                previous?.Dispose();
                watcher = null;
                CoveragePathMapper.Configure(request.ReportPathMappings);
                try { watcher = new CoverageReportWatcher(request, Publish, previous); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    Publish(new WorkerUpdate { Revision = request.Revision, Status = "Could not watch coverage reports: " + error.Message });
                }
                break;
            case "refresh":
                watcher?.RefreshNow();
                break;
            case "clear":
                watcher?.Clear();
                break;
            case "export":
                try
                {
                    CoverageExporter.Export(request.ExportPath, request.ExportFiles);
                    SetStatus("Coverage report exported to " + request.ExportPath + ".");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    SetStatus("Coverage export failed: " + error.Message);
                }
                break;
            case "run":
                if (!test.IsCompleted)
                {
                    SetTestStatus("The configured test command is already running.", true);
                    break;
                }
                testCancellation?.Dispose();
                testCancellation = new CancellationTokenSource();
                test = RunTestsAsync(request, testCancellation.Token);
                break;
            case "cancel":
                if (test.IsCompleted) SetStatus("No configured test command is running.");
                else
                {
                    SetTestStatus("Cancelling the configured test command…", true);
                    testCancellation.Cancel();
                }
                break;
        }
    }
}
finally
{
    watcher?.Dispose();
    testCancellation?.Cancel();
    await test;
    testCancellation?.Dispose();
}

async Task RunTestsAsync(WorkerRequest request, CancellationToken cancellationToken)
{
    SetTestStatus("Running configured test command…", true);
    var startInfo = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/d /s /c \"" + request.TestCommand + "\"")
    {
        WorkingDirectory = request.SolutionDirectory,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    try
    {
        using var process = new Process { StartInfo = startInfo };
        string lastOutput = null;
        long lastPublished = 0;
        var progressLock = new object();
        var progressTotal = 0;
        var progressCompleted = 0;
        void RecordOutput(object sender, DataReceivedEventArgs args)
        {
            if (string.IsNullOrWhiteSpace(args.Data)) return;
            var line = args.Data.Trim();
            var marker = Regex.Match(line, @"^##NEOTEST_PROGRESS##\s+(\d+)/(\d+)$", RegexOptions.CultureInvariant);
            if (marker.Success)
            {
                if (int.TryParse(marker.Groups[1].Value, out var completed)
                    && int.TryParse(marker.Groups[2].Value, out var total)
                    && total > 0 && total <= 10000000 && completed <= total)
                {
                    lock (progressLock)
                    {
                        if ((progressTotal == 0 || progressTotal == total) && completed >= progressCompleted)
                        {
                            progressTotal = total;
                            progressCompleted = completed;
                            Publish(new WorkerUpdate { CompletedTests = completed, TotalTests = total });
                        }
                    }
                }
                return;
            }
            if (line.Length > 512) line = line.Substring(0, 512) + "…";
            Interlocked.Exchange(ref lastOutput, line);
            var now = Environment.TickCount64;
            var previous = Interlocked.Read(ref lastPublished);
            if (now - previous >= 500 && Interlocked.CompareExchange(ref lastPublished, now, previous) == previous)
                Publish(new WorkerUpdate { TestRunOutput = line });
        }
        process.OutputDataReceived += RecordOutput;
        process.ErrorDataReceived += RecordOutput;
        process.Start();
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(request.TestCommandTimeoutSeconds));
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            // Drain asynchronous output handlers before publishing completion so late
            // test results cannot leak into a subsequent run.
            process.WaitForExit();
            SetTestStatus(process.ExitCode == 0
                ? "Test command completed."
                : "Test command exited with code " + process.ExitCode + "."
                    + (lastOutput == null ? " Check the test output for details." : " Last output: " + lastOutput), false, lastOutput);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            // Cancel the test host and descendants launched through cmd.exe.
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) when (process.HasExited) { }
            }
            await process.WaitForExitAsync();
            process.WaitForExit();
            SetTestStatus(cancellationToken.IsCancellationRequested
                ? "The configured test command was cancelled."
                : "The configured test command timed out after " + request.TestCommandTimeoutSeconds + " seconds and was stopped.", false, lastOutput);
        }
    }
    catch (Exception error)
    {
        SetTestStatus("The configured test command failed: " + error.Message, false);
    }
}
