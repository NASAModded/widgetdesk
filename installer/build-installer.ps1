# Publishes WidgetDesk, compiles the Inno Setup installer, and writes SHA256SUMS.txt.
# Usage:  .\installer\build-installer.ps1 [-Version 1.0.0] [-SkipPublish] [-SkipTests]
param(
    [string]$Version = "",
    [string]$Configuration = "Release",
    [switch]$SkipPublish,
    [switch]$SkipTests
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $scriptDir
$csproj = Join-Path $root "WidgetDesk.csproj"

if (-not $Version) {
    $text = Get-Content -Raw -LiteralPath $csproj
    $match = [regex]::Match($text, '<Version>\s*([^<]+?)\s*</Version>')
    if (-not $match.Success) { throw "Could not find <Version> in $csproj" }
    $Version = $match.Groups[1].Value.Trim()
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version must have three numeric parts (for example 1.0.0); got '$Version'."
}

function Find-Executable {
    param([string]$Name, [string[]]$Candidates)

    $command = Get-Command $Name -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($candidate in $Candidates) {
        if ($candidate -and (Test-Path -LiteralPath $candidate)) { return $candidate }
    }
    return $null
}

$dotnet = Find-Executable -Name "dotnet" -Candidates @(
    (Join-Path $env:USERPROFILE ".dotnet\dotnet.exe")
)
if (-not $dotnet) { throw "dotnet SDK not found. Install the .NET 8 SDK." }

$isccCandidates = @()
if ($env:ISCC_PATH) { $isccCandidates += $env:ISCC_PATH }
$isccCandidates += @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 7\ISCC.exe")
)
if (${env:ProgramFiles(x86)}) {
    $isccCandidates += (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe")
    $isccCandidates += (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 7\ISCC.exe")
}
if ($env:ProgramFiles) {
    $isccCandidates += (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    $isccCandidates += (Join-Path $env:ProgramFiles "Inno Setup 7\ISCC.exe")
}
$iscc = Find-Executable -Name "iscc" -Candidates $isccCandidates
if (-not $iscc) { throw "Inno Setup 6 compiler (ISCC.exe) not found. Install Inno Setup 6 or set ISCC_PATH." }

$publishDir = Join-Path $root "dist\publish"
$artifactDir = Join-Path $root "artifacts"
$iss = Join-Path $scriptDir "WidgetDesk.iss"
New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null

if (-not $SkipTests) {
    Write-Host "Running UpdateTests and SnapTests..."
    & $dotnet run --project (Join-Path $root "tests\UpdateTests\UpdateTests.csproj") -c Release -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "UpdateTests failed" }
    & $dotnet run --project (Join-Path $root "tests\SnapTests\SnapTests.csproj") -c Release -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "SnapTests failed" }
}

if (-not $SkipPublish) {
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    Write-Host "Publishing WidgetDesk $Version to $publishDir ..."
    & $dotnet publish $csproj -c $Configuration -p:Platform=x64 `
        -p:Version=$Version -p:AssemblyVersion="$Version.0" -p:FileVersion="$Version.0" `
        -o $publishDir -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
}

foreach ($required in @("WidgetDesk.exe", "WidgetDesk.pri", "Assets\app.ico")) {
    if (-not (Test-Path -LiteralPath (Join-Path $publishDir $required))) {
        throw "Publish output is missing $required. Run without -SkipPublish."
    }
}
if (-not (Get-ChildItem -LiteralPath $publishDir -Filter "*.xbf" -ErrorAction SilentlyContinue)) {
    throw "Publish output contains no compiled XAML (.xbf). Run without -SkipPublish."
}

# Inno Setup preprocessor strings treat backslash as an escape; forward slashes
# work for ISCC paths and keep /D definitions simple.
$isccPublish = ($publishDir -replace '\\', '/')
$isccArtifacts = ($artifactDir -replace '\\', '/')

Write-Host "Compiling installer with Inno Setup..."
& $iscc "/DAppVersion=$Version" "/DPublishDir=$isccPublish" "/DOutputDir=$isccArtifacts" $iss
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed" }

$setupName = "WidgetDesk-Setup-$Version.exe"
$setupPath = Join-Path $artifactDir $setupName
if (-not (Test-Path -LiteralPath $setupPath)) {
    throw "Installer was not produced at $setupPath"
}

$hash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
$sumsPath = Join-Path $artifactDir "SHA256SUMS.txt"
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($sumsPath, "$hash  $setupName`n", $utf8NoBom)

$info = Get-Item -LiteralPath $setupPath
Write-Host ""
Write-Host ("Installer: {0} ({1:N1} MB)" -f $setupPath, ($info.Length / 1MB))
Write-Host ("SHA-256:   {0}" -f $hash)
Write-Host ("Checksums: {0}" -f $sumsPath)
