Read AGENT_RULES.md first.

# Progress

## Project summary
**LinkSteer** — Windows 10/11 app that assigns a network adapter to each application (per-app routing, TCP+UDP). A privileged service (`LinkSteer.Service`) does the routing via WinDivert. The WPF UI (`LinkSteer.App`) talks to it over a named pipe.

## Decisions made
- Proxy-based routing rejected (no UDP/game support).
- WFP callout driver rejected: no EV cert / signing budget, no test-signing mode.
- Routing engine: WinDivert 2.2.2 (pre-signed driver, LGPL-3). Approved 2026-12-15.
- License: GPL-3. Approved.
- Rules: per exe + optional "apply to child processes".
- IPv6 of routed apps is blocked (falls back to IPv4).
- DNS: Per-adapter IPv4 DNS steering (port `53` destination+source NAT in WinDivert, `1.1.1.1` fallback, dead-WAN `Dnscache` failover rescue, and instant ICMPv6 Port Unreachable for IPv6 UDP `:53`).
- Distribution: classic installer (Inno Setup) on GitHub Releases, no auto-update in MVP.
- Stack (approved): C#/.NET 10 everywhere. Windows Service (LocalSystem) + WPF UI (WPF-UI, H.NotifyIcon), named-pipe JSON IPC with ACL + validation, JSON storage in `%ProgramData%\LinkSteer\`, adapters matched by interface GUID (MAC/description fallback), ETW for processes/traffic, WinDivert drop for block fallback (no persistent system changes), xUnit + analyzers (warnings as errors), Inno Setup installer.
- Branding: **LinkSteer** (renamed from AppLanes / NetLanes) + kinetic **LinkSteer** vector logo (`assets/branding/linksteer-logo-dark.png`, `linksteer-logo-light.png`, `linksteer.ico`). Verified with **EA FC (`FC27.exe`)**, **Valorant (Practice Range, Riot Vanguard)**, **Brave**, and **Steam**.

## Architecture
Projects: `LinkSteer.Core` (models, rule matching, fallback, no Win32), `LinkSteer.Engine` (WinDivert NAT, Phase 2), `LinkSteer.Service` (Windows Service, IPC server, watchers), `LinkSteer.App` (WPF UI, Phase 3), `LinkSteer.Tests` (xUnit).
See `ARCHITECTURE.md` and `AGENT_RULES.md`.

