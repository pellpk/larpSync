; larpSync installer (Inno Setup 7). Build: open this file in Inno Setup and press Compile (Ctrl+F9),
; or run ISCC.exe larpSync.iss. Output goes to installer\Output\.
; Before building, publish the app into installer\publish (see the [Files] section).

; the version comes from larpSync.csproj via build-installer.ps1 (/DAppVersion=...); this is only the fallback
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
AppName=larpSync
AppVersion={#AppVersion}
AppPublisher=rakostar
AppPublisherURL=https://github.com/pellpk/larpSync
DefaultDirName={localappdata}\Programs\larpSync
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
OutputDir=Output
OutputBaseFilename=larpSync Installer v{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
UninstallDisplayIcon={app}\larpSync.exe
WizardStyle=modern

[Tasks]
Name: dcs; Description: "DCS: larpSync hook and cockpit radio export"
Name: grpc; Description: "DCS: DCS-gRPC {#GrpcVersion} (needed to fly DCS singleplayer with larpSync)"
Name: acre; Description: "TeamSpeak: ACRE2 plugin {#AcreVersion}"
Name: desktopicon; Description: "Desktop shortcut"

[Files]
Source: "publish\larpSync.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\Update larpSync.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\typemap.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\weapons.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"
; for DCS server admins, not installed into DCS
Source: "..\dcs\Scripts\Hooks\larpSync-AutoConnect.lua"; DestDir: "{app}\dcs-server"

; {code:DcsDir} = the Saved Games\DCS folder picked on the DCS page
Source: "..\dcs\Scripts\larpSync\*"; DestDir: "{code:DcsDir}\Scripts\larpSync"; Flags: recursesubdirs ignoreversion; Tasks: dcs
Source: "..\dcs\Scripts\Hooks\larpSync-hook.lua"; DestDir: "{code:DcsDir}\Scripts\Hooks"; Flags: ignoreversion; Tasks: dcs
Source: "payload\dcs-grpc\*"; DestDir: "{code:DcsDir}"; Excludes: "release.txt"; Flags: recursesubdirs ignoreversion; Tasks: grpc
Source: "payload\acre\acre2_win64.dll"; DestDir: "{code:AcreDir}"; Flags: ignoreversion; Tasks: acre; Check: AcreNeeded

[Icons]
Name: "{autoprograms}\larpSync"; Filename: "{app}\larpSync.exe"
Name: "{autoprograms}\Update larpSync"; Filename: "{app}\Update larpSync.exe"
Name: "{autodesktop}\larpSync"; Filename: "{app}\larpSync.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\larpSync.exe"; Description: "Start larpSync"; Flags: nowait postinstall skipifsilent
; after an update through Update larpSync (silent install), start larpSync again
Filename: "{app}\larpSync.exe"; Flags: nowait; Check: WizardSilent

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

// DCS World's install folder (the one with bin and Scripts): DCS's own registry entry, else Steam's, else the default
function DefaultDcsInstall: String;
var
  Steam: String;
begin
  if RegQueryStringValue(HKCU, 'Software\Eagle Dynamics\DCS World', 'Path', Result) and DirExists(Result) then Exit;
  if RegQueryStringValue(HKCU, 'Software\Eagle Dynamics\DCS World OpenBeta', 'Path', Result) and DirExists(Result) then Exit;
  if RegQueryStringValue(HKCU, 'Software\Valve\Steam', 'SteamPath', Steam) then
  begin
    Result := AddBackslash(Steam) + 'steamapps\common\DCSWorld';
    if DirExists(Result) then Exit;
  end;
  Result := ExpandConstant('{commonpf}\Eagle Dynamics\DCS World');
end;

function DcsInstallDir: String;
begin
  Result := DcsPage.Values[1];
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
  DcsPage := CreateInputDirPage(wpSelectTasks, 'DCS folders', 'Where are your DCS folders?',
    'First the DCS folder inside Saved Games (the one with Config, Mods and Scripts in it). ' +
    'Then where DCS World itself is installed (the one with bin and Scripts in it).', False, '');
  DcsPage.Add('Saved Games\DCS:');
  DcsPage.Add('DCS World install:');
  // /DCSDIR=... wins, then the folder picked last time (so silent updates go to the same place), then the default
  DcsPage.Values[0] := ExpandConstant('{param:DCSDIR|' + GetPreviousData('DcsDir', DefaultDcsDir) + '}');
  DcsPage.Values[1] := ExpandConstant('{param:DCSINSTALL|' + GetPreviousData('DcsInstall', DefaultDcsInstall) + '}');
end;

// remember the DCS folder for the next install/update
procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'DcsDir', DcsPage.Values[0]);
  SetPreviousData(PreviousDataKey, 'DcsInstall', DcsPage.Values[1]);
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
    Result := MsgBox('TeamSpeak 3 doesn''t look installed. You need to install it for ACRE2 to work.' + #13#10 +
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

// DCS-gRPC only starts if DCS's own Scripts\MissionScripting.lua loads it, right after ScriptingSystem.lua
// (before DCS locks scripting down). DCS updates put that file back, so this runs on every install and update.
procedure AddGrpcToMissionScripting;
var
  FileName, Line, Anchor, Text: String;
  Raw: AnsiString;
  P: Integer;
begin
  FileName := AddBackslash(DcsInstallDir) + 'Scripts\MissionScripting.lua';
  Line := 'dofile(lfs.writedir()..[[Scripts\DCS-gRPC\grpc-mission.lua]])';
  if not LoadStringFromFile(FileName, Raw) then
  begin
    if not WizardSilent then
      MsgBox('Couldn''t find ' + FileName + '.' + #13#10 + #13#10 +
        'DCS-gRPC won''t start until this line is added to DCS World\Scripts\MissionScripting.lua, ' +
        'right under dofile(''Scripts/ScriptingSystem.lua''):' + #13#10 + #13#10 + Line, mbInformation, MB_OK);
    Exit;
  end;
  Text := String(Raw);
  if Pos('grpc-mission.lua', Text) > 0 then Exit;
  Anchor := 'dofile(''Scripts/ScriptingSystem.lua'')';
  P := Pos(Anchor, Text);
  if P > 0 then
    Insert(#13#10 + Line, Text, P + Length(Anchor))
  else
    Text := Line + #13#10 + Text;
  if not SaveStringToFile(FileName, AnsiString(Text), False) then
  begin
    if not WizardSilent then
      MsgBox('Windows wouldn''t let larpSync change ' + FileName + ' (DCS is probably in Program Files).' + #13#10 + #13#10 +
        'Open it as administrator and add this line right under dofile(''Scripts/ScriptingSystem.lua''):' + #13#10 + #13#10 +
        Line, mbInformation, MB_OK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then Exit;
  // cockpit radios: run larpSync's copy of SRS's export from Export.lua (next to SRS's own line)
  if WizardIsTaskSelected('dcs') then
    AddLine(DcsDir('') + '\Scripts\Export.lua',
      'pcall(function() local lfs=require(''lfs'');dofile(lfs.writedir()..[[Scripts\larpSync\larpSync-Export.lua]]); end,nil)',
      'larpSync-Export.lua');
  // DCS-gRPC settings larpSync needs (lines added at the end win over earlier ones)
  if WizardIsTaskSelected('grpc') then
  begin
    AddLine(DcsDir('') + '\Config\dcs-grpc.lua', 'autostart = true', 'autostart = true');
    AddLine(DcsDir('') + '\Config\dcs-grpc.lua', 'evalEnabled = true', 'evalEnabled = true');
    AddGrpcToMissionScripting;
    // so larpSync can tell you when a DCS update has taken the line out again
    SaveStringToFile(ExpandConstant('{app}\dcs-install.txt'), AnsiString(DcsInstallDir), False);
  end;
end;
