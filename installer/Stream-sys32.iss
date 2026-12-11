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

[Code]
var
  PriorFiles: TArrayOfString;

function GetPathAttributes(const FileName: String): LongWord;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function NoReparsePoints(Path: String): Boolean;
var
  Attributes: LongWord;
  Parent: String;
begin
  Result := False;
  while Path <> '' do
  begin
    Attributes := GetPathAttributes(Path);
    if (Attributes <> $FFFFFFFF) and ((Attributes and $400) <> 0) then Exit;
    Parent := ExtractFileDir(Path);
    if (Parent = Path) or (Parent = '') then Break;
    Path := Parent;
  end;
  Result := True;
end;

function SafeRelativePath(const Value: String): Boolean;
var
  I, J, DotIndex: Integer;
  Part, Stem: String;
begin
  Result := False;
  if (Length(Value) = 0) or (Length(Value) > 220) then Exit;
  for I := 1 to Length(Value) do
    if not ((Value[I] >= 'A') and (Value[I] <= 'Z')) and
       not ((Value[I] >= 'a') and (Value[I] <= 'z')) and
       not ((Value[I] >= '0') and (Value[I] <= '9')) and
       (Value[I] <> '_') and (Value[I] <> '-') and (Value[I] <> '.') and (Value[I] <> '/') then Exit;
  J := 1;
  for I := 1 to Length(Value) + 1 do
  begin
    if (I <= Length(Value)) then
      if Value[I] <> '/' then Continue;
    Part := Copy(Value, J, I - J);
    if Part = '' then Exit;
    if (Part = '.') or (Part = '..') or (Part[Length(Part)] = '.') then Exit;
    DotIndex := Pos('.', Part);
    if DotIndex = 0 then Stem := Uppercase(Part) else Stem := Uppercase(Copy(Part, 1, DotIndex - 1));
    if (Stem = 'CON') or (Stem = 'PRN') or (Stem = 'AUX') or (Stem = 'NUL') then Exit;
    if Length(Stem) = 4 then
      if ((Copy(Stem, 1, 3) = 'COM') or (Copy(Stem, 1, 3) = 'LPT')) and
         (Stem[4] >= '0') and (Stem[4] <= '9') then Exit;
    J := I + 1;
  end;
  Result := True;
end;

function ReadOwnedFiles(const Payload: String; var Files: TArrayOfString): Boolean;
var
  I: Integer;
  Manifest: String;
  Size: Int64;
begin
  Result := False;
  SetArrayLength(Files, 0);
  Manifest := Payload + '\installer-owned-files.txt';
  if not FileExists(Manifest) then Exit;
  if not NoReparsePoints(Manifest) then Exit;
  if not FileSize64(Manifest, Size) then Exit;
  if (Size <= 0) or (Size > 1048576) then Exit;
  if not LoadStringsFromFile(Manifest, Files) then Exit;
  if (GetArrayLength(Files) < 5) or (GetArrayLength(Files) > 4096) then Exit;
  for I := 0 to GetArrayLength(Files) - 1 do
    if not SafeRelativePath(Files[I]) then Exit;
  Result := True;
end;

function InList(const Value: String; const Items: TArrayOfString): Boolean;
var
  I: Integer;
begin
  Result := True;
  for I := 0 to GetArrayLength(Items) - 1 do
    if CompareText(Value, Items[I]) = 0 then Exit;
  Result := False;
end;

procedure RemoveOwnedFiles(const Payload: String; const OldFiles, KeepFiles: TArrayOfString);
var
  I: Integer;
  Relative, Target, Parent: String;
begin
  if not NoReparsePoints(Payload) then Exit;
  for I := 0 to GetArrayLength(OldFiles) - 1 do
  begin
    Relative := OldFiles[I];
    if not SafeRelativePath(Relative) or InList(Relative, KeepFiles) then Continue;
    StringChangeEx(Relative, '/', '\', True);
    Target := Payload + '\' + Relative;
    if not NoReparsePoints(Target) then Continue;
    if FileExists(Target) then
      if not DeleteFile(Target) then Continue;
    Parent := ExtractFileDir(Target);
    while (CompareText(Parent, Payload) <> 0) and (Parent <> '') do
    begin
      if not RemoveDir(Parent) then Break;
      Parent := ExtractFileDir(Parent);
    end;
  end;
  RemoveDir(Payload); // Only succeeds if empty; unrelated files remain.
end;

function InitializeUninstall(): Boolean;
var
  Payload: String;
begin
  Payload := ExpandConstant('{app}\payload');
  Result := NoReparsePoints(Payload);
  if not Result then
  begin
    MsgBox('The installation contains a redirected path. Remove the redirection before uninstalling.', mbError, MB_OK);
    Exit;
  end;
  if not ReadOwnedFiles(Payload, PriorFiles) then SetArrayLength(PriorFiles, 0);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Empty: TArrayOfString;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    SetArrayLength(Empty, 0);
    RemoveOwnedFiles(ExpandConstant('{app}\payload'), PriorFiles, Empty);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Current: TArrayOfString;
  Payload: String;
begin
  if CurStep = ssPostInstall then
  begin
    Payload := ExpandConstant('{app}\payload');
    if ReadOwnedFiles(Payload, Current) then RemoveOwnedFiles(Payload, PriorFiles, Current);
  end;
end;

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
  if not NoReparsePoints(Target + '\payload') then
  begin
    Result := 'Reparse points are not supported by the updater or installer.';
    Exit;
  end;
  if not ReadOwnedFiles(Target + '\payload', PriorFiles) then SetArrayLength(PriorFiles, 0);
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
