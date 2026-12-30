# 中文

## arthur-drive-manager — 阿舍雲管理（Windows App）

阿舍雲管理是裝在 host（雲端資料夾所在的那台 Windows 電腦）上的原生 App：在你登入 Windows 後把阿舍雲服務帶起來並一直看顧它，所有管理工作（程式的金鑰、清醒時段、空間上限、分享、連結、垃圾桶、備份、紀錄、設定、檢查）都在這裡做。這份文件分成兩個獨立的部分，請依需求閱讀：

- **[專案報告](#專案報告)**：為什麼做成原生 App、怎麼看顧服務、安裝檔與打包流程的設計，以及已知限制。
- **[架設 SOP](#架設-sop)**：從原始碼建置、開發時執行、跑測試、做安裝檔與安裝。

這兩部分刻意分開，不要交叉閱讀；報告是背景知識，SOP 是操作手冊。

---

## 專案報告

### 這是什麼

一個 WPF（.NET 10）寫的 Windows App。它不碰雲端資料夾的檔案、不碰服務的資料庫，所有動作都經過服務的「管理入口」：服務只聽 127.0.0.1，管理入口的權杖是阿舍雲管理每次啟動服務時才產生的隨機字串。平常它縮在右下角的通知區域；關掉視窗只是縮回去，雲端照常在線上，要停掉雲端得從右下角圖示的選單選「結束」。

頁面：總覽、檔案、分享、人員、連結、程式、清醒時段、垃圾桶、備份、紀錄、設定、檢查；第一次啟動、還沒選雲端資料夾時先顯示「選雲端資料夾」；如果是資料庫被清空、但設定資料夾裡有服務存的備份，這一頁會多一張「找到之前的設定」，可以一鍵從備份還原；這時按「開始」（不還原）會先問一次，預設是取消（細節見服務的 README）。

「連結」頁與「檔案」頁建立連結時先選誰看得到：**公開**（有連結就能看、不用登入，一定只能檢視，選了公開就沒有編輯的選項）或**不公開**（有連結、而且用任何 Google 帳號登入才能看）。不公開的可以選權限：檢視，或（只限資料夾）編輯，編輯時一定要填資料夾的上限（0.01–1000 GB，預設 1 GB），清單的「權限」欄顯示已用與上限；建好之後可以按「改權限…」改。不公開的連結按「誰打開過」看哪些 Google 帳號打開過（活動紀錄裡的 90 天）。升級到 0.3.0 時原本可以編輯的公開連結降成檢視，「權限」欄標出「升級時從編輯降成檢視」。檔案頁的「分享狀態」分三層寫：公開幾條、不公開幾條、分享給幾個人（隱私）。

分享頁一筆一行：同一個項目、同一個權限是一筆，「對象」欄寫成員的名字（照名字排、用「、」接起來，可以排序），大家共用一條網址；「看細節…」打開這一筆的成員（名字、信箱、狀態、建立時間），在裡面加人、移除人，移除最後一個人＝收回這一筆。分享的網址是那個項目本身的網址（`#item=<代號>`）：誰複製都一樣，打開時照每個人自己的權限算，所以有上層資料夾的人也打得開；項目在檔案總管改名或搬移之後網址與分享都照樣能用（紀錄頁記「分享跟著改名」「連結跟著改名」）。檔案頁的「複製網址」複製任何項目的這種網址，可以直接給看得到它的人；給還沒分享的人要用「分享…」或「建立連結…」。檔案頁「分享…」給同一個項目、同一個權限加人時加進既有那一筆。「分享…」、「新增分享…」與「看細節…」的加人都可以一次貼好幾個信箱（半形逗號分隔，對話框上有寫格式）；送出前先列出會加入的、格式不對的、重複的、已經在這一筆裡的、已經在另一個權限裡（會從檢視改成編輯或反過來）的，確認後才送出，整批成功或整批不寫。填信箱的框會從人員清單找人：打英文或數字時比信箱開頭與名字開頭（不分大小寫），打中文時一定是名字、只比名字開頭；跳出來的清單用 ↑↓ 與 Enter（或滑鼠）選，選了就把那一段換成那個人的信箱（Esc 只關清單）。打了完整的中文名字沒有選的話，送出前換成那個人的信箱；人員清單裡沒有這個名字、或有兩個人同名時，會說明是哪一段，不送出。不列擁有者，已停用的人會標出來。人員頁的「編輯…」改這個人的名字（空著＝不設）；各頁顯示人的地方（分享、人員、檔案頁的分享狀態、連結的「誰打開過」、紀錄的操作者）都顯示名字：擁有者設的名字 > Google 登入時拿到的名字 > 信箱，信箱在提示文字或細節裡。

每一頁的清單都可以點欄位標題排序，再點一次反過來，標題後面的 ▲▼ 顯示方向（`Infrastructure/GridSorting.cs`，比較的規則在 Core 的 `ListOrder.cs`，有測試）：照實際的值排（大小、時間不照顯示的文字），空值（例如「還沒連線過」）不管遞增遞減都排最後，名稱裡的數字照數值排，檔案頁的資料夾一律在前面（跟網頁同一套規則）。選的排序在阿舍雲管理開著的期間都記得：重新整理、換資料夾、切到別頁再回來都不變。紀錄頁只載入最近的一批時，排序只排已經載入的那些，頁尾有寫。檔案頁多了「類型」欄（服務照 Windows 檔案總管算好的字，例如「PDF 文件」），也可以排序。

垃圾桶頁列出經過阿舍雲刪掉、被蓋掉的，以及在檔案總管刪掉時服務從 Windows 資源回收筒複製的一份（資源回收筒裡的不動，細節見服務的 README），救回、清空都只對阿舍雲的垃圾桶；原位置已經有同名的項目時先問要不要用服務建議的新名稱（例如「報告 (救回).docx」）救回；救回會讓原本在那裡的分享或連結一起恢復時，先問要不要一起恢復（「否」＝那些分享與連結維持停用，之後要用得重新開）；救不回來（內容已經不在）就跳警告寫明原因。從備份還原之後會提示所有人都要重新登入，以及還開著的分享與連結數量，請到分享、連結頁確認。分享頁的「空間上限…」給可以編輯的分享設這個資料夾最多放多少（預設不設上限，這一筆的每個人共用），「空間」欄顯示用量與上限。紀錄頁選一筆刪除（或蓋掉了舊版本的上傳）可以按「救回這一筆刪掉的」，勾「只看檔案總管」只看你直接在檔案總管做的改動。勾「從外面來的」只看經過公開入口的操作（網頁、連結、阿舍雲端硬碟 App）；從 App 來的，操作者後面寫「（App・Android）」等。設定頁的「App 用的 Google 用戶端 ID」填 Windows／Mac 版 App 登入用的「桌面應用程式」用戶端 ID（一行一個；Android 版用網頁的 ID，不用填）。「App 的最低版本」填 1.1.0 這樣的版本號，低於它的 App 會被要求先更新才能用（留空＝不限制，網頁不受影響）；「空間與上限」的「網頁打包下載的上限」是網頁一次下載多個項目時，打包成 zip 前的合計上限。

### 系統架構

```
arthur-drive/                外層，本身不部署
├─ arthur-drive-host/        阿舍雲服務（Python）：打包成 host\arthur-drive-host.exe 放進安裝檔
├─ arthur-drive-manager/     ← 這個 repo
├─ arthur-drive-web/         網頁（GitHub Pages）
└─ arthur-drive-client/      給程式 import 的用戶端模組
```

```
阿舍雲管理（ArthurDriveManager.exe，右下角常駐）
   │ 1. 產生隨機權杖，放進環境變數 ARTHUR_DRIVE_ADMIN_TOKEN，啟動
   │    host\arthur-drive-host.exe --home <設定資料夾> serve
   │ 2. 從服務的標準輸出讀 ARTHUR_DRIVE_ADMIN_PORT=、ARTHUR_DRIVE_STATE=、
   │    ARTHUR_DRIVE_PRIVATE_PORT=、ARTHUR_DRIVE_PUBLIC_PORT=
   │ 3. 之後所有動作：http://127.0.0.1:<管理入口的埠號>/admin/v1/…，帶 Authorization: Bearer <權杖>
   ▼
阿舍雲服務（同一個 Job Object：阿舍雲管理被強制結束時服務跟著結束）
```

程式分兩個專案：`ArthurDriveManager.Core`（看顧服務的狀態機、管理入口的用戶端、資料格式、輸入檢查、資料夾上傳，不碰畫面，有單元測試）與 `ArthurDriveManager`（畫面、右下角圖示、單一實例、隨登入啟動）。

### 為什麼做成原生 App，不用 WebView 包網頁

阿舍雲管理只有 Windows 版，也不做同步資料夾，它就是一個管理主控台加上看顧服務。沒有跨平台的需要，就沒有理由把畫面寫成網頁再包進 WebView2：少了 WebView2 元件、網頁與殼互傳訊息、把權杖交給頁面這一整層，右下角圖示、Windows 通知、檔案與資料夾的選擇視窗、從檔案總管拖放、鍵盤操作都是內建的。代價是畫面要開真的 App 才看得到，所以畫面背後的邏輯都放進 Core、寫成單元測試。

WPF 沒有內建右下角圖示，照微軟文件的做法借用 Windows Forms 的 `NotifyIcon`（專案設 `UseWindowsForms`，但不全域匯入 Windows Forms 的命名空間，免得 `Application`、`MessageBox` 這些同名類別混在一起）。外觀用自己寫的樣式（`Themes/Styles.xaml`：淺灰底、白色卡片、Windows 的藍色當強調色）。

### 看顧服務：啟動、交握、當掉重啟、跟著結束

- **權杖與交握。** 每次啟動服務都產生新的權杖，用環境變數交給服務（不出現在命令列，工作管理員看不到）。服務先印管理入口的埠號，再印狀態（`running`／`setup_required`／`problem`）與另外兩個入口的埠號，每一行都立刻 flush；阿舍雲管理讀到埠號才開始呼叫。
- **設定資料夾一律用 `--home` 明講**，並清掉這台電腦上可能設著的 `ARTHUR_DRIVE_HOST_HOME`：阿舍雲管理讀 `runtime.json` 的位置跟服務寫的位置才一定相同。
- **啟動最多等 180 秒。** 裝好後第一次啟動，防毒會先掃過打包進來的檔案：這次打包出來的服務第一次冒煙測試要 7.8 秒、阿舍雲管理把服務帶起來要 18.6 秒，之後都在 2.5 秒內。不能用「本機程式應該幾秒就好」來定逾時。
- **當掉自動重啟。** 意外結束後依序等 2、5、15、30、60 秒再啟動；用完還是當掉就停下來，在總覽頁顯示服務最後印的錯誤。穩定跑超過 10 分鐘之後才當掉的，從頭算次數。
- **舊的回呼不能蓋掉新的狀態。** 每次啟動是一個新的「這一輪」；行程結束、讀到輸出、啟動逾時這些非同步的回呼，都先確認自己還是目前這一輪才動狀態。服務重啟後上一輪晚到的「已結束」不會把新的一輪標成停止。
- **跟著結束。** 服務放在阿舍雲管理的 Job Object 裡，阿舍雲管理被強制結束（工作管理員、當掉）時，Windows 會一起收掉服務，不會留下沒人看顧的服務。
- **停止的順序。** 先呼叫管理入口的 `POST /admin/v1/shutdown`（這個請求最多等 5 秒），再等服務自己收尾最多 45 秒（服務收尾時最多等維護工作 30 秒，可能正在掃用量），還沒結束才強制結束整個行程樹（再等 10 秒）。登出或關機時 Windows 不會等太久，只給服務 3 秒。
- **已經有另一個服務在執行**（例如你在終端機裡手動 `serve`，服務回結束代碼 3）：顯示「另一個阿舍雲服務已經在執行」，可以用那個服務的 `runtime.json` 請它停下來，改由阿舍雲管理執行。

### 管理入口：每次啟動才產生的權杖

管理入口只聽 127.0.0.1、埠號由系統挑（每次不同），權杖每次啟動才產生。另外檢查 Host 標頭，並拒絕帶 `Origin` 的請求：阿舍雲管理發的請求沒有 `Origin`，有的就是瀏覽器裡的網頁在打本機，這是 Syncthing 的本機管理介面用的同一套防法。阿舍雲管理自己不需要 Google 登入。

### 檔案頁：經過服務，分享與垃圾桶才會跟著動

檔案就在這台電腦上，所以不需要上傳下載的介面：開檔用預設程式，大量整理就「在檔案總管開啟」。改名、移動、刪除、建資料夾則經過服務做，被刪掉的進阿舍雲的垃圾桶，指到它的分享與連結也會跟著更新。從檔案總管拖檔案或資料夾進來時，先算總大小、對照空間上限，同名的項目跳過並列出來，不會默默蓋掉。每一頁載入資料時，只採用最後一次要求的回應：快速切換資料夾時，慢的回應不會蓋掉後來打開的位置。

雲端資料夾裡的檔案可能是別人放的（被分享的人、可以編輯的連結）。所以打開就會執行、是捷徑、或帶得了腳本的檔案（`.exe`、`.bat`、`.ps1`、`.lnk`、`.url`、`.html` 這類）按「開啟」時不直接打開，改成在檔案總管裡選好它，讓你確認是自己放的再從那裡打開。哪些算是由服務判斷（檔案清單的 `risky`，跟它擋別人上傳的是同一份清單），這裡不另外寫一份，兩邊不會對不上。

其他幾個會先問的地方：新增程式時，它的資料夾裡已經有東西（例如刪掉的程式留下的檔案，新的程式全部讀得到）或跟別的程式的資料夾重疊；重新啟用因為項目不見了、被換掉而停用的連結（會指到那個位置上現在的項目，預設按鈕是取消）；人員頁的「重設 Google 帳號」（同一個地址第一次登入時記下的 Google 帳號，換了就登入不了，確定是本人才重設）。連結的網址在別台電腦還原備份後解不開時，「複製連結」不能按，滑鼠移上去有說明。

### 備份頁：設定交給服務，畫面只在備份中才更新

- 「備份」頁設定雲端資料夾的備份：開關、備份位置（可以按「選擇…」挑資料夾）、週期（小時）。預設關閉，開啟時一定要有備份位置；不存在的位置由服務建立（上一層要在）。規則（只複製改過的、刪掉的不跟著刪、改過的直接覆蓋）都在服務裡，見服務 README 的「雲端資料夾的備份」。
- 「現在」那一格寫狀態（沒開啟、有改過的檔案等下一輪、沒有要備份的、備份中與進度）、下一輪的時間與上一輪的結果；「立即備份」不等週期馬上比對一輪；上一輪複製失敗的檔案另外列出來（最多 50 個）。備份位置跟雲端資料夾在同一個磁碟代號上時提醒換一顆硬碟。
- 阿舍雲管理平常不定時向服務要資料；這一頁只在備份正在跑、而且這一頁開著時，每 3 秒要一次進度，備份結束或離開這一頁就停。

### 單一實例、隨登入啟動、`--exit`

- 同一個設定資料夾只開一個阿舍雲管理（命名的 mutex，名稱帶著設定資料夾路徑的雜湊，開發用的設定資料夾跟正式的互不干擾）。第二次打開時請已經在執行的那一個把視窗叫出來，自己結束。
- 隨登入啟動寫在目前使用者的 Run 機碼（`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值 `ArthurDriveManager`＝`"<exe>" --background`），設定頁可以開關。`--background` 不開視窗，只把服務帶起來、縮在右下角。這跟 SyncTrayzor 的做法相同：右下角的 App 隨登入啟動並看顧背景程式，不必裝成系統服務、不需要系統管理員。
- `--exit`：請正在執行的阿舍雲管理停掉服務並結束，等到它真的結束（最多 90 秒）。結束代碼 0 是沒有在執行或已經結束，1 是等太久。安裝檔在更新與解除安裝前呼叫它，檔案才換得掉、刪得掉。

### 沒預期到的錯誤記進 manager.log

各頁呼叫服務時預期得到的錯誤（服務拒絕、連不上、檔案打不開）都會用對話框說明原因。沒預期到的錯誤則記進設定資料夾的 `logs\manager.log`（超過 1 MB 改名成 `manager.log.old`）：畫面上的錯誤當成「剛才那個動作沒完成」，跳出對話框說明紀錄的位置，阿舍雲管理繼續執行，雲端照常在線上（同一個錯誤連續發生時，對話框 30 秒內只跳一次）；背景執行緒上的錯誤接不住，阿舍雲管理會結束，但會先留下原因。沒有這一層時，一個沒接住的錯誤會讓整個 App 連同雲端一起消失，什麼都沒留下。

### 安裝檔：不需要系統管理員

用 Inno Setup 做，裝在 `%LocalAppData%\Programs\ArthurDrive`（`PrivilegesRequired=lowest`）。

- 安裝資料夾裡是 `dotnet publish` 出來的阿舍雲管理（自帶 .NET 執行環境，裝的電腦不用另外裝 .NET）與 `host\` 底下 PyInstaller 打包的服務。設定、資料庫、紀錄在 `%LocalAppData%\ArthurDrive`，雲端資料夾在你選的位置，都不在安裝資料夾裡：更新版本不會動到它們。
- 「登入 Windows 時自動啟動」只在第一次安裝時問。之後以設定頁的開關為準，更新版本不會把你關掉的再打開。
- 更新與解除安裝前，先用 `--exit` 請正在執行的舊版停掉服務並結束；還有別的程式開著安裝資料夾裡的檔案時，再請 Windows 的 Restart Manager 關掉它們。更新時先刪掉舊的 `host\` 資料夾，不留下新版已經不用的檔案。
- 刪掉舊檔之前，先確認 `ArthurDriveManager.exe` 與 `host\arthur-drive-host.exe` 都寫得進去。有一個不行（還在使用中，或被防毒軟體封住）就停下來說明原因，舊版的檔案原封不動；舊版原本在執行的話會重新啟動它，雲端不會停著。
- 解除安裝時刪掉隨登入啟動的值（只刪指到這份安裝的），再問要不要一併刪除設定（預設「否」，安靜模式一律保留）。雲端資料夾裡的檔案（包括阿舍雲的垃圾桶）一律不刪。
- 安裝畫面是英文：Inno Setup 附的語言檔沒有繁體中文。我們自己的字（工作、捷徑、詢問）是中文。安裝檔的檔名用英文（`ArthurDrive-Setup-<版本>.exe`），上傳到別的地方時中文檔名常被改掉。

### 打包流程：每一步都真的重建，最後真的啟動一次

`packaging\build_installer.bat` 一次做完四步，每一步都真的重建，不用「已經有就跳過」：打包腳本不能拿舊的東西包成檔名看起來很新的安裝檔。

1. `dotnet publish`（Release、win-x64、自帶執行環境）到 `packaging\staging\app`。
2. 服務：先照 `requirements-build.txt` 同步服務的 venv（PyInstaller 打包的是 venv 裡裝的版本，不是 requirements 檔寫的版本），再用 PyInstaller 重新打包（每次先清掉 `build\`、`dist\`；防毒偶爾會在打包途中搶住剛寫好的檔案，失敗時整個重來，最多 3 次），跑服務自己的冒煙測試，複製到 `staging\app\host`。
3. 實際啟動組好的 App 一次（`smoke_test_manager.py`）：用暫存的 `LOCALAPPDATA` 執行 `ArthurDriveManager.exe --background`，等它把服務帶起來（出現 `runtime.json`、狀態是 `setup_required`），再用 `--exit` 請它結束，確認服務也收尾了。建置成功不代表程式起得來（例如自帶的執行環境少了檔案、找不到 `host\` 裡的服務），這一步花幾秒就能分辨。暫存的設定資料夾不會碰到這台電腦上真的設定，也不會跟正在執行的阿舍雲管理衝突。
4. Inno Setup 把 `staging\app` 包成 `packaging\dist\ArthurDrive-Setup-<版本>.exe`。版本號讀剛發布的 exe（`Directory.Build.props` 的 `Version`），不另外抄一份。

批次檔只用 ASCII、每個檢查都寫成單行的 `if … goto`：cmd.exe 用主控台的字碼頁讀批次檔，非 ASCII 的字不可靠；多行的括號區塊也容易出錯。路徑先用 `%%~f` 正規化，沒正規化的 `..\..` 曾讓 `if exist` 默默判斷錯。批次檔一定要 CRLF（只有 LF 時 cmd.exe 的 `goto` 可能找不到標籤），`.gitattributes` 寫死了 `*.bat text eol=crlf`。

### 目標框架：正式版是 .NET 10

.NET 8 在 2026-11-10 停止支援、不再有安全性更新，.NET 10 支援到 2028-11，所以正式版用 .NET 10。三個專案的目標框架都來自 `Directory.Build.props` 的 `ManagerTargetFramework`（預設 `net10.0-windows`）。

只有 .NET 8 SDK 的電腦可以暫時從命令列給 `-p:ManagerTargetFramework=net8.0-windows` 建置與跑測試；做安裝檔時對應的是環境變數 `MANAGER_TARGET_FRAMEWORK`，檔名會多出 `-<框架>-test`（例如 `ArthurDrive-Setup-0.1.0-net8.0-windows-test.exe`），只能拿來試安裝流程，不要拿去給人裝。裝好 .NET 10 SDK 之後就不需要這個參數。

### 圖示

`packaging\make_icon.ps1` 依一張手繪線稿描下來的座標，每個尺寸（16–256）各畫一次、線條粗細各自調整，產生 `AppIcon.ico`；不是把大圖縮小，細線縮到 16 像素會糊成一團，所以 32 像素以下只留主要的輪廓。加 `-WebDir` 另外輸出網頁用的 favicon。服務的執行檔用同一個圖示（服務 repo 裡放一份一樣的副本）。

### 參考的他人經驗

| 出處 | 他們遇到／學到的 | 這裡怎麼用 |
|---|---|---|
| [SyncTrayzor](https://github.com/canton7/SyncTrayzor) 與它的[論壇討論](https://forum.syncthing.net/t/synctrayzor-windows-host-for-syncthing-installer-auto-start-built-in-browser-tray-icon-folder-watcher-and-more/2011)、[Syncthing 自動啟動文件](https://docs.syncthing.net/users/autostart) | 右下角的 App 啟動並看顧背景程式，隨登入啟動就不必裝成系統服務；作者說改成服務要多做很多；用工作排程器開機啟動的人回報過升級後起不來 | 同樣的啟動方式：Run 機碼＋`--background`，阿舍雲管理看顧服務 |
| Syncthing 的 [REST API](https://docs.syncthing.net/dev/rest.html) 與 [FAQ](https://docs.syncthing.net/users/faq.html) | 本機的管理介面也要金鑰，並檢查 Host 標頭，擋掉惡意網頁借瀏覽器打本機 | 管理入口：每次啟動才產生的權杖、檢查 Host、拒絕帶 Origin 的請求 |
| 微軟文件：[通知區域圖示](https://learn.microsoft.com/en-us/previous-versions/dotnet/netframework-3.0/aa972170(v=vs.85))、[WPF 在 .NET 10 的變更](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100) | WPF 沒有內建右下角圖示，官方做法是借用 Windows Forms 的 `NotifyIcon` | 右下角圖示照官方做法 |
| [微軟：.NET 8 與 9 停止支援](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/) | 2026-11-10 起不再有安全性更新，建議升到支援至 2028-11 的 .NET 10 | 正式版用 .NET 10 |

### 檔案結構

```
arthur-drive-manager/
├─ Directory.Build.props        版本、產品名稱、目標框架（ManagerTargetFramework）
├─ .gitattributes               *.bat 一律 CRLF
├─ src/
│  ├─ ArthurDriveManager.Core/  不碰畫面的邏輯
│  │  ├─ HostServiceManager.cs  看顧服務的狀態機（啟動、交握、重啟、停止）
│  │  ├─ HostProcess.cs         找服務的執行檔、啟動行程、讀輸出
│  │  ├─ ProcessJobObject.cs    Job Object：阿舍雲管理結束時服務跟著結束
│  │  ├─ AdminClient.cs、AdminModels.cs  管理入口的用戶端與資料格式
│  │  ├─ HostHome.cs            設定資料夾與 runtime.json
│  │  ├─ FolderUpload.cs        從檔案總管拖進來的檔案與資料夾
│  │  ├─ Autostart.cs           隨登入啟動（Run 機碼）
│  │  └─ Display.cs、Formatting.cs、Inputs.cs  顯示文字、大小與時間格式、輸入檢查
│  └─ ArthurDriveManager/       畫面
│     ├─ App.xaml(.cs)          啟動、單一實例、右下角、結束、沒預期到的錯誤
│     ├─ MainWindow.xaml(.cs)   左邊的頁面清單
│     ├─ Pages/                 各頁（總覽、檔案、分享、人員、連結、程式、清醒時段、垃圾桶、備份、紀錄、設定、檢查、選雲端資料夾）
│     ├─ Dialogs/               輸入、金鑰、分享、連結的對話框
│     ├─ Infrastructure/        右下角圖示、單一實例、錯誤紀錄、共用的畫面工具
│     └─ Themes/Styles.xaml     外觀
├─ tests/ArthurDriveManager.Core.Tests/  單元測試（MSTest），含一個接真的服務的測試
└─ packaging/
   ├─ build_installer.bat       做安裝檔（四步）
   ├─ smoke_test_manager.py     打包好的 App 的冒煙測試
   ├─ installer.iss             Inno Setup 的設定
   ├─ make_icon.ps1、AppIcon.ico  圖示
   ├─ staging/、dist/           建置過程與產出的安裝檔（不進版控）
```

### 已知限制

- 安裝檔的安裝、更新、解除安裝流程（隨登入啟動的值、解除安裝時的詢問）還沒在真的使用情境下走過一次。
- 隨登入啟動代表登入 Windows 之前雲端不在線上（例如 Windows 更新重開機後沒人登入）。
- 背景執行緒上沒接住的錯誤會讓阿舍雲管理結束（服務跟著結束），只能留下紀錄。
- 安裝畫面是英文。
- 做安裝檔時，第 3 步的冒煙測試會讓右下角短暫出現阿舍雲的圖示。

---

# 架設 SOP / Setup Guide

## Part A. 環境需求

- Windows 10 或 11（64 位元）。
- [.NET 10 SDK](https://dotnet.microsoft.com/download)：`winget install Microsoft.DotNet.SDK.10`（會跳系統管理員的同意視窗）。SDK 是建置用的；用安裝檔裝好的阿舍雲管理自帶執行環境，執行的電腦不用裝。
- 做安裝檔另外需要：
  - [Inno Setup 6](https://jrsoftware.org/isinfo.php)：`winget install --id JRSoftware.InnoSetup`。
  - 服務的原始碼放在這個 repo 旁邊（`..\arthur-drive-host`），並照它的 README 建好 `.venv`（Python 3.12）。

## Part B. 建置與執行（開發）

### 1. 建置

在這個 repo 的資料夾裡：

```powershell
dotnet build src\ArthurDriveManager\ArthurDriveManager.csproj
```

只有 .NET 8 SDK 時，暫時加 `-p:ManagerTargetFramework=net8.0-windows`（三個專案一起換）。

### 2. 開發時執行

Debug 版可以用兩個環境變數，把設定資料夾與服務換成開發用的（Release 版不讀它們，用安裝檔裝的版本不會被這台電腦上的環境變數影響）：

```powershell
$env:ARTHUR_DRIVE_MANAGER_DEV_HOME = "$env:TEMP\arthur-drive-dev"          # 開發用的設定資料夾
$env:ARTHUR_DRIVE_HOST_DEV_DIR = "<服務的原始碼資料夾>"                      # 用它的 .venv 執行服務
src\ArthurDriveManager\bin\Debug\net10.0-windows\ArthurDriveManager.exe
```

不設 `ARTHUR_DRIVE_MANAGER_DEV_HOME` 的話，用的是真的設定資料夾 `%LocalAppData%\ArthurDrive`。開發時不要這樣做：會動到正在用的雲端設定。

### 3. 跑測試

```powershell
dotnet test tests\ArthurDriveManager.Core.Tests
```

其中「每個管理入口的呼叫都對真的服務跑一次」的測試，要設 `ARTHUR_DRIVE_LIVE_HOST_DIR`（服務的原始碼資料夾，需要它的 `.venv`）才會跑，沒設時標成略過：

```powershell
$env:ARTHUR_DRIVE_LIVE_HOST_DIR = "<服務的原始碼資料夾>"
dotnet test tests\ArthurDriveManager.Core.Tests
```

它用臨時的設定資料夾與雲端資料夾啟動服務，不會碰到真的設定。

## Part C. 做安裝檔與安裝

### 1. 做安裝檔

```powershell
packaging\build_installer.bat
```

做完的安裝檔在 `packaging\dist\ArthurDrive-Setup-<版本>.exe`。四個步驟與每一步失敗時的說明見[打包流程](#打包流程每一步都真的重建最後真的啟動一次)。可用的環境變數：

| 變數 | 必填 | 說明 |
|---|---|---|
| `HOST_REPO` | 否 | 服務的原始碼資料夾，預設是這個 repo 旁邊的 `arthur-drive-host` |
| `MANAGER_TARGET_FRAMEWORK` | 否 | 用別的目標框架建置，例如沒有 .NET 10 SDK 時的 `net8.0-windows`。檔名會多出 `-<框架>-test`，只用來試安裝流程 |

PyInstaller 連續失敗 3 次、而且錯誤是檔案打不開時，通常是防毒在掃剛寫好的檔案：把服務的資料夾加進防毒的例外再重跑。

### 2. 安裝

執行安裝檔，照畫面按下一步。不需要系統管理員。最後一頁勾著「現在啟動阿舍雲管理」：第一次啟動會先請你選雲端資料夾。

- 程式的位置：`%LocalAppData%\Programs\ArthurDrive\ArthurDriveManager.exe`，服務在同一個資料夾的 `host\arthur-drive-host.exe`。防毒擋下它們時，把這兩個檔案加進例外。
- 更新：直接執行新版的安裝檔。它會先請正在執行的阿舍雲管理停掉雲端並結束，裝好後再啟動；設定都還在。
- 解除安裝：Windows 的「設定 → 應用程式」裡找「阿舍雲管理」。會問要不要一併刪除設定；只是要重新安裝的話選「否」。雲端資料夾裡的檔案不會被刪除。

## Part D. 環境變數總覽

| 變數 | 誰讀 | 說明 |
|---|---|---|
| `ARTHUR_DRIVE_MANAGER_DEV_HOME` | Debug 版的阿舍雲管理 | 開發用的設定資料夾 |
| `ARTHUR_DRIVE_HOST_DEV_DIR` | Debug 版的阿舍雲管理 | 服務的原始碼資料夾，用它的 `.venv` 執行服務 |
| `ARTHUR_DRIVE_LIVE_HOST_DIR` | 測試 | 設了才跑接真的服務的那個測試 |
| `HOST_REPO`、`MANAGER_TARGET_FRAMEWORK` | `build_installer.bat` | 見 Part C |
| `ARTHUR_DRIVE_ADMIN_TOKEN` | 服務 | 阿舍雲管理每次啟動服務時自己設，不用手動設定 |

## Part E. 重畫圖示

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1 -PreviewPath preview.png
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1 -WebDir ..\arthur-drive-web\img
```

第一行產生 `packaging\AppIcon.ico`；第二行另外輸出每個尺寸的預覽圖；第三行另外輸出網頁用的 favicon。改了圖示之後，把 `AppIcon.ico` 複製一份到服務的 `packaging\arthur-drive-host.ico`。

---

# English

## arthur-drive-manager — The arthur-drive Manager (Windows App)

The arthur-drive manager is a native app installed on the host (the Windows PC that holds the cloud folder). After you sign in to Windows it starts the arthur-drive service and keeps watching it, and all management work (program keys, the awake schedule, the storage quota, shares, links, the trash, the activity log, settings, checks) happens here. This document has two independent parts; read whichever you need:

- **[Project Report](#project-report)**: why it is a native app, how it supervises the service, how the installer and the packaging pipeline are designed, and the known limitations.
- **[Setup Guide](#setup-guide)**: building from source, running during development, running the tests, building the installer and installing it.

The two parts are deliberately separate; don't read them interleaved. The report is background knowledge; the guide is an operating manual.

---

## Project Report

### What This Is

A Windows app written in WPF (.NET 10). It never touches the files in the cloud folder or the service's database: everything goes through the service's admin entrance. The service listens on 127.0.0.1 only, and the admin entrance's token is a random string the manager generates every time it starts the service. Normally the manager sits in the notification area; closing the window only hides it there and the cloud stays online. To take the cloud offline, choose "結束" (Exit) from the tray icon's menu.

Pages: Overview, Files, Shares, People, Links, Programs, Awake schedule, Trash, Backup, Activity log, Settings, Checks; on the first start, before a cloud folder is chosen, a "choose the cloud folder" page comes first; if the database was wiped but the settings folder holds backups saved by the service, that page also shows 「找到之前的設定」 (previous settings found) with a one-click restore from backup; pressing Start (not restoring) then asks first, with Cancel as the default (details in the service's README).

When creating a link on the "連結" (Links) or "檔案" (Files) page you first choose who can see it: **public** (anyone with the link, no sign-in, always view-only; choosing public removes the edit option) or **unlisted** (the link plus a sign-in with any Google account). An unlisted link can be view or (folders only) edit, which requires a folder limit (0.01–1000 GB, 1 GB by default); the "權限" (Permission) column shows usage and the limit, and "改權限…" (change permission) changes it later. For an unlisted link, "誰打開過" (who opened it) lists the Google accounts that opened it (the 90 days kept in the activity log). Editable public links were turned into view-only links when upgrading to 0.3.0, and the Permission column marks them. The Files page's "分享狀態" (sharing) column shows three levels: how many public links, unlisted links, and people it is shared with (private).

The Shares page shows one row per share: shares of the same item with the same role are one share, the "對象" (people) column lists the members' names (sorted by name, joined with "、", sortable), and they all use one address; "看細節…" (details) opens the share's members (name, email, status, created) where people can be added and removed, and removing the last person revokes the share. A share's address is the item's own address (`#item=<code>`): the same whoever copies it and judged by each person's own access, so someone with a parent folder can open it too; after the item is renamed or moved in File Explorer the address and the share keep working (the log records "分享跟著改名"/"連結跟著改名", share/link followed the rename). The Files page's "複製網址" (Copy address) copies this address for any item, to give to people who can already see it; for someone it isn't shared with yet, use "分享…" or "建立連結…". Adding someone from the Files page's "分享…" with the same item and role adds them to the existing share. "分享…", "新增分享…" and the details dialog's add can take several addresses at once (separated by half-width commas; the dialog states the format); before sending, it lists who will be added, malformed addresses, duplicates, people already in the share, and people in the other role (who will change from view to edit or back), and only sends after you confirm; the batch is written entirely or not at all. The address box looks people up in the People list: letters or digits match the start of the email or of a name (ignoring case), and Chinese text is always a name and matches only the start of a name; pick from the list with ↑↓ and Enter (or the mouse), which replaces that part with the person's email (Esc only closes the list). A full Chinese name typed without picking is replaced with that person's email before sending; if no one has that name, or two people share it, the dialog says which part and doesn't send. The owner isn't listed, and disabled people are marked. The People page's "編輯…" (edit) changes a person's name (empty = none); everywhere a person is shown (shares, people, the Files page's sharing column, a link's visitors, the log's actor) shows the name: the owner's name > the name Google gave at sign-in > the email, with the email in the tooltip or details.

Every list can be sorted by clicking a column header, and clicking again reverses it, with ▲▼ after the header showing the direction (`Infrastructure/GridSorting.cs`; the comparison rules are in Core's `ListOrder.cs`, with tests): actual values are compared (sizes and times, not the displayed text), empty values (such as "never connected") stay last in both directions, numbers inside names compare by value, and folders always come first on the Files page (the same rules as the web app). The chosen order is remembered while the manager is open: refreshing, changing folders and switching pages keep it. When the log page has only loaded the latest batch, sorting covers only what is loaded, and the footer says so. The Files page has a new "類型" (Type) column (the word the service works out the way File Explorer does, such as "PDF 文件"), which can be sorted too.

The trash page lists what was deleted or overwritten through arthur-drive, plus the copy the service takes from the Windows Recycle Bin when something is deleted in File Explorer (the Recycle Bin itself is left alone; details in the service's README); restoring and emptying only act on arthur-drive's trash. When an item with the same name already sits at the original location it asks whether to restore under the service's suggested name (such as "報告 (救回).docx"), when restoring would bring back shares or links that pointed there, it first asks whether to bring them back too ("No" keeps them disabled; reopen them later if needed); and when an item can't be restored (its content is gone) it warns with the reason. After restoring from a backup it tells you that everyone has to sign in again and how many shares and links are open, so you can review them on the Shares and Links pages. On the Shares page, "空間上限…" (space limit) sets how much an editable share's folder may hold (no limit by default; shared by everyone in that share), and the "空間" (space) column shows usage and limit. On the log page, choosing a delete (or an upload that overwrote an older version) enables "救回這一筆刪掉的" (restore what this deleted), and "只看檔案總管" (File Explorer only) shows just the changes you made directly in File Explorer. "從外面來的" (from outside) shows only actions that came through the public entrance (the web page, links and the Arthur Drive app); for app actions the actor is followed by 「（App・Android）」 and so on. On the Settings page, "App 用的 Google 用戶端 ID" (Google client IDs for apps) takes the "Desktop app" client ID that the Windows/Mac app signs in with (one per line; the Android app uses the web client ID and needs nothing here). "App 的最低版本" (minimum app version) takes a version such as 1.1.0: older apps must update before they can be used (empty means no limit; the web page is not affected). Under "空間與上限" (space and limits), "網頁打包下載的上限" caps the total size, before compression, of what the web page packs into one zip when several items are downloaded at once.

### System Architecture

```
arthur-drive/                outer folder, not deployed itself
├─ arthur-drive-host/        the arthur-drive service (Python): packaged as host\arthur-drive-host.exe inside the installer
├─ arthur-drive-manager/     ← this repo
├─ arthur-drive-web/         the web app (GitHub Pages)
└─ arthur-drive-client/      the client module programs import
```

```
arthur-drive manager (ArthurDriveManager.exe, lives in the notification area)
   │ 1. generates a random token, puts it in the ARTHUR_DRIVE_ADMIN_TOKEN environment variable, starts
   │    host\arthur-drive-host.exe --home <settings folder> serve
   │ 2. reads ARTHUR_DRIVE_ADMIN_PORT=, ARTHUR_DRIVE_STATE=,
   │    ARTHUR_DRIVE_PRIVATE_PORT=, ARTHUR_DRIVE_PUBLIC_PORT= from the service's standard output
   │ 3. every action afterwards: http://127.0.0.1:<admin port>/admin/v1/…, with Authorization: Bearer <token>
   ▼
arthur-drive service (in the same Job Object: if the manager is killed, the service goes with it)
```

The code is split into two projects: `ArthurDriveManager.Core` (the supervision state machine, the admin entrance client, data formats, input checks, folder uploads; no UI, unit tested) and `ArthurDriveManager` (the UI, the tray icon, the single instance, starting at sign-in).

### Why a native app instead of a web page in a WebView

The manager exists only for Windows and does no folder syncing; it is a management console plus a supervisor. With no cross-platform need there is no reason to write the UI as a web page and wrap it in WebView2. A whole layer disappears (the WebView2 component, messaging between the page and the shell, handing the token to a page), and the tray icon, Windows notifications, file and folder pickers, drag and drop from Explorer and keyboard navigation are all built in. The price is that the UI can only be seen by running the real app, so the logic behind the screens lives in Core and is covered by unit tests.

WPF has no built-in tray icon; following Microsoft's documentation it borrows Windows Forms' `NotifyIcon` (the project sets `UseWindowsForms` but does not import the Windows Forms namespaces globally, so same-named classes such as `Application` and `MessageBox` don't get mixed up). The look comes from our own styles (`Themes/Styles.xaml`: a light gray background, white cards, the Windows blue as the accent).

### Supervising the service: start, handshake, restart on crash, die together

- **Token and handshake.** Every start of the service gets a new token, passed in an environment variable (not on the command line, so Task Manager doesn't show it). The service prints the admin port first, then its state (`running` / `setup_required` / `problem`) and the other two entrances' ports, flushing each line; the manager starts calling only after it has the port.
- **The settings folder is always given explicitly with `--home`**, and any `ARTHUR_DRIVE_HOST_HOME` set on the machine is cleared, so the place the manager reads `runtime.json` from is always the place the service writes it.
- **Start-up may take up to 180 seconds.** On the first start after installation, antivirus scans the packaged files first: the first smoke test of this build's service took 7.8 s and the manager took 18.6 s to bring up the service, both under 2.5 s afterwards. A timeout cannot be based on "a local program should take a few seconds".
- **Automatic restart after a crash.** After an unexpected exit it waits 2, 5, 15, 30, then 60 seconds before each restart; if it still crashes after that, it stops and shows the service's last error output on the Overview page. A crash after more than 10 minutes of stable running starts the count over.
- **Old callbacks cannot overwrite new state.** Every start is a new "run"; asynchronous callbacks (process exit, output lines, start-up timeout) first check that they still belong to the current run before changing anything. A late "exited" from the previous run cannot mark a freshly restarted service as stopped.
- **Dying together.** The service runs in the manager's Job Object; if the manager is killed (Task Manager, a crash), Windows terminates the service too, so no unsupervised service is left behind.
- **Stop sequence.** First `POST /admin/v1/shutdown` on the admin entrance (the request itself gets 5 seconds), then up to 45 seconds for the service to finish on its own (while shutting down the service waits up to 30 seconds for maintenance, which may be counting usage), and only then the whole process tree is killed (another 10 seconds). At sign-out or shutdown Windows does not wait long, so the service gets 3 seconds.
- **Another service is already running** (for example you ran `serve` by hand in a terminal, and the service exits with code 3): the manager says so and can use that service's `runtime.json` to ask it to stop, then run the service itself.

### The admin entrance: a token made fresh at every start

The admin entrance listens on 127.0.0.1 only, on a port the system picks (different every time), and the token is generated at every start. It also checks the Host header and refuses any request carrying `Origin`: the manager's requests have no `Origin`, so one that has it is a web page in a browser calling the local machine. This is the same defense Syncthing uses for its local admin interface. The manager itself needs no Google sign-in.

### The Files page: going through the service keeps shares and the trash in step

The files are on this very PC, so there is no upload or download UI: files open in their default program, and bulk reorganizing is "Open in Explorer". Renaming, moving, deleting and creating folders go through the service, so deleted items land in the arthur-drive trash and the shares and links pointing at them are updated. Files or folders dragged in from Explorer are measured first and checked against the quota; items whose names are already taken are skipped and listed, never silently overwritten. Every page uses only the response to its latest request, so a slow response cannot replace a folder you opened after it.

Files in the cloud folder may have been put there by others (people you share with, editable links). So for files that run when opened, are shortcuts, or can carry scripts (`.exe`, `.bat`, `.ps1`, `.lnk`, `.url`, `.html` and the like), "Open" doesn't open them but selects them in File Explorer, so you can make sure you put them there yourself before opening them from there. The service decides which ones (`risky` in the file list, based on the same list it uses to refuse others' uploads); there is no second list here that could drift apart.

Other places that ask first: adding a program whose folder already has items (for example files left by a deleted program, which the new one could all read) or overlaps another program's folder; re-enabling a link that was disabled because its item went missing or was replaced (it will point at whatever is at that location now; Cancel is the default); 「重設 Google 帳號」 (reset Google account) on the People page (the Google account recorded at an address's first sign-in; a different account cannot sign in, so reset only when sure it is the same person). When a link's address cannot be decrypted after restoring a backup on another PC, 「複製連結」 (copy link) is disabled, with an explanation on hover.

### The Backup page: the service does the work, the page only refreshes while a backup runs

- The Backup page sets up the cloud folder backup: on/off, the backup location ("選擇…" picks a folder) and the interval (hours). It is off by default, and turning it on requires a location; a missing location is created by the service (its parent must exist). The rules (copy only changed files, keep deleted ones, overwrite changed ones) live in the service; see "Cloud folder backup" in the service's README.
- The "現在" (now) card shows the state (off, changes waiting for the next round, nothing to back up, backing up with progress), the next round's time and the last round's result; "立即備份" (back up now) compares one round right away; files that failed to copy in the last round are listed separately (at most 50). When the location is on the same drive letter as the cloud folder, the page suggests another disk.
- The manager normally never polls the service; this page asks for progress every 3 seconds only while a backup is running and the page is open, and stops when the backup ends or the page is left.

### Single instance, starting at sign-in, `--exit`

- Only one manager runs per settings folder (a named mutex whose name contains a hash of the settings folder path, so a development settings folder never collides with the real one). Opening it a second time asks the running one to show its window and exits.
- Starting at sign-in is a value in the current user's Run key (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `ArthurDriveManager` = `"<exe>" --background`), switchable on the Settings page. `--background` opens no window; it only brings up the service and stays in the notification area. This is SyncTrayzor's approach: a tray app that starts at sign-in and supervises a background program, with no Windows service and no administrator rights.
- `--exit`: asks the running manager to stop the service and exit, and waits until it really has (up to 90 seconds). Exit code 0 means it was not running or has exited; 1 means it took too long. The installer calls it before upgrading and uninstalling so the files can be replaced or deleted.

### Unexpected errors go to manager.log

Expected errors from calling the service (the service refused, could not connect, a file could not be opened) are explained in a dialog on every page. Unexpected ones are written to `logs\manager.log` in the settings folder (renamed to `manager.log.old` past 1 MB). An error on the UI thread is treated as "the last action did not complete": a dialog says where the log is, and the manager keeps running with the cloud online (if the same error repeats, the dialog appears at most once every 30 seconds). An error on a background thread cannot be caught and the manager exits, but the reason is written first. Without this layer, one uncaught error would make the whole app, and the cloud with it, disappear without a trace.

### The installer: no administrator needed

Built with Inno Setup and installed in `%LocalAppData%\Programs\ArthurDrive` (`PrivilegesRequired=lowest`).

- The install folder holds the manager from `dotnet publish` (with its own .NET runtime, so the PC needs no separate .NET install) and the PyInstaller-packaged service under `host\`. Settings, the database and logs are in `%LocalAppData%\ArthurDrive`, and the cloud folder is wherever you chose, all outside the install folder: upgrades never touch them.
- "Start when I sign in to Windows" is asked only on the first install. After that the switch on the Settings page decides; an upgrade never turns it back on.
- Before an upgrade or uninstall, `--exit` asks the running old version to stop the service and exit; if other programs still have files in the install folder open, Windows' Restart Manager is asked to close them. An upgrade deletes the old `host\` folder first so files the new version no longer uses don't linger.
- Before deleting anything, the installer checks that both `ArthurDriveManager.exe` and `host\arthur-drive-host.exe` can be written. If one cannot (still in use, or blocked by antivirus), it stops and says why, leaving the old version untouched; if the old version was running, it is started again so the cloud does not stay down.
- Uninstalling removes the start-at-sign-in value (only if it points at this installation), then asks whether to delete the settings too (default "No"; silent mode always keeps them). The files in the cloud folder, the arthur-drive trash included, are never deleted.
- The installer screens are in English because Inno Setup ships no Traditional Chinese language file; our own text (tasks, shortcuts, questions) is Chinese. The installer's file name is English (`ArthurDrive-Setup-<version>.exe`), since Chinese file names often get mangled when uploaded elsewhere.

### The packaging pipeline: every step really rebuilds, and the result is really started once

`packaging\build_installer.bat` does four steps in one go, and every step really rebuilds, never "skip if already there": a packaging script must not wrap old output in a fresh-looking installer.

1. `dotnet publish` (Release, win-x64, self-contained) into `packaging\staging\app`.
2. The service: sync the service's venv to `requirements-build.txt` first (PyInstaller bundles the versions installed in the venv, not the ones in the requirements files), rebuild it with PyInstaller (clearing `build\` and `dist\` every time; antivirus occasionally grabs a freshly written file mid-build, so a failed build is retried from scratch up to 3 times), run the service's own smoke test, and copy it into `staging\app\host`.
3. Start the assembled app once (`smoke_test_manager.py`): with a temporary `LOCALAPPDATA` it runs `ArthurDriveManager.exe --background`, waits until it has brought up the service (`runtime.json` appears with the state `setup_required`), asks it to exit with `--exit`, and checks the service shut down too. A successful build does not prove the app starts (say, a runtime file is missing, or the service under `host\` is not found); this step tells the difference in seconds. The temporary settings folder never touches the PC's real settings and does not collide with a manager that is already running.
4. Inno Setup packs `staging\app` into `packaging\dist\ArthurDrive-Setup-<version>.exe`. The version is read from the freshly published exe (`Version` in `Directory.Build.props`) rather than copied.

The batch file is plain ASCII with every check written as a single-line `if … goto`: cmd.exe reads batch files in the console code page, so non-ASCII text is unreliable, and multi-line parenthesized blocks are error-prone. Paths are normalized with `%%~f` first; un-normalized `..\..` segments once made `if exist` silently wrong. Batch files must be CRLF (with LF only, cmd.exe's `goto` may fail to find labels), and `.gitattributes` pins `*.bat text eol=crlf`.

### Target framework: the release build is .NET 10

.NET 8 reached end of support on 2026-11-10 with no more security updates, and .NET 10 is supported until 2028-11, so the release build uses .NET 10. All three projects take their target framework from `ManagerTargetFramework` in `Directory.Build.props` (default `net10.0-windows`).

On a PC with only the .NET 8 SDK you can temporarily build and test with `-p:ManagerTargetFramework=net8.0-windows` on the command line; for the installer the equivalent is the `MANAGER_TARGET_FRAMEWORK` environment variable, and the file name gets `-<framework>-test` appended (for example `ArthurDrive-Setup-0.1.0-net8.0-windows-test.exe`). Use it only to try the installation flow, never to give to anyone. Once the .NET 10 SDK is installed, the parameter is not needed.

### The icon

`packaging\make_icon.ps1` draws `AppIcon.ico` from coordinates traced off a hand-drawn line sketch, once per size (16–256) with the stroke width tuned for each. It does not scale a large image down: thin lines blur into a blob at 16 pixels, so sizes of 32 pixels and below keep only the main outlines. `-WebDir` also writes the web app's favicons. The service's executable uses the same icon (the service repo keeps an identical copy).

### Prior Art

| Source | What they ran into / learned | How it is used here |
|---|---|---|
| [SyncTrayzor](https://github.com/canton7/SyncTrayzor) and its [forum thread](https://forum.syncthing.net/t/synctrayzor-windows-host-for-syncthing-installer-auto-start-built-in-browser-tray-icon-folder-watcher-and-more/2011), [Syncthing's autostart docs](https://docs.syncthing.net/users/autostart) | A tray app starts and supervises the background program; starting at sign-in avoids installing a Windows service; the author says a service would take much more work; people starting it at boot via Task Scheduler reported it failing after upgrades | The same start-up approach: a Run key value plus `--background`, with the manager supervising the service |
| Syncthing's [REST API](https://docs.syncthing.net/dev/rest.html) and [FAQ](https://docs.syncthing.net/users/faq.html) | Even a local admin interface needs a key and a Host header check, to stop malicious web pages from using the browser to call the local machine | The admin entrance: a token made fresh at every start, a Host check, requests with Origin refused |
| Microsoft docs: [notification area icon](https://learn.microsoft.com/en-us/previous-versions/dotnet/netframework-3.0/aa972170(v=vs.85)), [What's new in WPF for .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100) | WPF has no built-in tray icon; the official approach borrows Windows Forms' `NotifyIcon` | The tray icon follows the official approach |
| [Microsoft: .NET 8 and 9 end of support](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/) | No security updates from 2026-11-10; moving to .NET 10, supported until 2028-11, is recommended | The release build uses .NET 10 |

### File Structure

```
arthur-drive-manager/
├─ Directory.Build.props        version, product name, target framework (ManagerTargetFramework)
├─ .gitattributes               *.bat always CRLF
├─ src/
│  ├─ ArthurDriveManager.Core/  logic with no UI
│  │  ├─ HostServiceManager.cs  the supervision state machine (start, handshake, restart, stop)
│  │  ├─ HostProcess.cs         finding the service executable, starting the process, reading its output
│  │  ├─ ProcessJobObject.cs    Job Object: the service ends when the manager ends
│  │  ├─ AdminClient.cs, AdminModels.cs  the admin entrance client and data formats
│  │  ├─ HostHome.cs            the settings folder and runtime.json
│  │  ├─ FolderUpload.cs        files and folders dragged in from Explorer
│  │  ├─ Autostart.cs           starting at sign-in (Run key)
│  │  └─ Display.cs, Formatting.cs, Inputs.cs  display text, size and time formats, input checks
│  └─ ArthurDriveManager/       the UI
│     ├─ App.xaml(.cs)          start-up, single instance, tray, exit, unexpected errors
│     ├─ MainWindow.xaml(.cs)   the page list on the left
│     ├─ Pages/                 the pages (Overview, Files, Shares, People, Links, Programs, Awake schedule, Trash, Backup, Activity log, Settings, Checks, choose the cloud folder)
│     ├─ Dialogs/               input, key, share and link dialogs
│     ├─ Infrastructure/        tray icon, single instance, error log, shared UI helpers
│     └─ Themes/Styles.xaml     the look
├─ tests/ArthurDriveManager.Core.Tests/  unit tests (MSTest), including one against the real service
└─ packaging/
   ├─ build_installer.bat       builds the installer (four steps)
   ├─ smoke_test_manager.py     smoke test of the packaged app
   ├─ installer.iss             Inno Setup script
   ├─ make_icon.ps1, AppIcon.ico  the icon
   ├─ staging/, dist/           build intermediates and the resulting installer (not in version control)
```

### Known Limitations

- The installer's install, upgrade and uninstall flows (the start-at-sign-in value, the question at uninstall) have not yet been walked through once in real use.
- Starting at sign-in means the cloud is offline until someone signs in to Windows (for example after a Windows Update restart with nobody signing in).
- An uncaught error on a background thread makes the manager exit (and the service with it); all it can do is leave a log entry.
- The installer screens are in English.
- While building the installer, step 3's smoke test briefly shows the arthur-drive icon in the notification area.

---

# Setup Guide

## Part A. Requirements

- Windows 10 or 11 (64-bit).
- [.NET 10 SDK](https://dotnet.microsoft.com/download): `winget install Microsoft.DotNet.SDK.10` (an administrator consent prompt appears). The SDK is for building; the manager installed by the installer carries its own runtime, so the PC running it needs none.
- Building the installer also needs:
  - [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install --id JRSoftware.InnoSetup`.
  - The service's source next to this repo (`..\arthur-drive-host`), with its `.venv` (Python 3.12) set up as its README describes.

## Part B. Build and Run (Development)

### 1. Build

In this repo's folder:

```powershell
dotnet build src\ArthurDriveManager\ArthurDriveManager.csproj
```

With only the .NET 8 SDK, temporarily add `-p:ManagerTargetFramework=net8.0-windows` (all three projects switch together).

### 2. Run during development

The Debug build honors two environment variables that swap in a development settings folder and service (the Release build ignores them, so an installed copy is never affected by environment variables on the PC):

```powershell
$env:ARTHUR_DRIVE_MANAGER_DEV_HOME = "$env:TEMP\arthur-drive-dev"          # development settings folder
$env:ARTHUR_DRIVE_HOST_DEV_DIR = "<the service's source folder>"            # runs the service from its .venv
src\ArthurDriveManager\bin\Debug\net10.0-windows\ArthurDriveManager.exe
```

Without `ARTHUR_DRIVE_MANAGER_DEV_HOME` it uses the real settings folder `%LocalAppData%\ArthurDrive`. Don't do that during development: it changes the cloud settings in use.

### 3. Run the tests

```powershell
dotnet test tests\ArthurDriveManager.Core.Tests
```

The test that runs every admin entrance call against the real service only runs when `ARTHUR_DRIVE_LIVE_HOST_DIR` is set (the service's source folder, with its `.venv`); otherwise it is reported as skipped:

```powershell
$env:ARTHUR_DRIVE_LIVE_HOST_DIR = "<the service's source folder>"
dotnet test tests\ArthurDriveManager.Core.Tests
```

It starts the service with a temporary settings folder and cloud folder, never touching the real settings.

## Part C. Build the Installer and Install

### 1. Build the installer

```powershell
packaging\build_installer.bat
```

The installer ends up in `packaging\dist\ArthurDrive-Setup-<version>.exe`. The four steps and what each failure means are in [the packaging pipeline](#the-packaging-pipeline-every-step-really-rebuilds-and-the-result-is-really-started-once). Environment variables it reads:

| Variable | Required | Description |
|---|---|---|
| `HOST_REPO` | No | The service's source folder; defaults to `arthur-drive-host` next to this repo |
| `MANAGER_TARGET_FRAMEWORK` | No | Build for another target framework, e.g. `net8.0-windows` without the .NET 10 SDK. The file name gets `-<framework>-test`; only for trying the installation flow |

If PyInstaller fails three times in a row with files that cannot be opened, antivirus scanning the freshly written files is the usual cause: add the service's folder to the antivirus exclusions and rerun.

### 2. Install

Run the installer and click through. No administrator rights are needed. The last page has "現在啟動阿舍雲管理" (start the manager now) ticked; on its first start it asks you to choose the cloud folder.

- Where the programs are: `%LocalAppData%\Programs\ArthurDrive\ArthurDriveManager.exe`, and the service is `host\arthur-drive-host.exe` in the same folder. If antivirus blocks them, add these two files to its exclusions.
- Upgrading: run the new version's installer. It first asks the running manager to take the cloud offline and exit, then starts it again after installing; settings are kept.
- Uninstalling: find "阿舍雲管理" under Windows Settings → Apps. It asks whether to delete the settings too; choose "No" if you only want to reinstall. The files in the cloud folder are not deleted.

## Part D. Environment Variables

| Variable | Read by | Description |
|---|---|---|
| `ARTHUR_DRIVE_MANAGER_DEV_HOME` | Debug builds of the manager | Development settings folder |
| `ARTHUR_DRIVE_HOST_DEV_DIR` | Debug builds of the manager | The service's source folder; the service runs from its `.venv` |
| `ARTHUR_DRIVE_LIVE_HOST_DIR` | Tests | Runs the test against the real service when set |
| `HOST_REPO`, `MANAGER_TARGET_FRAMEWORK` | `build_installer.bat` | See Part C |
| `ARTHUR_DRIVE_ADMIN_TOKEN` | The service | Set by the manager every time it starts the service; never set it by hand |

## Part E. Redraw the Icon

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1 -PreviewPath preview.png
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\make_icon.ps1 -WebDir ..\arthur-drive-web\img
```

The first writes `packaging\AppIcon.ico`; the second also writes a preview of every size; the third also writes the web app's favicons. After changing the icon, copy `AppIcon.ico` to the service's `packaging\arthur-drive-host.ico`.
