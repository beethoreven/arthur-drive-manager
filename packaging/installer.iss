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
#define HostExeName "host\arthur-drive-host.exe"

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
; 更新時，PrepareToInstall 先請舊版自己結束，並確認執行檔寫得進去；還有別的程式開著其他檔案時，再請 Windows 關掉它們。
CloseApplications=yes
RestartApplications=no

[Tasks]
; 只在第一次安裝時問：之後以阿舍雲管理設定頁的開關為準，更新版本不會把你關掉的再打開。
Name: "autostart"; Description: "登入 Windows 時自動啟動（縮在右下角，雲端跟著上線）"; GroupDescription: "啟動方式："; Check: not IsUpgrade
Name: "desktopicon"; Description: "在桌面建立捷徑"; GroupDescription: "捷徑："; Flags: unchecked

[InstallDelete]
; 服務是 PyInstaller 打包的一整個資料夾：先刪掉舊版的，免得留下新版已經不用的檔案。
; 刪了就回不去，所以 PrepareToInstall 先確認新的執行檔放得進去，放不進去就不會走到這裡。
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

{ 阿舍雲管理是不是正在執行：看它的 mutex，名稱的算法跟 SingleInstance.cs 的 NameFor、HostHome.DefaultPath 一致。 }
function ManagerRunning: Boolean;
var
  Local: String;
begin
  Local := GetEnv('LOCALAPPDATA');
  if Local = '' then
    Local := ExpandConstant('{localappdata}');
  Result := CheckForMutexes('Local\ArthurDriveManager-' +
    Uppercase(Copy(GetSHA256OfString(Utf8Encode(AnsiUppercase(AddBackslash(Local) + 'ArthurDrive'))), 1, 16)));
end;

{ 這個執行檔的位置寫不寫得進去。防毒隔離過的檔案，原本的路徑可能一直被封住，連空的檔案都放不進去。
  已經有檔案時接在後面寫空的內容，檔案不會變；還沒有時（第一次安裝）放一個空的再拿掉。
  剛結束的程式或防毒可能還開著它，所以等一下再試，最多約 10 秒。 }
function CanWrite(Place: String): Boolean;
var
  Existed: Boolean;
  Parent, Root: String;
  Round: Integer;
begin
  Existed := FileExists(Place);
  Root := ExpandConstant('{app}');
  Parent := ExtractFileDir(Place);
  if not Existed then
    ForceDirectories(Parent);
  Result := SaveStringToFile(Place, '', True);
  Round := 0;
  while (not Result) and (Round < 20) do
  begin
    Sleep(500);
    Result := SaveStringToFile(Place, '', True);
    Round := Round + 1;
  end;
  if not Result then
    Log('Cannot write: ' + Place);
  if Existed then
    Exit;
  if Result and not DeleteFile(Place) then
  begin
    Sleep(500);
    DeleteFile(Place);
  end;
  { 只刪得掉空的資料夾 }
  while (Length(Parent) >= Length(Root)) and RemoveDir(Parent) do
    Parent := ExtractFileDir(Parent);
end;

{ 兩個執行檔裡寫不進去的那一個，都可以就是空的。Present 是 True 時看已經在那裡的能不能換掉，False 時看還沒有的能不能放。 }
function Refused(Present: Boolean): String;
var
  Place: String;
begin
  Result := '';
  Place := ExpandConstant('{app}\{#MyAppExeName}');
  if (FileExists(Place) = Present) and not CanWrite(Place) then
    Result := Place;
  if Result <> '' then
    Exit;
  Place := ExpandConstant('{app}\{#HostExeName}');
  if (FileExists(Place) = Present) and not CanWrite(Place) then
    Result := Place;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Exe, Blocked: String;
  WasRunning: Boolean;
  ResultCode: Integer;
begin
  Result := '';
  { 接下來會先刪掉舊的服務再放新的：有執行檔放不進去的話，現在就停下來，不然新的舊的都不能用。
    還沒有檔案的位置先看，這時候舊版還沒停，可以照常用。 }
  Blocked := Refused(False);
  if Blocked <> '' then
  begin
    Result := '這個檔案放不進去，可能被防毒軟體封住了：' + #13#10 + Blocked + #13#10#13#10 +
      '請先到防毒軟體的隔離區把它還原，或把安裝資料夾加進例外，再重新執行安裝檔。現在什麼都還沒換掉。';
    Exit;
  end;
  { 更新版本：先請正在執行的舊版停掉服務、結束，檔案才換得掉。沒有在執行時它馬上結束。 }
  Exe := ExpandConstant('{app}\{#MyAppExeName}');
  WasRunning := ManagerRunning;
  if FileExists(Exe) then
    Exec(Exe, '{#ExitArgument}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Blocked := Refused(True);
  if Blocked = '' then
    Exit;
  Result := '這個檔案換不掉，可能還在使用中，或被防毒軟體封住了：' + #13#10 + Blocked + #13#10#13#10 +
    '請等一下再重新執行安裝檔；還是不行的話，看看防毒軟體的隔離區，或重新開機再試。舊版的檔案都還在，什麼都還沒換掉。';
  { 舊版剛才被請走了：檔案沒動，把它叫回來，雲端才不會停著。 }
  if WasRunning and not ManagerRunning then
    if not Exec(Exe, '{#BackgroundArgument}', '', SW_SHOWNORMAL, ewNoWait, ResultCode) then
      Result := Result + #13#10#13#10 + '{#MyAppName}已經結束，而且沒辦法自動重新啟動：雲端現在是停著的，請自己打開它。';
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
