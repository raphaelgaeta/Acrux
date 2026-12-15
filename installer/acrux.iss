; Windows installer for the desktop app (Inno Setup 6.7). Built by the release
; workflow (.github/workflows/release.yml), which passes:
;   /DAppVersion=0.1.0  /DNumericVersion=0.1.0  /DLabel=v0.1.0
;   /DPublishDir=<a self-contained, NOT single-file, publish of src/Acrux.Avalonia>
;   /DCliDir=<the same for src/Acrux.Cli, with Acrux.Cli.exe renamed acrux.exe>
;   /DCliFiles=<the [Files] entries installer/cli_files.py writes from the two>
;   /DComDir=<the context menu's Acrux.COM.dll and Acrux.ContextMenu.msix>
; and, on a release, /DSign with the sign tool (see SignTool below).
; A folder install starts faster than the single-file exe and leaves nothing
; extracted under %TEMP%\.net.
;
; Polars' native library imports VCRUNTIME140.dll, part of the Microsoft Visual
; C++ Redistributable and missing from a clean Windows (the app then fails with
; "Dll was not found."). When it's missing, setup downloads the redistributable
; from Microsoft and runs it, which asks for admin rights; everything else
; installs per user, without admin.

#ifndef AppVersion
  #error Pass /DAppVersion=..., /DNumericVersion=..., /DLabel=... and /DPublishDir=...
#endif
#ifndef CliFiles
  #error Pass /DCliDir=... and /DCliFiles=... (installer/cli_files.py)
#endif
#ifndef ComDir
  #error Pass /DComDir=... (the context menu's DLL and package)
#endif

#define VCRedistUrl "https://aka.ms/vs/17/release/vc_redist.x64.exe"

