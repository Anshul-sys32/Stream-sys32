#ifndef AppVersion
  #error AppVersion is required
#endif
#ifndef PayloadDir
  #error PayloadDir is required
#endif
#ifndef OutputFolder
  #error OutputFolder is required
#endif
#define AppName "Stream-sys32"
#define ProductId "Stream-sys32.Windows"
#define InstalledVersion GetVersionNumbersString(PayloadDir + "\Desktop.dll")

[Setup]
AppId={#ProductId}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Anshul-sys32
AppPublisherURL=https://github.com/Anshul-sys32/Stream-sys32
AppSupportURL=https://github.com/Anshul-sys32/Stream-sys32/issues
AppUpdatesURL=https://github.com/Anshul-sys32/Stream-sys32/releases
DefaultDirName={localappdata}\Programs\Stream-sys32
DefaultGroupName=Stream-sys32
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousAppDir=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
OutputDir={#OutputFolder}
OutputBaseFilename=Stream-sys32-Setup-x64
SetupIconFile=..\src\Desktop\Assets\stream-icon.ico
UninstallDisplayIcon={app}\payload\Desktop.exe
UninstallDisplayName=Stream-sys32
UninstallFilesDir={app}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no
RestartApplications=no
AppMutex=Local\Stream-sys32-InstallerGuard
SetupMutex=Local\Stream-sys32-Setup
VersionInfoVersion={#AppVersion}.0

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}\payload"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Stream-sys32"; Filename: "{app}\payload\Desktop.exe"; WorkingDir: "{app}\payload"
Name: "{userdesktop}\Stream-sys32"; Filename: "{app}\payload\Desktop.exe"; WorkingDir: "{app}\payload"; Tasks: desktopicon

[Run]
Filename: "{app}\payload\Desktop.exe"; Parameters: "--installer-first-run"; WorkingDir: "{app}\payload"; Description: "Launch Stream-sys32"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; The payload is reserved exclusively for application binaries. In-app updates
; may have added files that were not part of the original Inno uninstall log.
; Never delete the separate LocalAppData\Stream-sys32 settings directory.
Type: filesandordirs; Name: "{app}\payload"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  OldVersion, NewVersion: Int64;
  Target, Existing: String;
begin
  Result := '';
  Target := ExpandConstant('{app}');
  if CompareText(RemoveBackslashUnlessRoot(Target), ExpandConstant('{localappdata}\Programs\Stream-sys32')) <> 0 then
  begin
    Result := 'Use the dedicated per-user installation directory. AppData and portable copies are separate.';
    Exit;
  end;
  Existing := Target + '\payload\Desktop.dll';
  if FileExists(Existing) then
  begin
    if not GetPackedVersion(Existing, OldVersion) then
    begin
      Result := 'Unable to verify the installed version. Uninstall the damaged application first; your settings are kept.';
      Exit;
    end;
    if not StrToVersion('{#InstalledVersion}', NewVersion) then
    begin
      Result := 'Unable to verify installer version.';
      Exit;
    end;
    if ComparePackedVersion(OldVersion, NewVersion) > 0 then
      Result := 'A newer version is already installed. Use Settings > About & updates instead.';
  end
  else if DirExists(Target + '\payload') then
    Result := 'The reserved application payload directory already exists without a valid installation. Remove or relocate that folder first.';
end;