## Done
- Phase 0: bind premise test, WinDivert PoC (`spike/`), and EA FC (`FC27.exe`) smoke test (no anti-cheat warning, p50 38 µs out / 26 µs in).
- Docs & rules: `README.md`, `ARCHITECTURE.md`, `AGENT_RULES.md`.
- Branding assets: `assets/branding/netlanes-logo-dark.png` and `netlanes-logo-light.png` (1024×1024).
- Phase 1: Adapter detection (`NetLanes.Core` + `NetLanes.Service` + 17 xUnit tests passing, 0 warnings/errors). Live snapshot + `AdapterMonitor` change events verified on multi-adapter hardware.
- Phase 2: Routing engine & service (`NetLanes.Engine` with WinDivert 2.2.2, `RuleEvaluator`, `PipeIpcServer` with ACLs & `IpcValidator`, `NetLanesWorker` Windows Service host + panic reset). 25/25 xUnit tests passing, 0 warnings/errors. Verified live with `FC27.exe` (10,159 out / 17,410 in packets routed cleanly).
- Phase 3: WPF UI & rules management (`NetLanes.App` with WPF-UI 4.0.3, Light/Dark theme, `PipeIpcClient`, running & installed app discovery, live adapters tab, rule management, i18n-ready `Strings.resx`). 0 warnings/errors, 25/25 tests passing.
- Phase 4: Persistence, auto-apply, tray & startup (`ConfigStore` atomic JSON in `%ProgramData%\NetLanes\config.json`, `GetRules` IPC, `H.NotifyIcon.Wpf` system tray with Open/Toggle/Panic Reset/Exit, `--minimized` startup, `StartupService` HKCU Run key). 27/27 xUnit tests passing, 0 warnings/errors.
- Phase 5: Live traffic monitor + installer + polish (`GetTraffic` IPC & `RoutingEngine.SampleTraffic`, **Live Traffic** tab in `NetLanes.App`, `installer/NetLanes.iss` + `installer/publish.ps1` with clean service/driver uninstall, `README.md` updated). 0 warnings/errors, 27/27 tests passing.
- Post-MVP polish: Single-screen dashboard UI (live adapter cards with throughput + latency ms + 1-click Check Public IP + Mobile/Metered Data Cap progress bar & auto-fallback + No-Internet health check, segmented one-click lane pills per app, auto-detected Games preset filter across Steam/EA/Riot/Epic, live "Active now" 1-click app suggestions, rich tray tooltip, settings popover with Theme/EN-FR-AR/Startup/Export-Import), NAT 5-minute TTL cleanup & DHCP port exclusion in `RoutingEngine`, and Inno Setup 6.7.3 installer compiled to `dist\AppLanes-Setup-0.1.0.exe`. 30/30 tests passing.
- GitHub repo, CI/Release & Update Checker: Initialized `welidwg/AppLanes` with branch/PR protection, CI (`ci.yml` with docs-only fast-path), tag-driven release workflow (`release.yml`), and GitHub Releases update checker (`UpdateChecker` + Settings toggle, 37/37 tests passing).
- Full rebrand cleanup (`chore/rename-to-applanes`): Renamed solution (`AppLanes.slnx`), projects, namespaces, service (`AppLanesService`), pipe (`AppLanes.Service.Ipc`), storage paths (`%ProgramData%\AppLanes\`, `%LocalAppData%\AppLanes\`), branding assets, installer (`AppLanes.iss` with legacy `NetLanesService` upgrade cleanup), workflows, and docs. 0 warnings/errors, 37/37 tests passing.
- Full rebrand to **LinkSteer** (`chore/rename-to-linksteer`): Renamed solution (`LinkSteer.slnx`), projects, namespaces, service (`LinkSteerService`), pipe (`LinkSteer.Service.Ipc`), storage paths (`%ProgramData%\LinkSteer\`, `%LocalAppData%\LinkSteer\`), branding assets (`linksteer.ico`, `linksteer-logo-*.png`), installer (`LinkSteer.iss` with legacy `AppLanesService`/`NetLanesService` upgrade cleanup), `UpdateChecker` (`welidwg/LinkSteer`), workflows, and docs.
- New **LinkSteer** vector brand logo (`chore/linksteer-logo`): Replaced legacy Lanes pitchfork icon with supersampled kinetic steering vector artwork (`1024x1024` ARGB PNGs for dark/light themes + 4-size `16/32/48/256` `linksteer.ico`).
- README visuals, `.NET 10` auto-setup & SHA-256 checksums (`feat/readme-installer-polish`): Added Inno Setup `.NET 10 Desktop Runtime` detection + 1-click download/install, `UninstallDisplayIcon` & `RunOnceId` cleanup (0 ISCC warnings), `.exe.sha256` checksum generation in `publish.ps1` and upload in `release.yml`, unit test verifying `UpdateChecker` skips `.sha256` assets, dashboard showcase screenshot (`assets/screenshots/dashboard-dark.png`), and hero logo/badges in `README.md`.
- Dashboard UI restyle (`feat/dashboard-ui-polish`): Restyled `MainWindow.xaml` and `MainWindow.xaml.cs` to match `assets/screenshots/dashboard-dark.png` with custom dark/light slate palettes, `WindowBackdropType="None"` solid surface, theme-synced titlebar logo, pill routing toggle, royal-blue/crimson buttons, full-width equal-height `UniformGrid` adapter cards, rounded cap progress bar, hover-safe segmented lane pills, styled `Child`/`Block`/`✕` controls, and rounded icon/monogram app badges.
- Pre-`v0.4.0` polish (`feat/pre-v0.4-polish`): Defaulted startup to Dark Slate and persisted `Theme`/`Language`/`ShowAllAdapters` in `UserSettings`; added subtle `v0.4.0` version readout in the footer and consistent `<Version>0.4.0</Version>` in `Directory.Build.props`; added automatic legacy migration from `%ProgramData%`/`%LocalAppData%\AppLanes` and `NetLanes` in `ConfigStore` and `ProfileStore` with unit tests; completed EN/FR/AR translations for all dashboard controls, lane defaults, toggles, and tray menu items.
- Per-adapter DNS steering (`feat/per-adapter-dns-steering`): Read per-adapter IPv4 DNS servers (`NetworkAdapterReader`), select usable DNS or `1.1.1.1` fallback (`RuleEvaluator`), perform zero-allocation port-53 source+destination NAT with reverse-NAT (`RoutingEngine`), rescue `Dnscache` queries leaving dead-WAN adapters, send instant ICMPv6 Port Unreachable for IPv6 UDP `:53`, expose `DnsSteeredPackets` in `EngineStatsDto` and UI tooltips, and add unit tests.
- Interactive landing page (`feat/landing-page`): Added Dark/Light Slate static site in `docs/` (`index.html`, `styles.css`, `app.js`, self-contained `docs/assets/`) with live lane-switching & Ethernet-outage DNS rescue demo, live GitHub Releases download + `.sha256` lookup, privacy ledger, FAQ, and GitHub Pages workflow (`.github/workflows/pages.yml`).
- Pages deploy fix (`fix/pages-deploy`): Updated `.github/workflows/pages.yml` to use `actions/upload-pages-artifact@v4` and split `build`/`deploy` (`needs: build`) into separate jobs so the `github-pages` artifact is finalized and indexed before `actions/deploy-pages@v4` runs.
- Modern animated landing page (`feat/modern-landing-page`): Upgraded `docs/index.html`, `docs/styles.css`, and `docs/app.js` with aurora grid backdrop, live SVG packet-steering visualizer synced to demo state, scenario presets (`Gamer + Downloads`, `Streamer Dual-ISP`, `ISP Outage Rescue`), live adapter sparklines, spotlight-hover bento grid with animated micro-widgets, 3-step setup timeline, comparison matrix, scroll reveals, reduced-motion support, and live GitHub Releases/star metadata.
- WinGet manifests & public-launch cleanup (`chore/winget-and-public-launch`): Added validated `welidwg.LinkSteer` `v0.5.0` multi-manifests under `packaging/winget/`, `SECURITY.md`, `CONTRIBUTING.md`, GitHub issue forms (`.github/ISSUE_TEMPLATE/`), aligned base versions to `0.5.0`, removed stale merged branches, removed untracked `spike/`, and deleted obsolete `docs/phase0-feasibility.md`.
- Local Combine Lines (`feat/combine-lines`): Added `RoutingMode.CombineLines` (`RuleModels`), `RuleEvaluator.GetCombinableAdapters` + multi-target evaluation (physical routable Ethernet/Wi-Fi/USB adapters, graceful single-adapter and fallback handling), `IpcValidator` support, per-flow affinity round-robin load balancing + multi-adapter inbound filter & TTL cleanup in `RoutingEngine`, highlighted `Combine` pill + header `Combine lines` toggle + EN/FR/AR strings in `LinkSteer.App`, and xUnit tests covering evaluation, IPC validation, and legacy JSON compatibility.
- Unslopped landing page (`feat/combine-lines`): Rewrote `docs/index.html`, `docs/styles.css`, and `docs/app.js` using `heydamir/unslop` Ink tokens (`IBM Plex Sans` + `IBM Plex Mono`, dark/light ramps, hairline borders, 4px grid, nested radii, zero gradients/blobs/glows/emojis/`transition: all`), added live **Combine lines** simulation + header toggle + presets + FAQ, and verified `node --check docs/app.js` with 0 missing IDs.

## In progress
- None (MVP + installer complete).

## Next
- Submit `packaging/winget/manifests/w/welidwg/LinkSteer/0.5.0` to `microsoft/winget-pkgs` (`wingetcreate submit`).
- Optional Pro roadmap: smart `Auto` (lowest-ping) lane pill, auto-trigger game profiles, foreground hotkey/CLI.

## Known issues
- WinDivert 2.2.2 driver is signed by a third party (Chinese company). Anti-cheat/trust risk; retest EA FC every phase.
- Existing `Netlane` app name conflict (flagged to user).
- `Microsoft IP-HTTPS` and `Teredo` pseudo-interfaces still appear in `--list-adapters` because Windows localizes or varies their interface names/descriptions; can be filtered further if needed in UI.

## Notes for other agents
- `spike/` is throwaway PoC code. Do not reference or ship it.
- Build & test: `dotnet build LinkSteer.slnx -c Release && dotnet test LinkSteer.slnx -c Release --no-build`.
