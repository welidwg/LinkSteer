# WinGet Packaging (`welidwg.LinkSteer`)

Validated multi-manifest package files for [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs).

## Validate Locally
```powershell
winget validate --manifest packaging\winget\manifests\w\welidwg\LinkSteer\0.5.0
```

## Option 1 — Submit with `wingetcreate` (Recommended)
```powershell
winget install Microsoft.WingetCreate
wingetcreate submit packaging\winget\manifests\w\welidwg\LinkSteer\0.5.0
```
Follow the browser/CLI authentication prompt to open the PR on `microsoft/winget-pkgs`.

For future releases (e.g. `0.6.0`), update automatically in one command:
```powershell
wingetcreate update welidwg.LinkSteer --version 0.6.0 --urls https://github.com/welidwg/LinkSteer/releases/download/v0.6.0/LinkSteer-Setup-0.6.0.exe --submit
```

## Option 2 — Manual Fork PR
1. Fork [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs).
2. Copy `packaging\winget\manifests\w\welidwg\LinkSteer\0.5.0\` to `manifests/w/welidwg/LinkSteer/0.5.0/` in your fork.
3. Open a Pull Request titled `New package: welidwg.LinkSteer version 0.5.0`.

Once merged, users can install and upgrade LinkSteer with:
```powershell
winget install welidwg.LinkSteer
```
