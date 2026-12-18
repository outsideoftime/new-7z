#ifndef AppVersion
 #define AppVersion "1.0.18"
#endif
#ifndef BuildId
 #error BuildId is required
#endif
#ifndef PayloadDir
 #error PayloadDir is required
#endif
#ifndef ReleaseDir
 #error ReleaseDir is required
#endif
#define RuntimeDir "Versions\" + AppVersion + "-" + BuildId
#ifndef TargetArchitecture
 #define TargetArchitecture "x64"
#endif
#ifndef InstallerAppId
 #define InstallerAppId "{{4F8A4D03-F13A-40C1-91EE-6D9957C98406}"
#endif
#ifndef SetupBaseName
 #define SetupBaseName "New7z-" + AppVersion + "-" + TargetArchitecture + "-Setup"
#endif
; The Windows 11 setup requires 11; the Windows 10 variant lowers this to 10.0.17763.
#ifndef MinWindowsVersion
 #define MinWindowsVersion "10.0.22000"
#endif
#ifndef NotesFile
 #if TargetArchitecture == "arm64"
 #define NotesFile "InstallNotes-Arm64.txt"
 #else
 #define NotesFile "InstallNotes.txt"
 #endif
#endif

[Setup]
AppId={#InstallerAppId}
AppName=New7z
AppVersion={#AppVersion}
AppPublisher=New7z
AppPublisherURL=https://github.com/outsideoftime/new-7z
AppVerName=New7z {#AppVersion}
VersionInfoVersion={#AppVersion}.0
DefaultDirName={localappdata}\Programs\New7z
DefaultGroupName=New7z
PrivilegesRequired=lowest
#if TargetArchitecture == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64compatible
#endif
MinVersion={#MinWindowsVersion}
WizardStyle=modern dynamic windows11
SetupIconFile={#PayloadDir}\Assets\New7z.ico
UninstallDisplayIcon={app}\{#RuntimeDir}\New7z.App.exe
OutputDir={#ReleaseDir}
OutputBaseFilename={#SetupBaseName}
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
RestartApplications=no
DisableProgramGroupPage=yes
AllowNoIcons=yes
ChangesAssociations=yes
InfoBeforeFile={#NotesFile}
UninstallFilesDir={app}\Uninstall
SetupLogging=yes

[Languages]
Name: "chinesesimp"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "shellmenu"; Description: "添加 New7z 资源管理器右键菜单"; GroupDescription: "系统集成："
Name: "fileassoc"; Description: "将 New7z 注册到默认应用和压缩包打开方式列表"; GroupDescription: "系统集成："
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式："; Flags: unchecked

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}\{#RuntimeDir}"; Excludes: "*.pdb"; Flags: recursesubdirs createallsubdirs
Source: "Integrate-Shell.ps1"; DestDir: "{app}\Installer"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\New7z"; Filename: "{app}\{#RuntimeDir}\New7z.App.exe"; WorkingDir: "{app}\{#RuntimeDir}"
Name: "{userdesktop}\New7z"; Filename: "{app}\{#RuntimeDir}\New7z.App.exe"; WorkingDir: "{app}\{#RuntimeDir}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#RuntimeDir}\New7z.App.exe"; Description: "启动 New7z"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  MOVEFILE_DELAY_UNTIL_REBOOT = 4;

function MoveFileExW(lpExistingFileName, lpNewFileName: String; dwFlags: Cardinal): Boolean;
  external 'MoveFileExW@kernel32.dll stdcall';

function CreateFileW(FileName: String; Access, Share, Security, Creation, Flags, Template: LongWord): THandle;
  external 'CreateFileW@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
var ActivityHandle, SharedActivityHandle: THandle;

function OpenActivity(const Folder: String): THandle;
begin
  Result := 0;
  if not ForceDirectories(Folder) then exit;
  Result := CreateFileW(Folder + '\activity.lock', $C0000000, 0, 0, 4, $80, 0);
  if Result = THandle(-1) then Result := 0;
end;

procedure ReleaseActivity;
begin
  if SharedActivityHandle <> 0 then begin CloseHandle(SharedActivityHandle); SharedActivityHandle := 0; end;
  if ActivityHandle <> 0 then begin CloseHandle(ActivityHandle); ActivityHandle := 0; end;
end;

function AcquireActivity: Boolean;
var Profile: String;
begin
  if SharedActivityHandle <> 0 then begin Result := True; exit; end;
  Result := False;
  Profile := GetEnv('USERPROFILE');
  if Profile = '' then exit;
  ActivityHandle := OpenActivity(ExpandConstant('{localappdata}\New7z'));
  if ActivityHandle = 0 then exit;
  SharedActivityHandle := OpenActivity(AddBackslash(Profile) + '.new7z-shared');
  Result := SharedActivityHandle <> 0;
  if not Result then ReleaseActivity;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not AcquireActivity then begin
    if ActiveLanguage = 'chinesesimp' then Result := 'New7z 任务正在运行，请完成或取消任务后再安装。'
    else Result := 'New7z tasks are running. Finish or cancel them, then retry installation.';
  end;
end;

procedure DeinitializeSetup;
begin
  ReleaseActivity;
end;

function InitializeUninstall: Boolean;
begin
  Result := AcquireActivity;
  if not Result then begin
    if ActiveLanguage = 'chinesesimp' then SuppressibleMsgBox('New7z 任务正在运行，请完成或取消任务后再卸载。', mbError, MB_OK, IDOK)
    else SuppressibleMsgBox('New7z tasks are running. Finish or cancel them before uninstalling.', mbError, MB_OK, IDOK);
  end;
end;

procedure DeinitializeUninstall;
begin
  ReleaseActivity;
end;

procedure ScheduleDelete(const FileName: String);
begin
  if not DeleteFile(FileName) then begin
    if MoveFileExW(FileName, '', MOVEFILE_DELAY_UNTIL_REBOOT) then
      Log('Scheduled for deletion after reboot: ' + FileName)
    else
      Log('Could not delete or schedule: ' + FileName);
  end;
end;

procedure DeleteTree(const Dir: String);
var
  FindRec: TFindRec;
  Item: String;
begin
  if FindFirst(Dir + '\*', FindRec) then
  try
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') then begin
        Item := Dir + '\' + FindRec.Name;
        if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0 then
          DeleteTree(Item)
        else
          ScheduleDelete(Item);
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
  RemoveDir(Dir);
end;

procedure CleanOldRuntimes;
var
  VersionsDir, TargetName, Dir: String;
  FindRec: TFindRec;
begin
  VersionsDir := ExpandConstant('{app}\Versions');
  TargetName := '{#AppVersion}-{#BuildId}';
  if not FindFirst(VersionsDir + '\*', FindRec) then exit;
  try
    repeat
      if ((FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) <> 0)
        and (FindRec.Name <> '.') and (FindRec.Name <> '..')
        and (FindRec.Name <> TargetName) then begin
        Dir := VersionsDir + '\' + FindRec.Name;
        Log('Removing previous runtime: ' + Dir);
        DeleteTree(Dir);
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

procedure CleanCrashDumps;
var
  DumpDir: String;
  FindRec: TFindRec;
begin
  DumpDir := ExpandConstant('{localappdata}\CrashDumps');
  if not FindFirst(DumpDir + '\New7z.App.exe.*.dmp', FindRec) then exit;
  try
    repeat
      if (FindRec.Attributes and FILE_ATTRIBUTE_DIRECTORY) = 0 then begin
        Log('Removing New7z crash dump: ' + FindRec.Name);
        ScheduleDelete(DumpDir + '\' + FindRec.Name);
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function IntegrationParameters(Action: String; IncludeRuntime: Boolean): String;
var Enabled, Associated, ClassicOnly: String;
begin
  Enabled := '0';
  if WizardIsTaskSelected('shellmenu') then Enabled := '1';
  Associated := '0';
  if WizardIsTaskSelected('fileassoc') then Associated := '1';
  ClassicOnly := '';
  if ExpandConstant('{param:CLASSICMENU|0}') = '1' then ClassicOnly := ' -ClassicOnly';
  Result := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{app}\Installer\Integrate-Shell.ps1') + '" -Action ' + Action +
    ' -InstallRoot "' + ExpandConstant('{app}') + '"';
  if IncludeRuntime then Result := Result + ' -RuntimeDirectory "' +
    ExpandConstant('{app}\{#RuntimeDir}') + '" -EnableMenu ' + Enabled + ' -EnableAssociations ' + Associated + ClassicOnly;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var ResultCode: Integer;
begin
  if CurStep = ssInstall then begin
    CleanOldRuntimes;
    CleanCrashDumps;
  end
  else if CurStep = ssPostInstall then begin
    { Appx registration can take a minute or more on some machines; run it detached
      so the installer does not appear frozen. }
    DeleteFile(ExpandConstant('{app}\integration-error.txt'));
    Log('Starting shell integration in the background.');
    // The modern menu probe and Appx cmdlets need the 64-bit Windows PowerShell.
    // The sys constant resolves to SysWOW64 when the setup is started from a 32-bit parent.
    if not Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'),
      IntegrationParameters('Install', True), '', SW_HIDE, ewNoWait, ResultCode) then begin
      Log('Could not start shell integration.');
      SuppressibleMsgBox('程序文件已安装，但右键菜单注册组件未能启动。请稍后在设置中点击「修复右键菜单注册」。', mbError, MB_OK, IDOK);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var ResultCode: Integer; Parameters: String;
begin
  if CurUninstallStep = usUninstall then begin
    Parameters := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
      ExpandConstant('{app}\Installer\Integrate-Shell.ps1') + '" -Action Remove -InstallRoot "' + ExpandConstant('{app}') + '"';
    if not Exec(ExpandConstant('{sysnative}\WindowsPowerShell\v1.0\powershell.exe'), Parameters,
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
      RaiseException('无法移除右键菜单，请关闭 New7z 后重试卸载。');
  end;
end;

[UninstallDelete]
Type: filesandordirs; Name: "{app}\Versions"
Type: files; Name: "{app}\installation.json"
Type: files; Name: "{app}\integration-error.txt"