[Setup]
; never change: Windows knows the installed app by it
AppId={{52898CEE-7068-4C81-9DE4-5CA4BAF9DD0B}
AppName=Acrux
AppVersion={#AppVersion}
AppVerName=Acrux {#AppVersion}
VersionInfoVersion={#NumericVersion}
AppPublisher=Raphael Henrique
AppPublisherURL=https://github.com/raphaelgaeta/Acrux
AppSupportURL=https://github.com/raphaelgaeta/Acrux/issues
AppUpdatesURL=https://github.com/raphaelgaeta/Acrux/releases
PrivilegesRequired=lowest
DefaultDirName={autopf}\Acrux
DisableDirPage=yes
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 and later carry the Universal C runtime (api-ms-win-crt-*)
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\src\Acrux.Avalonia\Assets\acrux.ico
UninstallDisplayIcon={app}\Acrux.exe
Compression=lzma2
SolidCompression=yes
OutputBaseFilename=Acrux-{#Label}-setup
; Explorer rereads file associations at the end of install and uninstall
ChangesAssociations=yes
; and new terminals see the PATH the command line option changes
ChangesEnvironment=yes
#ifdef Sign
; a release (/DSign, with /Sssign=<command> from installer/windows-signing.ps1)
; signs setup, the uninstaller and setup's temporary self-copies as it compiles:
; signing setup.exe afterwards would leave those copies unsigned
SignTool=ssign
#endif

[Tasks]
Name: desktopicon; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
; unchecked: most people open files in the window; the command line takes
; 267 MB on disk (the download barely grows, see installer/cli_files.py)
Name: cli; Description: "Install the acrux command and add it to PATH"; GroupDescription: "Command line:"; Flags: unchecked
; checked (owner, 2026-12-15). Windows 11 only: its menu is the one that takes
; a package's commands, and the package declares Windows 11 (MinVersion
; 10.0.22000 in src/Acrux.COM/AppxManifest.xml)
Name: contextmenu; Description: "Add Acrux to the right-click menu (Open, Filter, Convert)"; GroupDescription: "File Explorer:"; MinVersion: 10.0.22000

[Files]
; the publish brings SkiaSharp's native debug symbols (~105 MB of .pdb): users don't need them
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"
Source: "..\assets\brand\NOTICE.md"; DestDir: "{app}"; DestName: "NOTICE-logo.md"
; the command line in {app}\cli, its own folder: there acrux.exe can't
; collide with Acrux.exe (Windows ignores case)
#include CliFiles
; The context menu: its DLL, the package that registers it (a sparse package,
; the manifest alone) and what the package names in this folder, its external
; location: the logo, and the icon of the menu item (AcruxCommand.GetIcon).
; Registered in [Code], once the files are here.
Source: "{#ComDir}\Acrux.COM.dll"; DestDir: "{app}"; Tasks: contextmenu; Flags: ignoreversion
Source: "{#ComDir}\Acrux.ContextMenu.msix"; DestDir: "{app}"; Tasks: contextmenu; Flags: ignoreversion
Source: "..\src\Acrux.COM\Assets\logo.png"; DestDir: "{app}\Assets"; Tasks: contextmenu; Flags: ignoreversion
Source: "..\src\Acrux.Avalonia\Assets\acrux.ico"; DestDir: "{app}"; Tasks: contextmenu; Flags: ignoreversion

[InstallDelete]
; Setup only overwrites, so a DLL the new version no longer ships would stay in
; {app} (0.3.0 over 0.2.1 would leave 85 DLLs of the WinForms app, 42 MB).
; Clear what the previous publish put there first: its DLLs and the .NET
; resource folders. The two .exe and the .json files have the same names in
; every version, and unins000.* is the uninstaller.
Type: files; Name: "{app}\*.dll"
Type: filesandordirs; Name: "{app}\cs"
Type: filesandordirs; Name: "{app}\de"
Type: filesandordirs; Name: "{app}\es"
Type: filesandordirs; Name: "{app}\fr"
Type: filesandordirs; Name: "{app}\it"
Type: filesandordirs; Name: "{app}\ja"
Type: filesandordirs; Name: "{app}\ko"
Type: filesandordirs; Name: "{app}\pl"
Type: filesandordirs; Name: "{app}\pt-BR"
Type: filesandordirs; Name: "{app}\ru"
Type: filesandordirs; Name: "{app}\tr"
Type: filesandordirs; Name: "{app}\zh-Hans"
Type: filesandordirs; Name: "{app}\zh-Hant"
; the command line comes back only if its option is checked again
Type: filesandordirs; Name: "{app}\cli"
; and the context menu's files, likewise
Type: files; Name: "{app}\Acrux.ContextMenu.msix"
Type: files; Name: "{app}\acrux.ico"
Type: filesandordirs; Name: "{app}\Assets"

[Icons]
Name: "{autoprograms}\Acrux"; Filename: "{app}\Acrux.exe"
Name: "{autodesktop}\Acrux"; Filename: "{app}\Acrux.exe"; Tasks: desktopicon

[Registry]
; "Open with Acrux" for the formats the app reads (keep in step with
; DataFrameProvider.OpenDialogFilter). Per user, like the install: HKA is
; HKCU here. Windows lets no app make itself the default (only the user, in
; its own UI), so this only puts Acrux on the list. Parquet is the exception:
; nothing else usually claims it, so Acrux becomes its handler and a double
; click opens it. That default value stays on uninstall, as Microsoft advises:
; Windows ignores it once the ProgID below is gone.
Root: HKA; Subkey: "Software\Classes\Acrux.DataFile"; ValueType: string; ValueData: "Acrux data file"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Acrux.DataFile\DefaultIcon"; ValueType: string; ValueData: """{app}\Acrux.exe"",0"
Root: HKA; Subkey: "Software\Classes\Acrux.DataFile\shell\open\command"; ValueType: string; ValueData: """{app}\Acrux.exe"" ""%1"""
Root: HKA; Subkey: "Software\Classes\.parquet"; ValueType: string; ValueData: "Acrux.DataFile"
Root: HKA; Subkey: "Software\Classes\.parquet\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.csv\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.xlsx\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.db\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.sqlite\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\.sqlite3\OpenWithProgids"; ValueType: string; ValueName: "Acrux.DataFile"; ValueData: ""; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Acrux.exe"; Description: "{cm:LaunchProgram,Acrux}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; the app's own temporary parquet files (DataFrameProvider)
Type: filesandordirs; Name: "{%TEMP}\Acrux"

[Code]
var
  DownloadPage: TDownloadWizardPage;
  RedistDownloaded: Boolean;

function VCRuntimePresent: Boolean;
var
  Installed: Cardinal;
begin
  Result := FileExists(ExpandConstant('{sys}\vcruntime140.dll')) or
    (RegQueryDWordValue(HKLM64, 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64',
      'Installed', Installed) and (Installed = 1));
end;

procedure WarnNoRuntime(const Reason: String);
begin
  SuppressibleMsgBox(Reason + #13#10#13#10 +
    'Acrux will be installed, but it can''t open data files until the Microsoft ' +
    'Visual C++ Redistributable (x64) is installed:' + #13#10 + '{#VCRedistUrl}',
    mbError, MB_OK, IDOK);
end;

procedure InitializeWizard;
begin
  DownloadPage := CreateDownloadPage(SetupMessage(msgWizardPreparing),
    'Downloading the Microsoft Visual C++ runtime that Acrux needs...', nil);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID <> wpReady) or VCRuntimePresent then
    Exit;
  DownloadPage.Clear;
  DownloadPage.Add('{#VCRedistUrl}', 'vc_redist.x64.exe', '');
  DownloadPage.Show;
  try
    try
      DownloadPage.Download;
      RedistDownloaded := True;
    except
      if not DownloadPage.AbortedByUser then
        WarnNoRuntime('The Microsoft Visual C++ runtime couldn''t be downloaded: ' +
          GetExceptionMessage);
    end;
  finally
    DownloadPage.Hide;
  end;
end;

// The command line's folder in the user's PATH (HKCU, no admin), matched as
// a whole entry and regardless of case, as Windows does.
const
  EnvKey = 'Environment';

function CliFolder: String;
begin
  Result := ExpandConstant('{app}\cli');
end;

function InPath(const Paths, Dir: String): Integer;
begin
  Result := Pos(';' + Uppercase(Dir) + ';', ';' + Uppercase(Paths) + ';');
end;

procedure AddToPath(const Dir: String);
var
  Paths: String;
begin
  if not RegQueryStringValue(HKCU, EnvKey, 'Path', Paths) then
    Paths := '';
  if InPath(Paths, Dir) > 0 then
    Exit;
  if (Paths <> '') and (Paths[Length(Paths)] <> ';') then
    Paths := Paths + ';';
  // expandsz keeps the user's own %VARIABLE% entries working
  RegWriteExpandStringValue(HKCU, EnvKey, 'Path', Paths + Dir);
end;

procedure RemoveFromPath(const Dir: String);
var
  Paths, S: String;
  P: Integer;
begin
  if not RegQueryStringValue(HKCU, EnvKey, 'Path', Paths) then
    Exit;
  P := InPath(Paths, Dir);
  if P = 0 then
    Exit;
  S := ';' + Paths + ';';
  Delete(S, P, Length(Dir) + 1);
  RegWriteExpandStringValue(HKCU, EnvKey, 'Path', Copy(S, 2, Length(S) - 2));
end;

// The context menu: the package registered for this user (Add-AppxPackage,
// with {app} as its external location), as Microsoft's sparse package sample
// for Inno Setup does (microsoft/WinAppCli, samples/sparse-app). The command
// goes inline (-Command): a policy that only runs signed scripts would
// refuse a script file.
const
  MenuPackage = 'Acrux.ContextMenu';

// a PowerShell single-quoted literal
function PSQuote(const S: String): String;
begin
  Result := S;
  StringChangeEx(Result, '''', '''''', True);
  Result := '''' + Result + '''';
end;

function PowerShell(const Command: String; var ResultCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "' + Command + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// The package away, and the DLL with it: the menu runs the DLL in a
// dllhost.exe of its own that outlives the menu and holds the file, which
// neither an update nor the uninstaller could then replace or delete.
// Nothing to do when neither is there.
procedure RemoveContextMenu;
var
  ResultCode: Integer;
begin
  PowerShell('Get-AppxPackage -Name ' + PSQuote(MenuPackage) + ' | Remove-AppxPackage', ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /FI "IMAGENAME eq dllhost.exe" /FI "MODULES eq Acrux.COM.dll"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

// Acrux installs either way: the menu is an option, as the runtime is.
// The error is the deployment's HRESULT, which Microsoft's
// "Troubleshooting packaging, deployment, and query of Windows apps" lists.
procedure AddContextMenu;
var
  ResultCode: Integer;
  App: String;
begin
  App := ExpandConstant('{app}');
  if not PowerShell('try { Add-AppxPackage -Path ' + PSQuote(App + '\Acrux.ContextMenu.msix') +
      ' -ExternalLocation ' + PSQuote(App) + ' -ErrorAction Stop } ' +
      'catch { $e = $_.Exception; while ($e.InnerException) { $e = $e.InnerException }; exit $e.HResult }',
      ResultCode) then
    SuppressibleMsgBox('Acrux is installed, but the right-click menu wasn''t added: PowerShell didn''t start (' +
      SysErrorMessage(ResultCode) + ').', mbError, MB_OK, IDOK)
  else if ResultCode <> 0 then
    SuppressibleMsgBox(Format('Acrux is installed, but the right-click menu wasn''t added (error 0x%.8x). ' +
      'Running setup again tries once more.', [ResultCode]), mbError, MB_OK, IDOK);
end;

// Before the files: [InstallDelete] and the copy replace the DLL, and an
// update with the option unchecked leaves no menu behind
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  RemoveContextMenu;
  Result := '';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // before the files go
  if CurUninstallStep = usUninstall then
    RemoveContextMenu;
  if CurUninstallStep = usPostUninstall then
    RemoveFromPath(CliFolder);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ResultCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  // an upgrade without the option checked takes the command line away
  if WizardIsTaskSelected('cli') then
    AddToPath(CliFolder)
  else
    RemoveFromPath(CliFolder);
  if WizardIsTaskSelected('contextmenu') then
  begin
    WizardForm.StatusLabel.Caption := 'Adding Acrux to the right-click menu...';
    AddContextMenu;
  end;
  if not RedistDownloaded then
    Exit;
  WizardForm.StatusLabel.Caption := 'Installing the Microsoft Visual C++ runtime...';
  // "runas": the redistributable installs for the whole machine, so Windows asks for admin
  if not ShellExec('runas', ExpandConstant('{tmp}\vc_redist.x64.exe'),
      '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, ResultCode) then
    WarnNoRuntime('The Microsoft Visual C++ runtime wasn''t installed (' +
      SysErrorMessage(ResultCode) + ').')
  // 3010: installed, restart pending; 1638: a newer version is already there
  else if (ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1638) then
    WarnNoRuntime(Format('The Microsoft Visual C++ runtime installer failed (exit code %d).', [ResultCode]))
  else if not VCRuntimePresent then
    WarnNoRuntime('The Microsoft Visual C++ runtime installer finished, but vcruntime140.dll isn''t there.');
end;
