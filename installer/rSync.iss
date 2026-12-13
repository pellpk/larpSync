; rSync installer (Inno Setup 7). Build: open this file in Inno Setup and press Compile (Ctrl+F9),
; or run ISCC.exe rSync.iss. Output goes to installer\Output\.
; Before building, publish the app into installer\publish (see the [Files] section).

; the version comes from rSync.csproj via build-installer.ps1 (/DAppVersion=...); this is only the fallback
#ifndef AppVersion
  #define AppVersion "0.5.0"
#endif
; versions of the bundled DCS-gRPC and ACRE plugin (build-installer.ps1 keeps them up to date)
#define AcreVersion GetVersionNumbersString("payload\acre\acre2_win64.dll")
#define GrpcFile FileOpen("payload\dcs-grpc\release.txt")
#define GrpcVersion Trim(FileRead(GrpcFile))
#expr FileClose(GrpcFile)

[Setup]
; never change AppId: it's how a newer installer (or the updater) finds the old install
AppId={{8C2A9F57-3D1B-4E6A-9B1E-5A7C2F0D4E11}
AppName=rSync
AppVersion={#AppVersion}
AppPublisher=rakostar
AppPublisherURL=https://github.com/pellpk/rSync
DefaultDirName={localappdata}\Programs\rSync
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=rSync Installer v{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
UninstallDisplayIcon={app}\rSync.exe
WizardStyle=modern

[Tasks]
Name: dcs; Description: "DCS: rSync hook and cockpit radio export"
Name: grpc; Description: "DCS: DCS-gRPC {#GrpcVersion} (needed to fly DCS singleplayer with rSync)"
Name: acre; Description: "TeamSpeak: ACRE2 plugin {#AcreVersion}"
Name: desktopicon; Description: "Desktop shortcut"

[Files]
Source: "publish\rSync.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\Update rSync.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\typemap.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\weapons.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"
; for DCS server admins, not installed into DCS
Source: "..\dcs\Scripts\Hooks\rSync-AutoConnect.lua"; DestDir: "{app}\dcs-server"

; {code:DcsDir} = the Saved Games\DCS folder picked on the DCS page
Source: "..\dcs\Scripts\rSync\*"; DestDir: "{code:DcsDir}\Scripts\rSync"; Flags: recursesubdirs ignoreversion; Tasks: dcs
Source: "..\dcs\Scripts\Hooks\rSync-hook.lua"; DestDir: "{code:DcsDir}\Scripts\Hooks"; Flags: ignoreversion; Tasks: dcs
Source: "payload\dcs-grpc\*"; DestDir: "{code:DcsDir}"; Excludes: "release.txt"; Flags: recursesubdirs ignoreversion; Tasks: grpc
Source: "payload\acre\acre2_win64.dll"; DestDir: "{code:AcreDir}"; Flags: ignoreversion; Tasks: acre; Check: AcreNeeded

[Icons]
Name: "{autoprograms}\rSync"; Filename: "{app}\rSync.exe"
Name: "{autoprograms}\Update rSync"; Filename: "{app}\Update rSync.exe"
Name: "{autodesktop}\rSync"; Filename: "{app}\rSync.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\rSync.exe"; Description: "Start rSync"; Flags: nowait postinstall skipifsilent
; after an update through Update rSync (silent install), start rSync again
Filename: "{app}\rSync.exe"; Flags: nowait; Check: WizardSilent

[Code]
var
  DcsPage: TInputDirWizardPage;

// Saved Games\DCS, or DCS.openbeta if that's the only one
function DefaultDcsDir: String;
begin
  Result := ExpandConstant('{%USERPROFILE}\Saved Games\DCS');
  if not DirExists(Result) and DirExists(Result + '.openbeta') then
    Result := Result + '.openbeta';
end;

function DcsDir(Param: String): String;
begin
  Result := DcsPage.Values[0];
end;

// TeamSpeak's own plugins folder, from the registry (empty if TeamSpeak isn't installed)
function TeamSpeakDir: String;
begin
  if not RegQueryStringValue(HKCU, 'Software\TeamSpeak 3 Client', '', Result) then
    if not RegQueryStringValue(HKLM, 'Software\TeamSpeak 3 Client', '', Result) then
      Result := '';
end;

// where an existing ACRE plugin is (TeamSpeak's own plugins folder or the per-user one), '' if none
function ExistingAcre: String;
begin
  Result := ExpandConstant('{userappdata}\TS3Client\plugins\acre2_win64.dll');
  if FileExists(Result) then Exit;
  if TeamSpeakDir <> '' then
  begin
    Result := AddBackslash(TeamSpeakDir) + 'plugins\acre2_win64.dll';
    if FileExists(Result) then Exit;
  end;
  Result := '';
end;

// install ACRE if there's none, or the one there is older than ours
function AcreNeeded: Boolean;
var
  Have, Ours: Int64;
begin
  Result := True;
  if ExistingAcre = '' then Exit;
  if GetPackedVersion(ExistingAcre, Have) and StrToVersion('{#AcreVersion}', Ours) then
    Result := ComparePackedVersion(Have, Ours) < 0;
end;

// replace the old plugin where it is, else put it in the per-user plugins folder
function AcreDir(Param: String): String;
begin
  if ExistingAcre <> '' then
    Result := ExtractFileDir(ExistingAcre)
  else
    Result := ExpandConstant('{userappdata}\TS3Client\plugins');
end;

procedure InitializeWizard;
begin
  DcsPage := CreateInputDirPage(wpSelectTasks, 'DCS folder', 'Where is your DCS Saved Games folder?',
    'Pick the DCS folder inside Saved Games (the one with Config, Mods and Scripts in it).', False, '');
  DcsPage.Add('');
  // /DCSDIR=... wins, then the folder picked last time (so silent updates go to the same place), then the default
  DcsPage.Values[0] := ExpandConstant('{param:DCSDIR|' + GetPreviousData('DcsDir', DefaultDcsDir) + '}');
end;

// remember the DCS folder for the next install/update
procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'DcsDir', DcsPage.Values[0]);
end;

// only ask for the DCS folder if something goes into DCS
function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DcsPage.ID) and not WizardIsTaskSelected('dcs') and not WizardIsTaskSelected('grpc');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectTasks) and WizardIsTaskSelected('acre') and (TeamSpeakDir = '')
     and not DirExists(ExpandConstant('{userappdata}\TS3Client')) then
    Result := MsgBox('TeamSpeak 3 doesn''t look installed. Install it first so ACRE has somewhere to go.' + #13#10 +
      'Continue anyway?', mbConfirmation, MB_YESNO) = IDYES;
  if (CurPageID = DcsPage.ID) and not DirExists(DcsPage.Values[0]) then
    Result := MsgBox('That folder doesn''t exist. Use it anyway?', mbConfirmation, MB_YESNO) = IDYES;
