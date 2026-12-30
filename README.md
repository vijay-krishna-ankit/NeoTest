# Neo-Test

Neo-Test is a Visual Studio VSIX extension that brings test results and code coverage into the editor. It watches a solution-relative results directory, reads coverage reports as they arrive, and marks the corresponding source lines.

Neo-Test uses the Visual Studio 2026 SDK for its editor rail, badge, commands, tool window, and Unified Settings integration. These run inside Visual Studio on .NET Framework 4.8.1. The VSIX also includes a .NET 11 worker for report watching, parsing, merging, Git diff coverage, solution quality gates, report exports, and test command execution.

## Why Neo-Test?

Coverage is most useful at the point where you edit code. Neo-Test keeps the latest test coverage, failed-test locations, and file-level summary in Visual Studio so you can see what to test next without switching to a separate report viewer.

## Visual tour

![Illustrative Neo-Test editor markers and Coverage Details panel](docs/neo-test-visual-tour.svg)

The diagram is an illustration of the implemented UI, not a captured Visual Studio screenshot. It shows the editor rail, the file badge, and the Coverage Details view. Replace it with real in-IDE screenshots or a short GIF before a public release.

## Compatibility and prerequisites

| Requirement | Details |
| --- | --- |
| Host | Visual Studio 2026 version 18.12 or later on Windows. |
| To run | The x64 .NET 11 runtime installed at the standard Windows location. The .NET 11 SDK also includes this runtime. |
| To build from source | .NET 11 SDK; Visual Studio 2026 version 18.12 or later with the **Visual Studio extension development** workload and the .NET Framework 4.8.1 targeting pack. |
| To consume reports | Cobertura or OpenCover XML; TRX is optional and supplies failed-test locations. |
| Changed-line coverage | Git is required only when using the Changed filter or diff-base setting. |

## What it does

- Shows a narrow editor-margin marker for each reportable line:
  - **Green** — covered.
  - **Gray** — reportable but not covered.
  - **Red** — appears in a failed test's TRX stack trace; this takes precedence over coverage.
- Provides per-line tooltips with hit and branch counts, including when several lines share a continuous rail. A double rail marks failed lines and clicking it opens the related failed test location. Changed lines have a short tick beside the rail.
- Adds a per-file coverage badge to the top-right of a covered editor: green, amber, or red based on configurable line-coverage thresholds.
- Detects source files changed after the report was generated and fades their markers/badges so stale results are clear.
- Displays solution, project, and file line/branch coverage in a Coverage Details tool window. Search and file filters show a separate visible-file summary. Project and solution totals reflect the full included scope. Use Ctrl+F to search and Enter or double-click to open a file.
- Supports solution and per-project coverage targets, changed-line coverage based on `git diff`, CSV/Markdown/HTML export, and notifications when a file's badge category drops.
- Can optionally run a configured coverage command or a current-file test command from Visual Studio.

## Supported input

Neo-Test scans the configured results directory and all of its subdirectories for:

| Purpose | File name pattern |
| --- | --- |
| Coverage | `*.cobertura.xml` (for example, Coverlet Cobertura output) |
| Coverage | `*.opencover.xml` |
| Failed-test locations | `*.trx` |

Coverage reports are merged. File-system events are debounced so parallel test runs do not temporarily show partial results. A cached copy of unchanged reports avoids rereading every report on each update.

By default the results directory is `TestResults` below the solution directory. It must be a relative, non-traversing path; change it in Neo-Test Settings if your test runner writes elsewhere. During a brief report cleanup/replacement window, the last valid result is retained for 30 seconds by default.

## Install from source

1. Install Visual Studio 2026 version 18.12 or later with the **Visual Studio extension development** workload, the .NET 11 SDK, and the .NET Framework 4.8.1 targeting pack.
2. Open [NeoTest.slnx](NeoTest.slnx).
3. Restore and build the `NeoTest` project.
4. Install the generated VSIX, normally at `src/bin/<Configuration>/net481/Neo-Test.vsix`.
5. Restart Visual Studio if prompted, then open a solution to begin watching its results directory.

Package versions are centrally managed in [Directory.Packages.props](Directory.Packages.props).

## Quick start

For a ready-to-run Visual Studio demo of coverage, failing tests, and settings, open the [Neo-Test test bench](test-bench/README.md).

Run tests from the solution directory and ensure the resulting report files end up below the solution's `TestResults` directory. This Coverlet example emits a Cobertura report; add a TRX logger to show failed-test locations:

```powershell
dotnet test .\tests\MyProject.Tests\MyProject.Tests.csproj `
  --results-directory .\TestResults `
  --logger "trx;LogFileName=tests.trx" `
  /p:CollectCoverage=true `
  /p:CoverletOutputFormat=cobertura `
  /p:CoverletOutput=TestResults/coverage
```

Replace the test-project path for your solution. If the runner writes files elsewhere, either adjust its output path or set **Results directory** in Neo-Test Settings.

As reports are written, open editors refresh automatically. The **Extensions → Neo-Test** menu provides commands to open Coverage Details, refresh or clear results, export a report, navigate to the next uncovered or failed-test line, and run/cancel configured test commands.

**Run Tests with Coverage** opens Coverage Details immediately. While the configured command runs, the window shows its latest output and a progress bar; it then shows the completion, failure, timeout, or cancellation status. Commands that report test counts show completed/total and a percentage; other commands use an indeterminate bar. Neo-Test runs the command outside Visual Studio, so that run is not reflected in Test Explorer.

To report progress from a custom command, write a line such as `##NEOTEST_PROGRESS## 3/10` to standard output whenever the completed-test count changes. Start with `##NEOTEST_PROGRESS## 0/10` once the selected total is known. Count passed, failed, and skipped tests as completed, keep the total fixed for the run, and only report counts supplied by the test runner. Neo-Test ignores invalid, decreasing, or inconsistent counts. The [test bench](test-bench/README.md) demonstrates this protocol.

