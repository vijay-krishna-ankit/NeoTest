# Contributing to Neo-Test

Thanks for contributing. Before proposing a change, please keep the extension's report formats, Visual Studio compatibility, and README examples in sync.

## Local setup

1. Install Visual Studio 2026 version 18.12 or later with the **Visual Studio extension development** workload and the .NET 11 SDK.
2. Install the .NET Framework 4.8.1 targeting pack if it is not already available. The Visual Studio component runs in-process on .NET Framework 4.8.1; the bundled worker runs on .NET 11.
3. Restore packages and build from the repository root:

```powershell
dotnet restore NeoTest.slnx
dotnet build NeoTest.slnx --no-restore
```

The build produces `src/bin/<Configuration>/net481/Neo-Test.vsix` with the .NET 11 worker in its `Worker` folder. The worker uses the x64 .NET 11 runtime installed at the standard Windows location.

## Automated checks

Run these from the repository root in PowerShell 7, with Git on `PATH`. The bench is a separate solution and needs its own restore. Replace the Visual Studio path with your installation directory (the folder containing `Common7\IDE`).

```powershell
dotnet restore NeoTest.slnx -m:1
dotnet restore test-bench/NeoTest.Bench.slnx -m:1
dotnet build NeoTest.slnx -c Release --no-restore -m:1
pwsh -NoProfile -File ./tests/Test-PackagedWorker.ps1
pwsh -NoProfile -File ./test-bench/Invoke-Bench.ps1 -Scenario Full -NoRestore
pwsh -NoProfile -File ./tests/Test-CoverageDetailsUi.ps1 `
  -VisualStudioDirectory 'C:\Program Files\Microsoft Visual Studio\18\Community'
```

The worker check extracts the built VSIX and exercises its registrations and packaged worker. The Full bench run executes passing tests and creates Cobertura, OpenCover, and TRX reports. The WPF check uses those reports to verify Coverage Details, column layout, filters, keyboard bindings, and coverage-rail hit testing. It loads the production controls in a Windows STA process; it does not install the VSIX or run the full Visual Studio experimental instance. See the [test-bench guide](test-bench/README.md) for additional scenarios, including a deliberate failure.

[Windows CI](.github/workflows/windows-ci.yml) runs these checks on pushes, pull requests, and manual dispatches, and retains the built VSIX as an artifact for seven days. It uses a standard GitHub-hosted Windows runner, so public repositories can run it free; private repositories draw from the account's included Actions allowance. GitHub has announced that the `windows-2025-vs2026` runner label is being deprecated. When it is retired, update the workflow to use a supported runner that has a compatible Visual Studio installation and validate the WPF check there.

## Before submitting a change

- Build the solution successfully.
- For UI or host integration changes, install the VSIX in an experimental Visual Studio instance and manually verify the affected behavior, especially editor markers, menu shortcuts, report discovery, and tool-window changes.
- Update `README.md` when setup, supported formats, commands, settings, or output paths change.
- Keep [BACKLOG.md](BACKLOG.md) for planned work rather than mixing future work into completed behavior.

The main solution does not contain the test-bench projects. Run the separate bench and add focused automated checks when changing parsing or coverage calculations.