end;

// add a line to a text file unless it's already in there
procedure AddLine(FileName, Line, LookFor: String);
var
  Text: AnsiString;
begin
  if not LoadStringFromFile(FileName, Text) then Text := '';
  if Pos(LookFor, String(Text)) = 0 then
  begin
    ForceDirectories(ExtractFileDir(FileName));
    if (Length(Text) > 0) and (Text[Length(Text)] <> #10) then Text := Text + #13#10;
    SaveStringToFile(FileName, Text + Line + #13#10, False);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  // cockpit radios: run rSync's copy of SRS's export from Export.lua (next to SRS's own line)
  if WizardIsTaskSelected('dcs') then
    AddLine(DcsDir('') + '\Scripts\Export.lua',
      'pcall(function() local lfs=require(''lfs'');dofile(lfs.writedir()..[[Scripts\rSync\rSync-Export.lua]]); end,nil)',
      'rSync-Export.lua');
  // DCS-gRPC settings rSync needs (lines added at the end win over earlier ones)
  if WizardIsTaskSelected('grpc') then
  begin
    AddLine(DcsDir('') + '\Config\dcs-grpc.lua', 'autostart = true', 'autostart = true');
    AddLine(DcsDir('') + '\Config\dcs-grpc.lua', 'evalEnabled = true', 'evalEnabled = true');
  end;
end;
