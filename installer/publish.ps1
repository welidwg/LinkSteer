# Publishes LinkSteer.Service and LinkSteer.App for Inno Setup packaging.
# Optional: if Inno Setup (ISCC.exe) is installed, builds the installer in dist\.
param([string]$Version = "0.1.0")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnetCmd) { $dotnet = $dotnetCmd.Source } else { $dotnet = "C:\Program Files\dotnet\dotnet.exe" }

Push-Location $root
try {
    & $dotnet test LinkSteer.slnx -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    Remove-Item "publish" -Recurse -Force -ErrorAction SilentlyContinue
    & $dotnet publish src\LinkSteer.Service\LinkSteer.Service.csproj -c Release -r win-x64 --self-contained false -p:Version=$Version -o publish\Service
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnet publish src\LinkSteer.App\LinkSteer.App.csproj -c Release -r win-x64 --self-contained false -p:Version=$Version -o publish\App
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $iscc = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1

    if ($iscc) {
        & $iscc "installer\LinkSteer.iss"
    }
    else {
        Write-Host "Published to publish\Service and publish\App. Install Inno Setup 6 and compile installer\LinkSteer.iss to build the setup exe." -ForegroundColor Yellow
    }
}
finally {
    Pop-Location
}
