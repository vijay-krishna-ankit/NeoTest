# Neo-Test test bench

Open [NeoTest.Bench.slnx](NeoTest.Bench.slnx) in Visual Studio 2026 with Neo-Test installed. This separate .NET 11 solution contains two sample libraries and an MSTest project. Use PowerShell 7 to run the scenarios from the bench directory.

~~~powershell
./Invoke-Bench.ps1 -Scenario Full
~~~

The script publishes local reports under **TestResults/NeoTestBench**. It replaces the selected slot between runs, so the Full and Smoke scenarios can show coverage rising and falling. The default slot is Primary. Regular test runs pass, with the deliberate failure test skipped unless enabled by the Failure scenario.

| Scenario or option | What it exercises |
| --- | --- |
| `-Scenario Full` | Broad production coverage, including the stock validation branches. Open `StockReservation.cs` or `ShippingQuote.cs` to see covered lines and a green badge at the default thresholds. |
| `-Scenario Smoke` | Partial branch coverage, gray rails, and lower badges. Run after Full to see category-drop notifications. |
| `-Scenario Slow` | Runs a quick test and a real test that waits 18 seconds before checking a reservation. Use it to observe counted progress and cancellation. Full and Smoke do not include them. |
| `-Scenario Failure` | One intentional failure and a nonzero exit code. Open `StockReservation.cs` and click the red marker on the oversold-order exception. It should open the corresponding test in `CheckoutTests.cs`. A later passing run in the same slot clears the red markers. |
| `-Format Cobertura` or `-Format OpenCover` | Exercise each parser on its own. The default publishes both formats and a TRX in the same slot. |
| `-Slot Secondary` | Add a second batch for merge testing. For parallel TRX grouping, publish two slots within the configured result window. Set that window to 120 seconds if you want to run them sequentially. |
| `-RemotePaths` | Replace the bench's local source paths with `X:\NeoTestBench`. Set **Report path mappings** to `X:\NeoTestBench=>` followed by your absolute bench path. The script prints the exact mapping. Try this with `-Scenario Failure -Format OpenCover` to test both coverage and failure navigation after mapping. |
| `-ResultsDirectory AlternateResults` | Publish into a second relative directory. Change Neo-Test’s **Results directory** to `AlternateResults` to see the watcher switch. |
| `-Scenario Clear` | Remove this bench's published reports from both slots in the selected directory. Start from a fresh Full run to see retention, then wait for the configured interval to expire. Run Full again to repopulate the view. |

To exercise the editor and Coverage Details:

1. Run **Full**, then **Smoke**. Hover covered and uncovered lines to check hit and branch counts. Use **Next Uncovered Line** (Ctrl+Alt+K, U). Run **Failure** and try **Next Failed-Test Line** (Ctrl+Alt+K, F) and the red rail click.
2. Open **Coverage Details** from **Extensions → Neo-Test** and dock it narrowly. Use the horizontal scrollbar to see all table columns. Press **Ctrl+F**, search for `Stock`, then check that the solution and project totals stay the same while **Visible files** shows the filtered totals. Press **Enter** on a file row, and verify that sorting and refresh preserve the selected row and expanded groups. Pin a file, then try **Pinned**, **Failed** after Failure, and **Below target** after Smoke from the **Filters** menu. **Copy visible summary** copies the filtered totals.
   Expand `Bench.Core` → `StockReservation.cs` to see the `Reserve` method and its line and branch coverage. Search for `Reserve(` to find its containing file. Refresh after switching between Full and Smoke and check that each project and method appears once.
3. Toggle **Exclude test projects** in **Filters**. `Bench.Tests` contributes coverage, so toggling it changes the projects included in the solution totals. Set **Always include projects** to `Bench.Tests` or **Always exclude projects** to `Bench.Shipping` and repeat. Turn **Exclude generated files** off and confirm `ReceiptLabels.g.cs` appears.
4. In **Tools → Options**, search for **Neo-Test**. Change rail colors and badge thresholds. Set **Minimum solution line coverage** to 1 for a passing gate or 100 for a failing gate in Smoke. Set **Project thresholds** to `Bench.Shipping=>90,80` and compare the shipping row after Full and Smoke.
5. Run Full, then save an edit to a covered source file. The old result should fade and appear in the **Stale** filter. Once the bench sources are tracked by Git, change the exception message in `StockReservation.cs` and run Smoke again. The **Changed** filter should show the file and the changed, uncovered throw line should have a short tick next to the rail. Undo your edit afterward.
6. Try **Refresh Neo-Test Coverage**, **Clear Neo-Test Coverage**, and **Export Coverage Report** in CSV, Markdown, and HTML. A report refresh or a new run can repopulate cleared coverage. Close and reopen the solution to exercise watcher restart and session-only pins.

With NeoTest.Bench.slnx open and the command settings blank, **Extensions → Neo-Test → Run Tests with Coverage** runs the Full scenario automatically and **Run Tests for Current File** selects tests for the open bench source file. Both require PowerShell 7 (\`pwsh\`) on PATH. An explicitly configured command takes precedence.

To use a different scenario or run tests for the current file, set these in Neo-Test's Unified Settings. The commands run from the open solution directory.

| Setting | Value |
| --- | --- |
| Test command | `pwsh -NoProfile -File .\Invoke-Bench.ps1 -Scenario Smoke` |
| Current file test command | `pwsh -NoProfile -File .\Invoke-Bench.ps1 -Scenario Full -File {file}` |

With `ShippingQuote.cs` open, **Run Tests for Current File** runs only the two shipping tests. The script also accepts `-File "{name}"` in the configured command.

To try the progress indicator with a real long-running test, set **Test command** to `pwsh -NoProfile -File .\Invoke-Bench.ps1 -Scenario Slow` and select **Run Tests with Coverage**. Coverage Details opens and shows **0 / 2**, **1 / 2 (50%)** while the roughly 18-second test runs, and **2 / 2 (100%)** after it completes. The bench discovers its selected test names and emits the progress records from the test runner's per-test results. Use **Cancel Tests with Coverage** during the wait to test cancellation, or set **Test command timeout** to 10 seconds to test timeout. The Slow run replaces the selected report slot; run Full again to restore its coverage. Clear **Test command** afterward to restore the bench's default Full scenario.

After generating **Full** reports, you can also run a standalone WPF check from the repository root. It uses the real bench snapshot to check totals, a narrow layout, keyboard bindings, refresh state, and pointer hit testing on adjacent rail lines. Pass the path to your Visual Studio installation.

~~~powershell
dotnet build NeoTest.slnx -c Release
./tests/Test-CoverageDetailsUi.ps1 -VisualStudioDirectory 'C:\Program Files\Microsoft Visual Studio\18\Community'
~~~
