using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

/// <summary>
/// 瀏覽雲端資料夾。檔案就在這台電腦上，所以開檔用預設程式、大量整理交給檔案總管；
/// 改名、移動、刪除、上傳一律經過服務，分享、垃圾桶與用量才會跟著動。
/// </summary>
public partial class FilesPage : PageBase
{
    private string _path = "";
    private FolderListing? _listing;
    private CancellationTokenSource? _upload;

    public FilesPage(AppServices services) : base(services)
    {
        InitializeComponent();
        // 資料夾一律在前面（遞增、遞減都一樣），同樣的值照名稱 A→Z：跟網頁的 sortEntries 同一套規則。
        GridSorting.Enable(Entries, "files", nameof(FileEntry.Name), group: item => item is FileEntry { IsDir: true } ? 0 : 1,
            tieBreakMember: nameof(FileEntry.Name));
        UpdateButtons();
    }

    public sealed record Crumb(string Name, string Path, bool First)
    {
        public Visibility SeparatorVisibility => First ? Visibility.Collapsed : Visibility.Visible;
    }

    public override Task RefreshAsync() => LoadAsync(_path);

    /// <summary>從別的頁跳過來看某個資料夾（例如程式的資料夾）。</summary>
    public async Task ShowFolderAsync(string path)
    {
        try
        {
            await LoadAsync(path);
        }
        catch (AdminException ex)
        {
            Ui.ShowError(this, ex.Message);
        }
    }

    private async Task LoadAsync(string path, string? select = null)
    {
        FolderListing? listing;
        try
        {
            listing = await LatestAsync(() => Admin.FilesAsync(path));
        }
        catch (AdminException ex) when (ex.Status == 404 && path.Length > 0)
        {
            // 這個資料夾在檔案總管裡被刪掉或改名了：退回上一層。
            await LoadAsync(Inputs.ParentPath(path));
            return;
        }
        if (listing is null) return;
        if (listing.Type != "dir")
        {
            // 這個位置現在是檔案（例如資料夾被換成同名的檔案）：顯示它所在的資料夾並選取它。
            await LoadAsync(Inputs.ParentPath(listing.Path), Inputs.NameOf(listing.Path));
            return;
        }
        _path = listing.Path;
        _listing = listing;
        var entries = listing.Entries ?? [];
        Entries.ItemsSource = entries;
        var crumbs = new List<Crumb> { new("雲端資料夾", "", true) };
        var walked = "";
        foreach (var part in _path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            walked = Inputs.JoinPath(walked, part);
            crumbs.Add(new Crumb(part, walked, false));
        }
        Breadcrumb.ItemsSource = crumbs;
        var folders = entries.Count(entry => entry.IsDir);
        FooterText.Text = entries.Count == 0
            ? "這個資料夾是空的。可以從檔案總管把檔案或資料夾拖進來。"
            : $"{folders} 個資料夾、{entries.Count - folders} 個檔案";
        if (select is not null)
        {
            var match = entries.FirstOrDefault(entry => string.Equals(entry.Name, select, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                Entries.SelectedItem = match;
                Entries.ScrollIntoView(match);
            }
        }
        UpdateButtons();
    }

    private FileEntry? Selected => Entries.SelectedItem as FileEntry;

    private string CloudPathOf(FileEntry entry) => Inputs.JoinPath(_path, entry.Name);

    private string? LocalPathOf(FileEntry entry) => _listing is null ? null : Path.Combine(_listing.LocalPath, entry.Name);

    private void UpdateButtons()
    {
        var idle = _upload is null;
        var has = Selected is not null && idle;
        OpenButton.IsEnabled = RenameButton.IsEnabled = MoveButton.IsEnabled = DeleteButton.IsEnabled = has;
        ShareButton.IsEnabled = PublicLinkButton.IsEnabled = CopyAddressButton.IsEnabled = has;
        UpButton.IsEnabled = _path.Length > 0 && idle;
        FolderTools.IsEnabled = Breadcrumb.IsEnabled = Entries.IsEnabled = idle;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    // ------------------------------------------------------------ 瀏覽

    private async void OnCrumb(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string path }) await LoadAsync(path);
    }

