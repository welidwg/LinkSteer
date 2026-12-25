<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/branding/linksteer-logo-dark.png">
  <source media="(prefers-color-scheme: light)" srcset="assets/branding/linksteer-logo-light.png">
  <img src="assets/branding/linksteer-logo-dark.png" alt="LinkSteer Logo" width="88" height="88">
</picture>

# LinkSteer

**Choose which network adapter each Windows application uses** — keep your game on USB tethering while your browser and downloads stay on Ethernet or Wi-Fi.

[![Latest Release](https://img.shields.io/github/v/release/welidwg/LinkSteer?label=release&color=0ea5e9)](https://github.com/welidwg/LinkSteer/releases/latest)
[![CI](https://github.com/welidwg/LinkSteer/actions/workflows/ci.yml/badge.svg)](https://github.com/welidwg/LinkSteer/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-2563eb)
[![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-10b981)](LICENSE)

**[Live Website & Interactive Demo](https://welidwg.github.io/LinkSteer/)** · **[Download Latest Release (`LinkSteer-Setup-*.exe`)](https://github.com/welidwg/LinkSteer/releases/latest)**

<br>

<img src="assets/screenshots/dashboard-dark.png" alt="LinkSteer Dashboard" width="900">

</div>

## Features
- **One-click per-app routing (TCP & UDP):** Assign apps to Ethernet, Wi-Fi, USB tethering/RNDIS, or VPN directly from segmented lane pills.
- **Per-adapter DNS steering:** Automatically steers DNS (`:53`) queries of routed apps to their assigned adapter's IPv4 DNS server (with `1.1.1.1` fallback) and rescues system DNS if the default adapter loses internet.
- **Live adapter cards:** Real-time throughput, latency probe, 1-click public IP check, and metered data caps with automatic fallback.
- **Automatic fallback & health checks:** Fall back to the default route or block the app if its adapter disconnects, loses internet, or hits its data cap.
- **App & game discovery:** Searchable app picker, auto-detected Steam/EA/Riot/Epic games, and child-process support for launchers.
- **System tray & Windows Service:** Background service handles routing; tray UI uses `0%` idle CPU when minimized and includes a 1-click **Panic Reset**.
- **Themes & Languages:** Light/Dark Fluent UI in English, French, and Arabic (RTL).

## How It Works
- **Routing:** `LinkSteer.Service` runs with administrator privileges and routes per-process TCP/UDP flows via **WinDivert 2.2.2** without DLL injection or API hooking.
- **UI:** `LinkSteer.exe` runs as a standard user and talks to the service over a permission-locked local named pipe (`LinkSteer.Service.Ipc`).
- **Clean Reset:** All rules live in memory inside the WinDivert session; **Panic Reset**, stopping the service, or uninstalling immediately restores normal OS networking.

## Privacy & Network Transparency
- **Zero telemetry & no traffic relaying:** All routing happens locally on your PC. Traffic content and destination IPs are never logged.
- **External connections LinkSteer makes:**
  - `1.1.1.1:80` — lightweight TCP connect check every 10s per routable adapter to measure latency and detect "Up but No Internet".
  - `api.github.com` — optional startup/manual check for newer releases (can be disabled in **Settings → Check for updates**).
  - `api.ipify.org` — contacted only when you click **Check IP** on an adapter card.

## Requirements & Install
- **Windows 10 or Windows 11 (x64)**
- **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)** — if missing, `LinkSteer-Setup-<version>.exe` detects it automatically and offers a 1-click download and install during setup.
- [.NET 10 SDK](https://dotnet.microsoft.com/) (only needed to build from source)

Every GitHub release includes a `.exe.sha256` checksum file so you can verify your download:
```powershell
Get-FileHash .\LinkSteer-Setup-*.exe -Algorithm SHA256
```

## Build, Test & Package
```powershell
dotnet build LinkSteer.slnx -c Release
dotnet test LinkSteer.slnx -c Release
powershell -ExecutionPolicy Bypass -File installer\publish.ps1
```
If [Inno Setup 6](https://jrsoftware.org/isinfo.php) is installed, `publish.ps1` compiles `installer\LinkSteer.iss` into `dist\LinkSteer-Setup-<version>.exe`.

## Workflow & Releases
- **Branches & PRs:** Work on feature/fix branches (`feat/...`, `fix/...`, `docs/...`) and open a Pull Request to `main`. GitHub Actions (`.github/workflows/ci.yml`) verifies formatting, build, and tests on every PR.
- **Releases:** Tagging `main` (`git tag v0.2.0 && git push origin v0.2.0`) builds `LinkSteer-Setup-<version>.exe` and publishes a GitHub Release automatically.

## Anti-Cheat & Legal Notice
LinkSteer uses **WinDivert 2.2.2** (`WinDivert64.sys`, LGPL-3.0) with no DLL injection or API hooking. Tested with Brave, Steam, EA FC (`FC27.exe`), and Valorant (Practice Range); always test online anti-cheat games at your own risk.

## Contributing & Security
- Contributions are welcome — see [CONTRIBUTING.md](CONTRIBUTING.md) for local setup, formatting, and PR guidelines.
- Found a security issue? Please report it privately per [SECURITY.md](SECURITY.md).

## License
GPL-3.0 (compatible with WinDivert's LGPL-3.0). See [LICENSE](LICENSE).
