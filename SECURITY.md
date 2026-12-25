# Security Policy

## Supported Versions

| Version | Supported |
| ------- | --------- |
| `0.5.x` | Yes       |
| `< 0.5` | No        |

Please update to the latest release on [GitHub Releases](https://github.com/welidwg/LinkSteer/releases/latest) before reporting an issue.

## Reporting a Vulnerability

Do **not** open a public issue for security vulnerabilities.

Instead, report privately via [GitHub Security Advisories](https://github.com/welidwg/LinkSteer/security/advisories/new) with:
- A concise description of the vulnerability and potential impact.
- Steps to reproduce (Windows version, LinkSteer version, and minimal reproduction steps).
- Any suggested fix or mitigation, if you have one.

We aim to acknowledge reports within 48 hours and coordinate a fix before public disclosure.

## Security Architecture Summary
- **Least privilege:** Only `LinkSteer.Service` runs elevated (`LocalSystem`). The desktop UI (`LinkSteer.exe`) runs as a standard user.
- **Hardened local IPC:** The named pipe (`LinkSteer.Service.Ipc`) enforces strict ACLs, bounded message sizes, and schema validation on every command.
- **No DLL injection or API hooking:** Routing operates purely via in-memory packet NAT inside WinDivert 2.2.2 (`WinDivert64.sys`, LGPL-3.0).
- **Clean state:** Rules are never persisted into the Windows firewall or routing table; **Panic Reset**, stopping the service, or uninstalling immediately restores stock networking.
- **Zero telemetry:** No traffic payloads, queried domains, or destination IPs are ever logged or transmitted.