Default keyboard shortcuts:

| Command | Shortcut |
| --- | --- |
| Clear Coverage | `Ctrl+Alt+K, C` |
| Open Coverage Details | `Ctrl+Alt+K, D` |
| Run Tests with Coverage | `Ctrl+Alt+K, R` |
| Next Uncovered Line | `Ctrl+Alt+K, U` |
| Next Failed-Test Line | `Ctrl+Alt+K, F` |
| Export Coverage Report | `Ctrl+Alt+K, E` |
| Cancel Tests with Coverage | `Ctrl+Alt+K, X` |
| Run Tests for Current File | `Ctrl+Alt+K, T` |
| Refresh Coverage | `Ctrl+Alt+K, A` |
| Open Settings | `Ctrl+Alt+K, S` |

Press the keys after the comma as a second step. You can rebind commands in Visual Studio's Keyboard options. The earlier `Ctrl+Alt+U` and `Ctrl+Alt+F` defaults conflicted with Visual Studio commands and have been replaced.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| No editor markers | Verify the report exists under the configured relative results directory and has a supported filename suffix. Use **Refresh Neo-Test Coverage** after producing it. |
| Coverage Details says no report was found | Confirm the command is being run for the open solution and that `TestResults` is not being written beneath an individual test-project directory instead. |
| Coverage loads but no source file is marked | The paths in the report must resolve to local files. Add a `reportPrefix=>localPrefix` mapping for container, WSL, or remote-agent paths. |
| Failure markers are missing | Emit TRX output and make sure its stack traces include local file paths and line numbers. |
| Results disappear during a test run | Neo-Test retains missing results for 30 seconds by default. Increase **Retain missing results** if your runner replaces reports more slowly. |
| Changed filter is unavailable | Open a solution inside a Git repository, make sure Git is available on `PATH`, and use an existing diff-base reference. |

## Settings

Open **Tools → Options** or **Extensions → Neo-Test → Open Neo-Test Settings**, then search for **Neo-Test** in Visual Studio's Unified Settings. Settings take effect as they change. Visual Studio imports existing Neo-Test preferences from the previous profile settings on upgrade.

| Area | Key settings |
| --- | --- |
| Appearance and badge | Covered, uncovered, and failed-test colors (color names or `#RRGGBB`) and good and warning badge thresholds. |
| Reports | Results directory, parallel-result grouping window, retention interval, path mappings, and Git diff base reference. |
| Test execution | A solution-level command, a current-file command, and timeout. Current-file commands may contain `{file}` (quoted full path) and `{name}` (file name). |
| Coverage | Minimum solution line/branch coverage and project rules such as `Core.*=>80,70`. |
| Filtering | Explicit project include/exclude patterns and generated-file patterns. Generated files are excluded by default. |

Path mappings use semicolon-separated `reportPrefix=>localPrefix` entries, which is useful when reports were generated in a container, WSL, or remote build environment. The longest matching report prefix is applied.

Set **Diff base reference** (default `HEAD`) to identify changed source lines with `git diff`. The **Changed** filter in Coverage Details then shows files containing changed lines. A short tick marks changed lines on the rail and uses the failure color for uncovered changes. If the solution is not in a Git repository or the base reference cannot be found, the tool window reports that diff coverage is unavailable.

Quality gates are informational: their pass/fail status is displayed in Neo-Test; they do not change the test process exit code.

## Current limitations

- Only Cobertura, OpenCover, and TRX inputs are read; report filenames must use the supported suffixes.
- Quality gates are displayed in the extension and do not fail a CI build or alter a test command's exit code.
- Pins are scoped to the current Visual Studio session.
- The visual tour above is illustrative; no captured product screenshots or Marketplace release artifact are included in this repository.

## Implementation notes

- `CodeCoveragePackage` owns package registration, menu commands, settings, and the worker connection for the open solution. The worker sends snapshots over redirected standard input and output and exits when the connection closes.
- `CoverageReportWatcher` recursively observes report files and merges Cobertura, OpenCover, and the newest batch of TRX results.
- `CoverageMargin` and `CoverageSummaryBadgeMargin` render the editor indicators.
- `CoverageDetailsToolWindow` contains the WPF coverage view. `registration.json` declares the Unified Settings categories, and `CoverageSettingsObserver` applies changes.
- `CoberturaReader`, `OpenCoverReader`, and `TrxReader` parse the supported formats; `CoveragePathMapper` reconciles report paths with local files.

## Known follow-up work

See [BACKLOG.md](BACKLOG.md) for planned Solution Explorer indicators and retained coverage-history/delta reporting.

## Project status, contributing, and licensing

This repository currently provides a source build; it does not include a Visual Studio Marketplace link or a packaged release workflow. Build and install the VSIX using the instructions above.

Contributions are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for the local build and validation workflow.

Neo-Test is licensed under the [GNU General Public License v3.0](LICENSE).
