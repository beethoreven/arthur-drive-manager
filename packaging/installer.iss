; 阿舍雲管理的安裝檔（Inno Setup 6）。由 build_installer.bat 編譯，不要直接編譯這個檔案：
; 它會先把要裝的東西放進 staging\app\：
;   - dotnet publish 的阿舍雲管理（自帶 .NET 執行環境，裝的電腦不用另外裝 .NET）
;   - host\：PyInstaller 打包的阿舍雲服務（阿舍雲管理照 host\arthur-drive-host.exe 這個位置找它）
; 這裡把整個資料夾原封不動裝進去。
;
; 裝在 %LocalAppData%\Programs\ArthurDrive、PrivilegesRequired=lowest：不需要系統管理員。
; 設定、資料庫、紀錄在 %LocalAppData%\ArthurDrive，雲端資料夾在你選的位置，都不在安裝資料夾裡：
; 更新版本（執行新的安裝檔）不會動到它們，解除安裝時才問要不要刪設定；雲端資料夾裡的檔案一律不刪。
;
; 安裝畫面是英文：Inno Setup 附的語言檔沒有繁體中文。我們自己的字（工作、捷徑、詢問）用中文。
; 安裝檔的檔名用英文：上傳到 GitHub 之類的地方時，中文檔名常被改掉或弄壞。

#define MyAppName "阿舍雲管理"
#define MyAppExeName "ArthurDriveManager.exe"
; 跟阿舍雲管理的 Autostart.cs（ValueName、BackgroundArgument）與 SingleInstance.cs（ExitArgument）一致。
#define RunValueName "ArthurDriveManager"
#define BackgroundArgument "--background"
#define ExitArgument "--exit"

#define StagedExe AddBackslash(SourcePath) + "staging\app\" + MyAppExeName
#if !FileExists(StagedExe)
  #error 找不到 staging\app\ArthurDriveManager.exe：請執行 build_installer.bat，不要直接編譯 installer.iss
#endif
; 版本號讀剛發布的阿舍雲管理（Directory.Build.props 的 Version），不另外抄一份。
#define FullVersion GetVersionNumbersString(StagedExe)
#define MyAppVersion Copy(FullVersion, 1, RPos(".", FullVersion) - 1)
; 用別的 .NET 版本暫時建置時，build_installer.bat 給 /DOutputSuffix=…：檔名看得出來不是正式版。
#ifndef OutputSuffix
  #define OutputSuffix ""
#endif

[Setup]
AppId={{B1F9FCE9-0A80-4871-80CE-B37557CBA277}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
VersionInfoVersion={#MyAppVersion}
UninstallDisplayName={#MyAppName}
UninstallDisplayIcon={app}\{#MyAppExeName}
DefaultDirName={localappdata}\Programs\ArthurDrive
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=dist
OutputBaseFilename=ArthurDrive-Setup-{#MyAppVersion}{#OutputSuffix}
SetupIconFile=AppIcon.ico
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
; 更新時，PrepareToInstall 先請舊版自己結束；萬一還沒結束，再請 Windows 關掉用到這些檔案的程式。
CloseApplications=yes
RestartApplications=no

[Tasks]
; 只在第一次安裝時問：之後以阿舍雲管理設定頁的開關為準，更新版本不會把你關掉的再打開。
Name: "autostart"; Description: "登入 Windows 時自動啟動（縮在右下角，雲端跟著上線）"; GroupDescription: "啟動方式："; Check: not IsUpgrade
Name: "desktopicon"; Description: "在桌面建立捷徑"; GroupDescription: "捷徑："; Flags: unchecked

[InstallDelete]
; 服務是 PyInstaller 打包的一整個資料夾：先刪掉舊版的，免得留下新版已經不用的檔案。
Type: filesandordirs; Name: "{app}\host"

[Files]
Source: "staging\app\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; 隨登入啟動：跟阿舍雲管理設定頁的開關寫同一個值（目前使用者的 Run 機碼），之後在 App 裡可以關。
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#RunValueName}"; ValueData: """{app}\{#MyAppExeName}"" {#BackgroundArgument}"; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "現在啟動{#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; 解除安裝前請正在執行的阿舍雲管理停掉服務、結束（最多等約 90 秒），檔案才刪得掉。
Filename: "{app}\{#MyAppExeName}"; Parameters: "{#ExitArgument}"; Flags: runhidden waituntilterminated; RunOnceId: "ExitManager"

[UninstallDelete]
Type: dirifempty; Name: "{app}"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

function IsUpgrade: Boolean;
begin
  Result := RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{B1F9FCE9-0A80-4871-80CE-B37557CBA277}_is1');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe: String;
  ResultCode: Integer;
begin
  Result := '';
  { 更新版本：先請正在執行的舊版停掉服務、結束，檔案才換得掉。沒有在執行時它馬上結束。
    等太久還沒結束也繼續：接下來 Windows 的 Restart Manager 會列出用到檔案的程式。 }
  Exe := ExpandConstant('{app}\{#MyAppExeName}');
  if FileExists(Exe) then
    Exec(Exe, '{#ExitArgument}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
end;

{ 隨登入啟動的值可能是安裝時寫的，也可能是之後在阿舍雲管理裡打開的：指到這份安裝的才刪，
  指到別的位置（例如另外一份阿舍雲管理）的不動。 }
procedure RemoveAutostartIfOurs;
var
  Command, Expected: String;
begin
  if not RegQueryStringValue(HKCU, RunKey, '{#RunValueName}', Command) then
    Exit;
  Expected := '"' + ExpandConstant('{app}\{#MyAppExeName}') + '"';
  if Pos(Lowercase(Expected), Lowercase(Trim(Command))) = 1 then
    RegDeleteValue(HKCU, RunKey, '{#RunValueName}');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Home: String;
begin
  if CurUninstallStep = usUninstall then
    RemoveAutostartIfOurs;
  if CurUninstallStep <> usPostUninstall then
    Exit;
  Home := ExpandConstant('{localappdata}\ArthurDrive');
  if not DirExists(Home) then
    Exit;
  { 安靜模式（/SILENT、/VERYSILENT）沒有人能回答：保守留著 }
  if UninstallSilent then
    Exit;
  if MsgBox('要一併刪除阿舍雲在這台電腦上的設定嗎？' + #13#10#13#10 +
            '包括設定、分享與公開連結、程式的金鑰、登入中的裝置、活動紀錄：' + #13#10 + Home + #13#10#13#10 +
            '雲端資料夾裡的檔案（包括阿舍雲的垃圾桶）不會被刪除。' + #13#10 +
            '只是要重新安裝的話請選「否」，裝回來之後設定都還在。',
            mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(Home, True, True, True);
end;
