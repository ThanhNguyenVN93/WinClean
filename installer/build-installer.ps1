<#
.SYNOPSIS
    Publishes WinClean and compiles the Inno Setup installer.
.PARAMETER Arch
    Target architecture: x64 (default) or x86.
.PARAMETER Version
    Override version (e.g. 1.0.13). Defaults to <Version> in frm_cleanup.csproj.
.PARAMETER SkipPublish
    Skip `dotnet publish` and use the existing published binary.
#>
[CmdletBinding()]
param(
    [ValidateSet("x64", "x86")]
    [string]$Arch = "x64",

    [string]$Version = "",

    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$RepoRoot = Split-Path -Parent $PSScriptRoot
$ProjectDir = Join-Path $RepoRoot "src\frm_cleanup"
$CsprojPath = Join-Path $ProjectDir "frm_cleanup.csproj"
$IssPath = Join-Path $PSScriptRoot "WinClean.iss"
$OutputDir = Join-Path $PSScriptRoot "output"

if ([string]::IsNullOrWhiteSpace($Version)) {
    $latestTag = (& git -C $RepoRoot tag --list "v*.0.*" --sort=-v:refname 2>$null | Select-Object -First 1)
    if ($latestTag -match '^v(\d+\.\d+\.\d+)$') {
        $Version = $Matches[1]
    }
    else {
        [xml]$csproj = Get-Content -Path $CsprojPath -Encoding UTF8
        $Version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
        if ([string]::IsNullOrWhiteSpace($Version)) {
            throw "Could not determine version from git tags or $CsprojPath"
        }
    }
}

$Rid = "win-$Arch"
$PublishDir = Join-Path $ProjectDir "publish-$Arch"
$ExePath = Join-Path $PublishDir "WinClean.exe"

if (-not $SkipPublish) {
    Write-Host "Publishing WinClean ($Rid, v$Version)..." -ForegroundColor Cyan
    $verArgs = @(
        "-p:Version=$Version",
        "-p:AssemblyVersion=$Version.0",
        "-p:FileVersion=$Version.0"
    )
    & dotnet publish $CsprojPath -c Release -r $Rid --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        @verArgs `
        -o $PublishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path $ExePath)) {
    throw "Published executable not found: $ExePath"
}

$IsccCandidates = @(
    (Get-Command "iscc.exe" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and (Test-Path $_) }

$IsccPath = $IsccCandidates | Select-Object -First 1
if (-not $IsccPath) {
    throw "Inno Setup 6 (ISCC.exe) was not found. Please install Inno Setup 6."
}

New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

Write-Host "Compiling installer with ISCC: $IsccPath" -ForegroundColor Cyan
& $IsccPath `
    "/DMyAppVersion=$Version" `
    "/DMyArch=$Arch" `
    "/DMySourceExe=$ExePath" `
    "/DMyOutputDir=$OutputDir" `
    $IssPath

if ($LASTEXITCODE -ne 0) {
    throw "ISCC.exe failed with exit code $LASTEXITCODE"
}

$SetupExe = Join-Path $OutputDir "WinClean-Setup-v$Version-win-$Arch.exe"
if (Test-Path $SetupExe) {
    $FileInfo = Get-Item $SetupExe
    $Sha256 = (Get-FileHash $SetupExe -Algorithm SHA256).Hash.ToLowerInvariant()
    $SizeMB = [Math]::Round($FileInfo.Length / 1MB, 2)
    Write-Host ""
    Write-Host "Installer built successfully:" -ForegroundColor Green
    Write-Host "  File   : $SetupExe"
    Write-Host "  Size   : $SizeMB MB"
    Write-Host "  SHA256 : $Sha256"
}
