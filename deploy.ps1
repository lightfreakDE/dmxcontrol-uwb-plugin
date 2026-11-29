<#
.SYNOPSIS
    Builds the UWB plugin against the installed DMXControl and copies it into its Plugins folder.

.DESCRIPTION
    1. Finds the installed DMXControl 3.
    2. Builds the plugin (Release) against the installed assemblies, without touching the Debug build.
    3. Copies UwbPlugin.dll and .pdb to <DMXControl>\GUI\Plugins\uwbplugin.
    The build runs as the current user. Only the copy step asks for administrator rights (UAC),
    because "Program Files" is write protected. The DMXControl GUI must be closed.

.PARAMETER InstallDir
    Folder of the installed DMXControl. Found automatically when omitted.

.PARAMETER PluginDir
    Destination folder. Default: <InstallDir>\GUI\Plugins\uwbplugin

.PARAMETER Configuration
    Build configuration, default Release.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\deploy.ps1
#>
param(
    [string]$InstallDir,
    [string]$PluginDir,
    [string]$Configuration = 'Release',

    # internal: used when the script restarts itself with administrator rights
    [switch]$CopyOnly,
    [string]$SourceDir
)

$ErrorActionPreference = 'Stop'
$files = 'UwbPlugin.dll', 'UwbPlugin.pdb'

function Copy-Plugin([string]$from, [string]$to) {
    New-Item -ItemType Directory -Force -Path $to | Out-Null
    foreach ($f in $files) {
        Copy-Item -LiteralPath (Join-Path $from $f) -Destination (Join-Path $to $f) -Force
    }
}

function Find-DmxControl {
    $keys = 'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\*',
            'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*'
    $candidates = @()
    Get-ItemProperty $keys -ErrorAction SilentlyContinue |
        Where-Object { $_.DisplayName -like 'DMXControl 3*' -and $_.UninstallString } |
        ForEach-Object { $candidates += Split-Path ($_.UninstallString.Trim('"')) -Parent }
    $candidates += Join-Path ${env:ProgramFiles(x86)} 'DMXControl3'

    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c 'GUI\LumosGUI.exe')) { return $c }
    }
    throw 'Keine installierte DMXControl-Version gefunden. Bitte mit -InstallDir "<Ordner>" angeben.'
}

# ---- elevated copy step -------------------------------------------------------------------------
if ($CopyOnly) {
    try {
        Copy-Plugin $SourceDir $PluginDir
        exit 0
    }
    catch {
        Write-Host $_.Exception.Message -ForegroundColor Red
        Read-Host 'Kopieren fehlgeschlagen. Mit Enter beenden'
        exit 1
    }
}

# ---- normal run ---------------------------------------------------------------------------------
if (-not $InstallDir) { $InstallDir = Find-DmxControl }
$guiDir = Join-Path $InstallDir 'GUI'
$guiExe = Join-Path $guiDir 'LumosGUI.exe'
if (-not (Test-Path $guiExe)) { throw "LumosGUI.exe nicht gefunden in $guiDir" }
if (-not $PluginDir) { $PluginDir = Join-Path $guiDir 'Plugins\uwbplugin' }

Write-Host "DMXControl: $InstallDir (Version $((Get-Item $guiExe).VersionInfo.FileVersion))"

# a running GUI from this installation locks the plugin DLL (only relevant when copying into it)
$running = Get-Process -Name LumosGUI -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase) }
if ($running -and $PluginDir.StartsWith($InstallDir, [StringComparison]::OrdinalIgnoreCase)) { throw 'Die installierte DMXControl-GUI laeuft noch. Bitte beenden und das Skript erneut starten.' }

$project = Join-Path $PSScriptRoot 'UwbPlugin\UwbPlugin.csproj'
$output = Join-Path $PSScriptRoot 'UwbPlugin\bin\installed'

Write-Host "Baue das Plugin ($Configuration) gegen die installierte Version ..."
# hand the path over as environment variable: a trailing backslash in a quoted argument breaks in Windows PowerShell 5.1
$previousBin = $env:DMXC_BIN
try {
    $env:DMXC_BIN = "$guiDir\"
    & dotnet build $project -c $Configuration --no-incremental -nologo -v:q -p:DmxcCopy=false -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Der Build ist fehlgeschlagen (passt das Plugin zu dieser DMXControl-Version?).' }
}
finally {
    $env:DMXC_BIN = $previousBin
}

$duplicate = Join-Path $guiDir 'Plugins\UwbPlugin.dll'
if (Test-Path $duplicate) {
    Write-Warning "Es liegt eine weitere Kopie unter $duplicate. Bitte loeschen, sonst wird das Plugin doppelt geladen."
}

try {
    Copy-Plugin $output $PluginDir
}
catch [System.UnauthorizedAccessException] {
    Write-Host 'Fuer das Kopieren sind Administratorrechte noetig (Windows fragt gleich nach) ...'
    $arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -CopyOnly -SourceDir `"$output`" -PluginDir `"$PluginDir`""
    $p = Start-Process -FilePath 'powershell.exe' -ArgumentList $arguments -Verb RunAs -Wait -PassThru
    if ($p.ExitCode -ne 0) { throw 'Kopieren mit Administratorrechten fehlgeschlagen.' }
}

# verify
foreach ($f in $files) {
    $a = (Get-FileHash (Join-Path $output $f)).Hash
    $b = (Get-FileHash (Join-Path $PluginDir $f)).Hash
    if ($a -ne $b) { throw "$f im Zielordner stimmt nicht mit dem Build ueberein." }
}

Write-Host "Fertig: Plugin liegt in $PluginDir" -ForegroundColor Green
Write-Host 'DMXControl starten und das Plugin "UWB Tracking (MaUWB)" im Plugin-Manager aktivieren, falls es nicht aktiv ist.'
