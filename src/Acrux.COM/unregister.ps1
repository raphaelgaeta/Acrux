#Requires -Version 5.1
# Removes the menu item that build-and-register.ps1 registered, and its
# external location. The package has the setup's name: this also removes the
# setup's menu, which the setup, run again, adds back.
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Acrux.COM')
)

$ErrorActionPreference = 'Stop'

Get-AppxPackage -Name 'Acrux.ContextMenu' | Remove-AppxPackage

# The dllhost.exe that ran the DLL outlives the menu and holds the file
$clsid = ([regex]'com:Class Id="([^"]+)"').Match((Get-Content (Join-Path $PSScriptRoot 'AppxManifest.xml') -Raw)).Groups[1].Value
if (-not $clsid) { throw 'No com:Class Id in AppxManifest.xml.' }   # an empty one would match every dllhost
Get-CimInstance Win32_Process -Filter "Name='dllhost.exe'" |
    Where-Object CommandLine -like "*$clsid*" |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

if (Test-Path $InstallDir) {
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
}

exit 0
