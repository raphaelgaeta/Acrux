#Requires -Version 5.1
# Removes the menu item and the external location. The dev certificate stays;
# -RemoveCertificate also takes it out of the user's stores (the copy in
# LocalMachine\TrustedPeople needs an admin PowerShell, so it is printed).
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Acrux.COM'),
    [switch]$RemoveCertificate
)

$ErrorActionPreference = 'Stop'
$publisher = 'CN=AcruxDev'

Get-AppxPackage -Name 'Acrux.ContextMenu' | Remove-AppxPackage

if (Test-Path $InstallDir) {
    Remove-Item -LiteralPath $InstallDir -Recurse -Force
}

if ($RemoveCertificate) {
    foreach ($store in 'Cert:\CurrentUser\My', 'Cert:\CurrentUser\TrustedPeople') {
        Get-ChildItem $store | Where-Object Subject -eq $publisher | Remove-Item
    }
    if (Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -eq $publisher) {
        Write-Host 'In an ADMIN PowerShell, to stop the machine trusting it:'
        Write-Host "  Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Subject -eq '$publisher' | Remove-Item"
    }
}

exit 0
