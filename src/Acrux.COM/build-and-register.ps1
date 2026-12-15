#Requires -Version 5.1
<#
.SYNOPSIS
  Publishes the DLL, with the window app and the CLI its submenu starts, in a
  folder laid out like the setup's (~0.5 GB); builds and signs the identity
  package, and registers it for the current user. Runs on Windows (Native
  AOT doesn't compile across systems), from this folder, in the user's own
  session: over WinRM, Add-AppxPackage fails ("Failed to initialize PLM").
  For trying a change to the DLL without a CI run: the setup registers the
  same package, with its own folder, and the last one registered wins (the
  setup, run again, takes the menu back).

  Needs:
    - the .NET 10 SDK;
    - Visual Studio Build Tools with "Desktop development with C++": Native
      AOT links with MSVC, and the same workload brings the Windows SDK, with
      makeappx.exe and signtool.exe;
    - SimplySign Desktop, logged in: the package is signed with the release
      certificate, whose Subject is the manifest's Publisher. Windows trusts
      it as is; a self-signed one had to be imported into the MACHINE's
      TrustedPeople, as admin (0x800B0109 otherwise, 2026-12-06).
#>
param(
    # The external location: where the DLL really is. The package points at it.
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Acrux.COM')
)

$ErrorActionPreference = 'Stop'
$root        = $PSScriptRoot
$out         = Join-Path $root 'bin\package'        # bin\ is out of git
# the release workflow's SIGNING_CERT: Certum's, valid until 2027-12-15
$thumbprint  = '8BF5CEDBE4D89FFC1FABA345BCB807D3F60A866A'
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

# --- 2. Publish the native DLL, and the programs the submenu starts ---------
dotnet publish (Join-Path $root 'Acrux.COM.csproj') -c Release -o (Join-Path $out 'publish')
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# The window app and the CLI as CI publishes them for the setup: self-contained
# folders, each into an empty one, so no file of an older build stays
$appOut = Join-Path $out 'app'
$cliOut = Join-Path $out 'cli'
foreach ($folder in $appOut, $cliOut) { if (Test-Path $folder) { Remove-Item $folder -Recurse -Force } }
dotnet publish (Join-Path $root '..\Acrux.Avalonia\Acrux.Avalonia.csproj') -c Release -r win-x64 --self-contained true -o $appOut
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of the window app failed.' }
dotnet publish (Join-Path $root '..\Acrux.Cli\Acrux.Cli.csproj') -c Release -r win-x64 --self-contained true -o $cliOut
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of the CLI failed.' }

# --- 3. Fill the external location -----------------------------------------
# Laid out like the setup's folder: the app, the menu's DLL next to it, the
# CLI in cli\. Emptied first: everything in it comes from this run.
if (Test-Path $InstallDir) {
    try { Remove-Item $InstallDir -Recurse -Force }
    catch { throw "Can't empty $InstallDir; is Acrux, or a conversion, open from it? $_" }
}
New-Item -ItemType Directory -Force (Join-Path $InstallDir 'Assets') | Out-Null
Copy-Item (Join-Path $appOut '*') $InstallDir -Recurse
Copy-Item (Join-Path $out 'publish\Acrux.COM.dll') $InstallDir

# The CLI renamed as in the setup (the apphost finds its DLL by the name
# inside it, not its own)
$cliDir = Join-Path $InstallDir 'cli'
Copy-Item $cliOut $cliDir -Recurse
Rename-Item (Join-Path $cliDir 'Acrux.Cli.exe') 'acrux.exe'

# No symbols, as in the setup (Skia's alone are ~105 MB)
Get-ChildItem $InstallDir -Recurse -Filter *.pdb | Remove-Item

# The menu item's icon (GetIcon): the app's own, so this needs the whole
# repository, not just this folder
Copy-Item (Join-Path $root '..\Acrux.Avalonia\Assets\acrux.ico') $InstallDir

# The manifest's logo: the 256 px frame of acrux.ico, as the setup installs it
Copy-Item (Join-Path $root 'Assets\logo.png') (Join-Path $InstallDir 'Assets')

# --- 4. Build and sign the identity package (an .msix with the manifest only)
# SimplySign Desktop puts the certificate in CurrentUser\My while logged in
if (-not (Get-ChildItem Cert:\CurrentUser\My | Where-Object Thumbprint -eq $thumbprint)) {
    throw "The signing certificate ($thumbprint) isn't in CurrentUser\My: log in to SimplySign Desktop."
}
$pkgDir = Join-Path $out 'layout'
New-Item -ItemType Directory -Force $out, $pkgDir | Out-Null
Copy-Item (Join-Path $root 'AppxManifest.xml') $pkgDir -Force

# /nv: no check of the paths the manifest names (the DLL, the logo and the
# .exe are in the external location, not in the package)
& $makeappx pack /o /d $pkgDir /nv /p $msix
if ($LASTEXITCODE -ne 0) { throw 'makeappx failed.' }

# /sha1: the certificate straight from the store, by thumbprint (no .pfx, no
# password); Certum's timestamp, as on a release
& $signtool sign /fd SHA256 /sha1 $thumbprint /tr http://time.certum.pl /td SHA256 $msix
if ($LASTEXITCODE -ne 0) { throw 'signtool failed.' }

# --- 5. Register, tying the package to the external location ---------------
Add-AppxPackage -Path $msix -ExternalLocation $InstallDir

Write-Host 'Registered. Right-click a file or folder to try it.' -ForegroundColor Green
Write-Host 'On an error, see Event Viewer: Microsoft > Windows > AppxDeployment-Server.'
