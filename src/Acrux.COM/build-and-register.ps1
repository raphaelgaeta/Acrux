#Requires -Version 5.1
<#
.SYNOPSIS
  Publishes the DLL, builds and signs the identity package, and registers it
  for the current user. Runs on Windows (Native AOT doesn't compile across
  systems), from this folder.

  Needs:
    - the .NET 10 SDK;
    - Visual Studio Build Tools with "Desktop development with C++": Native
      AOT links with MSVC, and the same workload brings the Windows SDK, with
      makeappx.exe and signtool.exe;
    - on the first run, the dev certificate trusted by the MACHINE (admin):
      in CurrentUser\TrustedPeople alone, Add-AppxPackage fails with
      0x800B0109 (measured on the Windows 11 VM, 2026-12-06). The script
      prints the command.
#>
param(
    # The external location: where the DLL really is. The package points at it.
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Acrux.COM')
)

$ErrorActionPreference = 'Stop'
$root        = $PSScriptRoot
$out         = Join-Path $root 'bin\package'        # bin\ is out of git
$publisher   = 'CN=AcruxDev'                        # the manifest's Publisher
$packageName = 'Acrux.ContextMenu'                  # the manifest's Identity Name
$msix        = Join-Path $out 'Acrux.ContextMenu.msix'

# --- Windows SDK tools, the newest installed -------------------------------
$sdkBin = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64" -Directory |
    Sort-Object { [version]$_.Parent.Name } -Descending |
    Select-Object -First 1
if (-not $sdkBin) { throw 'Windows SDK not found.' }
$makeappx = Join-Path $sdkBin.FullName 'makeappx.exe'
$signtool = Join-Path $sdkBin.FullName 'signtool.exe'

# --- 1. Unregister the previous build and let go of its DLL ----------------
# The same version can't be registered twice. And the DLL runs in a
# dllhost.exe of its own (/Processid:{CLSID}), which outlives the menu and
# holds the file (over an hour, for the base example's package on the VM,
# 2026-12-06): it is ended here; the Explorer starts another when needed.
Get-AppxPackage -Name $packageName | Remove-AppxPackage
$clsid = ([regex]'com:Class Id="([^"]+)"').Match((Get-Content (Join-Path $root 'AppxManifest.xml') -Raw)).Groups[1].Value
if (-not $clsid) { throw 'No com:Class Id in AppxManifest.xml.' }   # an empty one would match every dllhost
Get-CimInstance Win32_Process -Filter "Name='dllhost.exe'" |
    Where-Object CommandLine -like "*$clsid*" |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

# --- 2. Publish the native DLL, and the CLI the submenu calls --------------
dotnet publish (Join-Path $root 'Acrux.COM.csproj') -c Release -o (Join-Path $out 'publish')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# A self-contained folder, as CI publishes it for the setup
$cliOut = Join-Path $out 'cli'
dotnet publish (Join-Path $root '..\Acrux.Cli\Acrux.Cli.csproj') -c Release -r win-x64 --self-contained true -o $cliOut
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of the CLI failed.' }

# --- 3. Fill the external location -----------------------------------------
New-Item -ItemType Directory -Force (Join-Path $InstallDir 'Assets') | Out-Null
Copy-Item (Join-Path $out 'publish\Acrux.COM.dll') $InstallDir -Force

# The CLI where the setup puts it, cli\acrux.exe next to the DLL: renamed
# like there (the apphost finds its DLL by the name inside it, not its own),
# and the old folder removed first, so no stale file stays
$cliDir = Join-Path $InstallDir 'cli'
if (Test-Path $cliDir) { Remove-Item $cliDir -Recurse -Force }
Copy-Item $cliOut $cliDir -Recurse
Get-ChildItem $cliDir -Filter *.pdb | Remove-Item
Rename-Item (Join-Path $cliDir 'Acrux.Cli.exe') 'acrux.exe'

# The menu item's icon (GetIcon): the app's own, so this needs the whole
# repository, not just this folder
Copy-Item (Join-Path $root '..\Acrux.Avalonia\Assets\acrux.ico') $InstallDir -Force

# A blank logo: the manifest's Logo must point at a real image
$logo = Join-Path $InstallDir 'Assets\logo.png'
if (-not (Test-Path $logo)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = [System.Drawing.Bitmap]::new(44, 44)
    $bmp.Save($logo, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# --- 4. Self-signed certificate (first run only) ---------------------------
# The private key in CurrentUser\My, to sign; the public part exported to a
# .cer, for the machine to trust.
$cer  = Join-Path $out 'AcruxDev.cer'
$cert = Get-ChildItem Cert:\CurrentUser\My | Where-Object Subject -eq $publisher | Select-Object -First 1
if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type Custom -Subject $publisher `
        -KeyUsage DigitalSignature -FriendlyName 'Acrux dev' `
        -CertStoreLocation Cert:\CurrentUser\My `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
}
New-Item -ItemType Directory -Force $out | Out-Null
Export-Certificate -Cert $cert -FilePath $cer | Out-Null

$trusted = Get-ChildItem Cert:\LocalMachine\TrustedPeople | Where-Object Thumbprint -eq $cert.Thumbprint
if (-not $trusted) {
    Write-Host 'The dev certificate is not trusted by this machine yet. In an ADMIN PowerShell, run:' -ForegroundColor Yellow
    Write-Host "  Import-Certificate -FilePath '$cer' -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
    Write-Host 'then run this script again.'
    exit 1
}

# --- 5. Build and sign the identity package (an .msix with the manifest only)
$pkgDir = Join-Path $out 'layout'
New-Item -ItemType Directory -Force $pkgDir | Out-Null
Copy-Item (Join-Path $root 'AppxManifest.xml') $pkgDir -Force

# /nv: no check of the paths the manifest names (the DLL, the logo and the
# .exe are in the external location, not in the package)
& $makeappx pack /o /d $pkgDir /nv /p $msix
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed.' }

# /sha1: the certificate straight from the store, by thumbprint (no .pfx, no password)
& $signtool sign /fd SHA256 /sha1 $cert.Thumbprint $msix
if ($LASTEXITCODE -ne 0) { throw 'signtool failed.' }

# --- 6. Register, tying the package to the external location ---------------
Add-AppxPackage -Path $msix -ExternalLocation $InstallDir

Write-Host 'Registered. Right-click a file or folder to try it.' -ForegroundColor Green
Write-Host 'On an error, see Event Viewer: Microsoft > Windows > AppxDeployment-Server.'