    private async void OnUp(object sender, RoutedEventArgs e)
    {
        if (_path.Length > 0) await LoadAsync(Inputs.ParentPath(_path), Inputs.NameOf(_path));
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(() => LoadAsync(_path));

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // 只有點在某一列上才算（點在標題或空白處不算）。
        if (e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is not null) OpenSelected();
    }

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                OpenSelected();
                e.Handled = true;
                break;
            case Key.Back:
                OnUp(sender, e);
                e.Handled = true;
                break;
            case Key.Delete:
                OnDelete(sender, e);
                e.Handled = true;
                break;
            case Key.F2:
                OnRename(sender, e);
                e.Handled = true;
                break;
        }
    }

    private void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 按右鍵時先選取那一列，選單的動作才會作用在它上面。
        if (e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source) is { } row) row.IsSelected = true;
    }

    private void OnOpen(object sender, RoutedEventArgs e) => OpenSelected();

    private async void OpenSelected()
    {
        if (Selected is not { } entry || _upload is not null) return;
        if (entry.IsDir)
        {
            await LoadAsync(CloudPathOf(entry));
            return;
        }
        var local = LocalPathOf(entry);
        if (local is null) return;
        if (RiskyFiles.IsRisky(local))
        {
            // 雲端資料夾裡的檔案可能是別人放的：打開就會執行的類型不直接打開，交給你在檔案總管裡決定。
            Ui.ShowInFolder(local);
            Ui.ShowInfo(this, $"「{entry.Name}」打開就會執行（或是捷徑），已經在檔案總管裡選好它；確定是你自己放的再從那裡打開。");
            return;
        }
        try
        {
            Ui.OpenFile(local);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Ui.ShowError(this, $"打不開「{entry.Name}」：{ex.Message}");
        }
    }

    private void OnShowInExplorer(object sender, RoutedEventArgs e)
    {
        if (Selected is { } entry && LocalPathOf(entry) is { } local) Ui.ShowInFolder(local);
    }

    private void OnOpenInExplorer(object sender, RoutedEventArgs e)
    {
        if (_listing is not null) Ui.OpenFolder(_listing.LocalPath);
    }

    // ------------------------------------------------------------ 整理

    private async void OnNewFolder(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Ask(this, "新資料夾", "名稱", okText: "建立");
        if (name is null) return;
        if (await RunAsync(() => Admin.MkdirAsync(Inputs.JoinPath(_path, name)))) await LoadAsync(_path, Inputs.CloudPath(name));
    }

    private async void OnRename(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        var name = InputDialog.Ask(this, $"改名：{entry.Name}", "新的名稱", entry.Name, okText: "改名");
        if (name is null || name == entry.Name) return;
        if (await RunAsync(() => Admin.RenameAsync(CloudPathOf(entry), name))) await LoadAsync(_path, name);
    }

    private async void OnMove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        var answer = InputDialog.Ask(
            this, $"移動：{entry.Name}", "移到哪個資料夾（雲端資料夾裡的位置）", _path.Length == 0 ? "/" : _path,
            hint: "例如 相片/2026；填「/」代表最上層。要搬去的資料夾必須已經存在。", okText: "移動");
        if (answer is null) return;
        var folder = Inputs.CloudPath(answer);
        if (string.Equals(folder, _path, StringComparison.OrdinalIgnoreCase)) return;
        if (await RunAsync(() => Admin.MoveAsync(CloudPathOf(entry), folder))) await LoadAsync(_path);
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        var what = entry.IsDir ? $"資料夾「{entry.Name}」和裡面的所有東西" : $"「{entry.Name}」";
        var sharing = entry.IsDir
            ? "\n\n指到它或它裡面的分享與連結會自動停用。"
            : entry.Shares + entry.Links > 0 ? "\n\n指到它的分享與連結會自動停用。" : "";
        if (!Ui.ConfirmDanger(this, $"把{what}移到垃圾桶？{sharing}\n\n之後可以在「垃圾桶」頁救回。")) return;
        if (await RunAsync(() => Admin.DeleteAsync(CloudPathOf(entry)))) await LoadAsync(_path);
    }

    private async void OnShare(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        var answer = ShareDialog.Ask(this, Admin, CloudPathOf(entry));
        if (answer is null) return;
        var result = await ShareBatch.RunAsync(this, Admin, answer.Path, answer.Email, answer.Role);
        if (result is null) return;
        await LoadAsync(_path, entry.Name);
        Sharing.OfferCopy(
            this, result.Url,
            $"已經加進 /{answer.Path}（{Display.Role(answer.Role)}）這一筆分享。同一個項目、同一個權限的人共用這一條網址。",
            "對方打開這個網址、用自己的 Google 帳號登入：");
    }

    private async void OnLink(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        var answer = LinkDialog.AskNew(this, CloudPathOf(entry), isFile: entry.Type != "dir");
        if (answer is null) return;
        LinkResult? result = null;
        if (!await RunAsync(async () =>
                result = await Admin.AddLinkAsync(answer.Path, answer.Days, answer.Role, answer.QuotaBytes, answer.Access))) return;
        await LoadAsync(_path, entry.Name);
        Sharing.OfferLinkCopy(this, result!.Link);
    }

    private async void OnCopyAddress(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } entry || _upload is not null) return;
        ItemAddress? address = null;
        if (!await RunAsync(async () => address = await Admin.ItemAddressAsync(CloudPathOf(entry)))) return;
        if (address!.Url is null)
        {
            Ui.ShowInfo(this, "還沒設定網頁的網址，所以還沒有網址可以複製。到「設定」填好網頁網址之後再試一次。");
            return;
        }
        Ui.Copy(this, address.Url);
        Ui.ShowInfo(
            this,
            $"已複製 /{CloudPathOf(entry)} 的網址：\n{address.Url}\n\n" +
            "可以直接給看得到它的人（被分享這個項目或它上層資料夾的人），打開時照他自己的權限算；" +
            "其他人打開只會看到「找不到這個項目」。要給還沒分享的人，請用「分享…」或「建立連結…」。");
    }

    // ------------------------------------------------------------ 上傳

    private async void OnUploadFiles(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "選擇要上傳的檔案", Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await UploadAsync(dialog.FileNames);
    }

    private async void OnUploadFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "選擇要上傳的資料夾", Multiselect = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) await UploadAsync(dialog.FolderNames);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && _listing is not null && _upload is null
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (_listing is null || _upload is not null) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) await UploadAsync(paths);
    }

    private void OnCancelUpload(object sender, RoutedEventArgs e)
    {
        CancelUploadButton.IsEnabled = false;
        UploadText.Text = "取消中…";
        _upload?.Cancel();
    }

    private async Task UploadAsync(IReadOnlyList<string> localPaths)
    {
        var listing = _listing;
        if (listing is null || _upload is not null) return;
        var folder = _path;

        var destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(listing.LocalPath));
        foreach (var source in localPaths.Where(Directory.Exists))
        {
            if (FolderUpload.IsSameOrInside(destination, Path.TrimEndingDirectorySeparator(Path.GetFullPath(source))))
            {
                Ui.ShowError(this, $"不能把資料夾放進它自己裡面：{source}");
                return;
            }
        }

        // 同名的先問清楚。服務在讀內容之前就會拒絕同名的上傳，但那時連線可能只看得到中斷，所以在這裡先比對。
        var existing = FolderUpload.ByName(listing.Entries ?? []);
        var conflicts = localPaths
            .Select(local => Path.GetFileName(Path.TrimEndingDirectorySeparator(local)))
            .Where(existing.ContainsKey)
            .ToList();
        var overwrite = false;
        if (conflicts.Count > 0)
        {
            var names = string.Join("\n", conflicts.Take(8).Select(name => "・" + name))
                + (conflicts.Count > 8 ? $"\n…還有 {conflicts.Count - 8} 個" : "");
            var choice = Ui.AskYesNoCancel(
                this,
                $"這個資料夾裡已經有同名的項目：\n{names}\n\n" +
                "按「是」：覆蓋同名的檔案（被蓋掉的舊版本進垃圾桶），同名的資料夾合併。\n" +
                "按「否」：略過同名的檔案，同名的資料夾仍然合併、只放進還沒有的檔案。\n" +
                "按「取消」：都不上傳。");
            if (choice == MessageBoxResult.Cancel) return;
            overwrite = choice == MessageBoxResult.Yes;
        }

        _upload = new CancellationTokenSource();
        CancelUploadButton.IsEnabled = true;
        UploadPanel.Visibility = Visibility.Visible;
        UploadText.Text = "準備上傳…";
        UploadBar.Value = 0;
        UpdateButtons();
        FolderUpload? job = null;
        string? stopped = null;
        try
        {
            // 先算總量（資料夾很大時要一下子，不卡住畫面），空間不夠就整批不送。
            var size = await Task.Run(() => FolderUpload.Measure(localPaths));
            var problem = FolderUpload.SpaceProblem((await Admin.OverviewAsync(_upload.Token)).Usage, size.Bytes);
            if (problem is not null)
            {
                stopped = problem;
            }
            else
            {
                job = new FolderUpload(Admin, overwrite)
                {
                    Total = size.Files,
                    Progress = (index, total, path, fraction) =>
                    {
                        UploadText.Text = $"上傳中（{index}/{total}）：/{path}";
                        UploadBar.Value = fraction;
                    },
                };
                await job.RunAsync(localPaths, folder, existing, _upload.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // 還沒開始送就取消：不用報告什麼。
            stopped = job is null ? null : "你按了取消。";
        }
        catch (AdminException ex)
        {
            stopped = ex.Message;
        }
        finally
        {
            _upload.Dispose();
            _upload = null;
            UploadPanel.Visibility = Visibility.Collapsed;
            UpdateButtons();
        }

        if (job is not null)
        {
            try
            {
                await LoadAsync(_path);
            }
            catch (AdminException)
            {
                // 服務不在了：主視窗會顯示原因，這裡只報告上傳的結果。
            }
        }
        ReportUpload(job, stopped);
    }

    private void ReportUpload(FolderUpload? job, string? stopped)
    {
        if (job is null)
        {
            if (stopped is not null) Ui.ShowError(this, stopped);
            return;
        }
        var summary = $"上傳了 {job.Uploaded} 個檔案（{Formatting.Bytes(job.Bytes)}）";
        if (stopped is null && job.Skipped.Count == 0 && job.Failed.Count == 0)
        {
            FooterText.Text = summary + "。";
            return;
        }
        var parts = new List<string> { summary + "。" };
        if (stopped is not null) parts.Add($"中途停止：{stopped}");
        if (job.Skipped.Count > 0) parts.Add($"略過 {job.Skipped.Count} 個：\n{List(job.Skipped)}");
        if (job.Failed.Count > 0) parts.Add($"失敗 {job.Failed.Count} 個：\n{List(job.Failed)}");
        Ui.ShowInfo(this, string.Join("\n\n", parts));

        static string List(IReadOnlyList<string> items) =>
            string.Join("\n", items.Take(10).Select(item => "・" + item)) + (items.Count > 10 ? $"\n…還有 {items.Count - 10} 個" : "");
    }

    internal static T? FindParent<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null and not T)
        {
            node = node is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
        return node as T;
    }
}
