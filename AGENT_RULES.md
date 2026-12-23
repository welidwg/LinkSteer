# Agent Rules

Read this file and `progress.md` before making any changes.

## Build & Quality Gates
- **Target:** `.NET 10` (`net10.0` / `net10.0-windows`), `x64`, C# latest.
- **Zero-warning policy:** `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>` and `<AnalysisLevel>latest-recommended</AnalysisLevel>` on all production and test projects.
- **Formatting:** Run `dotnet format` before completing a phase.
- **Tests:** Critical logic in `LinkSteer.Core` (rule matching, adapter matching/change handling, fallback behavior, IPC validation) must have xUnit tests in `LinkSteer.Tests`. Run `dotnet test` after every change.
- **`spike/` directory:** Throwaway Phase 0 code. Do not reference it from `src/` or ship it.

## Architecture & Security Boundaries
- **Least privilege:** Only `LinkSteer.Service` runs elevated (`LocalSystem`). `LinkSteer.App` (UI) runs as the standard user.
- **IPC validation:** Every message over the named pipe must be bounded in size, schema-validated, and sanitized. Never trust client-supplied paths or adapter IDs without validation.
- **No DLL injection / API hooking:** Never inject DLLs or hook APIs in target processes (anti-cheat risk).
- **Privacy:** Never log personal data, user traffic payloads, or destination IPs/domains. Log only operational events, counters, and timings.
- **No secrets in code:** Configuration and any future credentials belong in config/environment files only.
- **Clean state:** Routing/blocking must not leave persistent OS firewall or routing-table mutations behind. Stopping the service or running panic reset must immediately restore normal networking.

## Code Structure
- `LinkSteer.Core`: Pure domain models, adapter/app/rule matching, fallback state machine, IPC DTOs & validators. **No Win32 P/Invoke or UI dependencies.**
- `LinkSteer.Engine`: WinDivert 2.2.2 wrapper and packet/socket routing engine.
- `LinkSteer.Service`: Privileged Windows Service hosting the engine, adapter/process watchers, persistence (`%ProgramData%\LinkSteer\`), and named-pipe IPC server.
- `LinkSteer.App`: WPF UI (WPF-UI, H.NotifyIcon), named-pipe client, i18n-ready (`Resources.resx`, English first, FR/AR later with RTL support).
- `LinkSteer.Tests`: xUnit tests.

## Git Workflow
- Never commit directly to `main`; create a feature/fix branch (`feat/...`, `fix/...`, `chore/...`) and open a Pull Request.
- Releases are tag-driven (`v*` tags trigger `.github/workflows/release.yml`).

## Documentation
- Update `progress.md` after every task/phase.
- Preserve existing comments and docstrings unrelated to your changes.
