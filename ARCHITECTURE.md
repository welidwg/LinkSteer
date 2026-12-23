# LinkSteer Architecture

## Overview
LinkSteer routes individual Windows applications (TCP and UDP) through specific network adapters (Ethernet, Wi-Fi, USB tethering/RNDIS, VPN, virtual) without DLL injection or API hooking.

```mermaid
flowchart LR
  UI["LinkSteer.App (WPF, Standard User)"] -- "Named Pipe (ACL + Validated JSON)" --> SVC["LinkSteer.Service (LocalSystem)"]
  SVC --> CORE["LinkSteer.Core (Rules, Matching, Fallback)"]
  SVC --> MON["Adapter & Process Watchers"]
  SVC --> ENG["LinkSteer.Engine (WinDivert 2.2.2)"]
  ENG --> DRV["WinDivert64.sys (Kernel)"]
```

## Projects (`src/`)
1. **`LinkSteer.Core`** (`net10.0`)
   - Domain models: `NetworkAdapterInfo`, `AdapterKind`, `AppRule`, `FallbackBehavior`, `TrafficStats`.
   - Matching logic: stable adapter matching (`InterfaceGuid` primary, `MacAddress` and `Description` fallbacks) and rule resolution.
   - IPC contracts and strict message validation.
   - Zero Win32 dependencies for full unit testability.

2. **`LinkSteer.Engine`** (`net10.0-windows`)
   - WinDivert 2.2.2 integration (`Layer.Socket` for PID-to-port attribution, `Layer.Network` for outbound source-NAT and inbound reverse-NAT).
   - Per-adapter DNS steering (port `53` destination + source NAT with reverse-NAT, dead-WAN `Dnscache` failover rescue, and instant ICMPv6 Port Unreachable fast-failover for IPv6 UDP DNS).
   - IPv6 drop/leak prevention for routed IPv4 apps.
   - Block fallback (packet drop without persistent OS changes).
   - Per-app byte counters.

3. **`LinkSteer.Service`** (`net10.0-windows`)
   - Windows Service running as `LocalSystem`.
   - Live adapter detection (`NetworkChange` + IP Helper API) and process monitoring (ETW).
   - Persistent rules/settings stored as JSON in `%ProgramData%\LinkSteer\`.
   - Named-pipe IPC server with strict ACLs (authenticated interactive user / UI executable).

4. **`LinkSteer.App`** (`net10.0-windows`)
   - WPF desktop application using **WPF-UI** (Fluent Design, Light/Dark theme) and **H.NotifyIcon** (system tray).
   - Communicates with `LinkSteer.Service` over the named pipe.
   - Localization-ready (English first; French and Arabic with RTL planned).

5. **`LinkSteer.Tests`** (`net10.0`)
   - xUnit test suite covering `LinkSteer.Core` and service/adapter logic.

## Key Design Decisions
- **Routing Engine:** WinDivert 2.2.2 (LGPL-3, pre-signed driver). Chosen over WFP callout driver (no EV cert budget / no test-signing mode) and proxy (no UDP/game support).
- **Adapter Identity:** Primary key is Windows `InterfaceGuid` (survives reboots and USB tethering MAC randomization); secondary keys are `MacAddress` and `Description`.
- **Clean Reset / Uninstall:** All routing and blocking rules live in memory inside the WinDivert session. Closing handles / stopping the service immediately restores normal OS routing.
