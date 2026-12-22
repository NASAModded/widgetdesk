# Builds WidgetDesk, publishes a self-contained build, and installs it per-user.
param(
    [switch]$NoInstall,
    [string]$OutDir,
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

$dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
$dotnet = if ($dotnetCmd) { $dotnetCmd.Source } else { $null }
if (-not $dotnet) {
    $local = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
    if (Test-Path $local) { $dotnet = $local }
}
if (-not $dotnet) { throw "dotnet SDK not found. Install the .NET 8 SDK." }

# The exe is locked while running; stop it before publishing.
Get-Process WidgetDesk -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 700

$target = if ($OutDir) { $OutDir }
          elseif ($NoInstall) { Join-Path $root "dist" }
          else { Join-Path $env:LOCALAPPDATA "Programs\WidgetDesk" }

if (Test-Path $target) { Remove-Item $target -Recurse -Force }

$versionArgs = @()
if ($Version) {
    $versionArgs = @("-p:Version=$Version", "-p:AssemblyVersion=$Version.0", "-p:FileVersion=$Version.0")
}

& $dotnet publish (Join-Path $root "WidgetDesk.csproj") `
    -c Release -p:Platform=x64 -o $target -v q -nologo @versionArgs
if ($LASTEXITCODE -ne 0) { throw "publish failed" }

if (-not $NoInstall -and -not $OutDir) {
    $ws = New-Object -ComObject WScript.Shell
    $lnk = $ws.CreateShortcut(
        (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\WidgetDesk.lnk"))
    $lnk.TargetPath = Join-Path $target "WidgetDesk.exe"
    $lnk.WorkingDirectory = $target
    $lnk.IconLocation = Join-Path $target "Assets\app.ico"
    $lnk.Description = "Desktop widgets: clock, weather, music"
    $lnk.Save()
}

$size = (Get-ChildItem $target -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Published to {0} ({1:N0} MB)" -f $target, $size)
