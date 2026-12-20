; InputLeap Windows installer (Inno Setup 6.7.4+)
; Build: packaging\build-installer.ps1  (or ISCC.exe /DMyAppVersion=1.1.1 InputLeap.iss)

#ifndef MyAppVersion
  #define MyAppVersion "1.1.1"
#endif

[Setup]
AppId={{7B2E4F1A-9C3D-4A58-B6E7-2F1D8C5A0314}
AppName=InputLeap
AppVersion={#MyAppVersion}
AppVerName=InputLeap {#MyAppVersion}
AppPublisher=InputLeap
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany=InputLeap
VersionInfoDescription=InputLeap Setup
VersionInfoProductName=InputLeap
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={autopf}\InputLeap
DefaultGroupName=InputLeap
DisableProgramGroupPage=yes
DisableDirPage=no
DisableWelcomePage=no
ShowLanguageDialog=yes
WizardStyle=modern dynamic
SetupIconFile=..\build\InputLeap.ico
UninstallDisplayIcon={app}\InputLeap.ico
UninstallDisplayName=InputLeap
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=no
RestartApplications=no
Compression=lzma2
SolidCompression=yes
OutputDir=..\dist
OutputBaseFilename=InputLeap-{#MyAppVersion}-x64

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"

[CustomMessages]
english.InstallingService=Installing InputLeap service...
chinesesimplified.InstallingService=正在安装 InputLeap 服务...
english.UninstallingService=Removing InputLeap service...
chinesesimplified.UninstallingService=正在移除 InputLeap 服务...

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "..\build\il-agent.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\InputLeapUI.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\InputLeapFileHost.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\InputLeap.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\build\InputLeapIcon.png"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\InputLeap"; Filename: "{app}\InputLeapUI.exe"; IconFilename: "{app}\InputLeap.ico"; WorkingDir: "{app}"
Name: "{autodesktop}\InputLeap"; Filename: "{app}\InputLeapUI.exe"; IconFilename: "{app}\InputLeap.ico"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\il-agent.exe"; Parameters: "--install-service"; StatusMsg: "{cm:InstallingService}"; Flags: runhidden waituntilterminated
Filename: "{app}\InputLeapUI.exe"; Description: "{cm:LaunchProgram,InputLeap}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "{app}\il-agent.exe"; Parameters: "--uninstall-service"; Flags: runhidden waituntilterminated; RunOnceId: "UninstallInputLeapService"

[UninstallDelete]
Type: filesandordirs; Name: "{localappdata}\InputLeap"
Type: filesandordirs; Name: "{userappdata}\InputLeap"
Type: filesandordirs; Name: "{commonappdata}\InputLeap"

[Code]
const
  UninstallKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall';
  UninstallKey32 = 'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall';
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\InputLeapSecure';

function LastSlash(const S: String): Integer;
var
  I: Integer;
begin
  Result := 0;
  for I := 1 to Length(S) do
    if S[I] = '\' then
      Result := I;
end;

function ExtractInstallDirFromImagePath(const ImagePath: String): String;
var
  S: String;
  QuotePos, SlashPos: Integer;
begin
  Result := '';
  S := Trim(ImagePath);
  if (Length(S) >= 2) and (S[1] = '"') then
  begin
    QuotePos := Pos('"', Copy(S, 2, Length(S) - 1));
    if QuotePos > 0 then
    begin
      S := Copy(S, 2, QuotePos - 1);
      SlashPos := LastSlash(S);
      if SlashPos > 1 then
        Result := Copy(S, 1, SlashPos - 1);
    end;
  end
  else
  begin
    QuotePos := Pos(' ', S);
    if QuotePos > 0 then
      S := Copy(S, 1, QuotePos - 1);
    SlashPos := LastSlash(S);
    if SlashPos > 1 then
      Result := Copy(S, 1, SlashPos - 1);
  end;
end;

function GetExistingInstallDir(): String;
var
  ImagePath: String;
begin
  Result := '';
  if RegQueryStringValue(HKLM, ServiceKey, 'ImagePath', ImagePath) then
    Result := ExtractInstallDirFromImagePath(ImagePath);
  if (Result = '') or (not DirExists(Result)) then
    Result := '';
end;

procedure StopInputLeapProcesses();
var
  ResultCode: Integer;
begin
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop InputLeapSecure', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(800);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM InputLeapUI.exe /IM InputLeapFileHost.exe /IM il-agent.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function IsMsiInputLeap(const SubKey: String): Boolean;
var
  DisplayName: String;
  WindowsInstaller: DWORD;
begin
  Result :=
    RegQueryStringValue(HKLM, SubKey, 'DisplayName', DisplayName) and
    (CompareText(DisplayName, 'InputLeap') = 0) and
    RegQueryDWordValue(HKLM, SubKey, 'WindowsInstaller', WindowsInstaller) and
    (WindowsInstaller = 1);
end;

procedure AddProduct(var Products: TArrayOfString; const ProductCode: String);
var
  I, N: Integer;
  Exists: Boolean;
begin
  N := GetArrayLength(Products);
  Exists := False;
  for I := 0 to N - 1 do
    if CompareText(Products[I], ProductCode) = 0 then
      Exists := True;
  if not Exists then
  begin
    SetArrayLength(Products, N + 1);
    Products[N] := ProductCode;
  end;
end;

function CollectMsiProducts(): TArrayOfString;
var
  Names: TArrayOfString;
  Products: TArrayOfString;
  I: Integer;
  Name: String;
  SubKey: String;
begin
  if RegGetSubkeyNames(HKLM, UninstallKey, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      Name := Names[I];
      if (Length(Name) > 2) and (Name[1] = '{') and (Name[Length(Name)] = '}') then
      begin
        SubKey := UninstallKey + '\' + Name;
        if IsMsiInputLeap(SubKey) then
          AddProduct(Products, Name);
      end;
    end;
  if RegGetSubkeyNames(HKLM, UninstallKey32, Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      Name := Names[I];
      if (Length(Name) > 2) and (Name[1] = '{') and (Name[Length(Name)] = '}') then
      begin
        SubKey := UninstallKey32 + '\' + Name;
        if IsMsiInputLeap(SubKey) then
          AddProduct(Products, Name);
      end;
    end;
  Result := Products;
end;

function MigrateExistingMsi(): String;
var
  Products: TArrayOfString;
  I, ResultCode: Integer;
  Params: String;
begin
  Result := '';
  Products := CollectMsiProducts();
  for I := 0 to GetArrayLength(Products) - 1 do
  begin
    if Result = '' then
    begin
      Log('Removing previous MSI installation: ' + Products[I]);
      Params := '/x ' + Products[I] + ' /qn /norestart';
      if not Exec(ExpandConstant('{sys}\msiexec.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
        Result := 'Failed to launch msiexec to remove the previous MSI installation.'
      else if (ResultCode <> 0) and (ResultCode <> 1605) and (ResultCode <> 3010) then
        Result := 'Removing the previous MSI installation failed (code ' + IntToStr(ResultCode) + ').';
    end;
  end;
end;

procedure InitializeWizard();
var
  ExistingDir: String;
begin
  ExistingDir := GetExistingInstallDir();
  if ExistingDir <> '' then
  begin
    Log('Existing InputLeap install dir: ' + ExistingDir);
    WizardForm.DirEdit.Text := ExistingDir;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopInputLeapProcesses();
  Result := MigrateExistingMsi();
  if Result = '' then
    StopInputLeapProcesses();
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    StopInputLeapProcesses();
  if CurUninstallStep = usPostUninstall then
  begin
    RegDeleteKeyIncludingSubkeys(HKCU, 'Software\InputLeap');
    RegDeleteKeyIncludingSubkeys(HKLM, 'Software\InputLeap');
  end;
end;
