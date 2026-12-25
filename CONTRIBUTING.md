# Contributing to LinkSteer

Thanks for your interest in improving LinkSteer!

## Prerequisites
- Windows 10 or Windows 11 (`x64`)
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- Optional: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (to build the Windows setup `.exe`)

## Local Workflow
```powershell
# Restore & format check
dotnet restore LinkSteer.slnx
dotnet format LinkSteer.slnx --verify-no-changes

# Build (Release — warnings are treated as errors)
dotnet build LinkSteer.slnx -c Release --no-restore

# Run unit tests
dotnet test LinkSteer.slnx -c Release --no-build

# Optional: publish & compile installer + SHA-256 checksum
powershell -ExecutionPolicy Bypass -File installer\publish.ps1
```

## Branching & Pull Requests
1. Never commit directly to `main`. Create a focused branch (`feat/...`, `fix/...`, `chore/...`, or `docs/...`).
2. Keep changes scoped to one logical task.
3. Follow the project architecture and quality rules in [AGENT_RULES.md](AGENT_RULES.md):
   - Zero compiler/analyzer warnings (`TreatWarningsAsErrors=true`, `AnalysisLevel=latest-recommended`).
   - Add xUnit tests in `tests/LinkSteer.Tests/` for new logic in `src/LinkSteer.Core/`.
   - Never add Win32 P/Invoke or UI dependencies to `LinkSteer.Core`.
   - Never log user traffic payloads, queried domains, or destination IPs.
   - Do not inject DLLs or hook APIs in target processes.
4. Open a Pull Request and ensure GitHub Actions CI passes.

## Reporting Bugs & Requesting Features
Use the [Issue Templates](https://github.com/welidwg/LinkSteer/issues/new/choose) so we have the adapter, Windows, and version details needed to reproduce issues quickly.
