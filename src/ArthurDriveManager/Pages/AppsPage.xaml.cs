using System.Windows;
using System.Windows.Controls;
using ArthurDriveManager.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Dialogs;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class AppsPage : PageBase
{
    public AppsPage(AppServices services) : base(services)
    {
        InitializeComponent();
        GridSorting.Enable(Items, "apps", tieBreakMember: "Name");
        RowMenu.Attach(Items, OpenFolderButton, null, RotateButton, PublicButton, QuotaButton, ToggleButton, null, RemoveButton);
        UpdateButtons();
    }

    private AppInfo? Selected => Items.SelectedItem as AppInfo;

    public override async Task RefreshAsync()
    {
        var list = await LatestAsync(() => Admin.AppsAsync());
        if (list is null) return;
        var selected = Selected?.Name;
        Items.ItemsSource = list.Apps;
        if (selected is not null) Items.SelectedItem = list.Apps.FirstOrDefault(app => app.Name == selected);
        FooterText.Text = list.Apps.Count == 0
            ? "還沒有程式。按「新增程式…」建立一個，會拿到它的金鑰。"
            : $"{list.Apps.Count(app => app.Enabled)} 個使用中" +
              (list.Apps.Any(app => !app.Enabled) ? $"、{list.Apps.Count(app => !app.Enabled)} 個已停用" : "") +
              (list.Apps.Any(app => app.NeedsQuota)
                  ? $"。有 {list.Apps.Count(app => app.NeedsQuota)} 個允許從網際網路連、但沒有空間上限：選它，按「空間上限…」設一個。"
                  : "");
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var app = Selected;
        RotateButton.IsEnabled = ToggleButton.IsEnabled = OpenFolderButton.IsEnabled = RemoveButton.IsEnabled =
            PublicButton.IsEnabled = QuotaButton.IsEnabled = app is not null;
        PublicButton.Content = app is { Public: true } ? "不允許從網際網路連" : "允許從網際網路連";
        ToggleButton.Content = app is { Enabled: false } ? "啟用" : "停用";
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RunAsync(RefreshAsync);

    private async void OnAdd(object sender, RoutedEventArgs e)
    {
        var name = InputDialog.Ask(
            this, "新增程式", "程式的名稱",
            hint: "英文字母或數字開頭，只用英文字母、數字、- 與 _（最多 40 個字元）。也是那台裝置上設定檔的名稱。",
            okText: "下一步");
        if (name is null) return;
        var suggested = $"apps/{name}";
        var root = InputDialog.Ask(
            this, $"程式 {name} 的資料夾", "它能讀寫的資料夾（雲端資料夾裡的位置）", suggested,
            hint: "程式只碰得到這個資料夾裡面的東西；不存在會自動建立。用建議的就直接按「建立」。",
            okText: "建立");
        if (root is null) return;
        AppWithKey? created = null;
        var normalized = Inputs.CloudPath(root);
        var rootArg = normalized == suggested ? null : normalized;
        AppRootCheck? check = null;
        if (!await RunAsync(async () => check = await Admin.CheckAppRootAsync(name, rootArg))) return;
        if (check!.Warning.Length > 0
            && !Ui.ConfirmDanger(this, $"程式 {name} 的資料夾要注意：\n\n{check.Warning}\n\n確定用這個資料夾建立？"))
        {
            return;
        }
        if (!await RunAsync(async () => created = await Admin.AddAppAsync(name, rootArg))) return;
        await RefreshAsync();
        if (created!.Key is { } key) KeyDialog.Show(this, created.App.Name, key, rotated: false);
    }

    private async void OnRotate(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        if (!Ui.ConfirmDanger(this, $"換掉程式 {app.Name} 的金鑰？\n\n舊的金鑰會立刻失效：那個程式要改用新的金鑰才連得上（排隊中的檔案會留在它的佇列，換好就送出）。"))
        {
            return;
        }
        AppWithKey? changed = null;
        if (!await RunAsync(async () => changed = await Admin.RotateKeyAsync(app.Name))) return;
        await RefreshAsync();
        if (changed!.Key is { } key) KeyDialog.Show(this, app.Name, key, rotated: true);
    }

    private async void OnToggle(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        if (app.Enabled
            && !Ui.Confirm(this, $"停用程式 {app.Name}？\n\n它之後的請求都會被拒絕，要送的檔案留在它那邊的佇列。重新啟用後照常送達，金鑰不用換。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.SetAppEnabledAsync(app.Name, !app.Enabled))) await RefreshAsync();
    }

    private async void OnPublic(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        if (app.Public)
        {
            if (await RunAsync(() => Admin.SetAppPublicAsync(app.Name, false))) await RefreshAsync();
            return;
        }
        if (!Ui.Confirm(
                this,
                $"允許程式 {app.Name} 從網際網路連？\n\n" +
                "它就能經過公開入口（https://<這台的名稱>.<tailnet>.ts.net）存取它的資料夾，那台裝置不用裝 Tailscale。" +
                "拿到這把金鑰的人在任何地方都能讀寫這個資料夾，所以金鑰要收好；外流時按「換金鑰…」，舊的立刻失效。\n\n" +
                "公開入口本身要在「設定」頁打開才連得到。"))
        {
            return;
        }
        long? quota = null;
        if (app.QuotaBytes is null)
        {
            // 允許從網際網路連的一定要有空間上限：還沒設過的，這裡一起問。
            AppSpace? space = null;
            if (!await RunAsync(async () => space = await Admin.AppSpaceAsync(app.Name))) return;
            if (!AppQuotaDialog.Ask(this, app, space!, mandatory: true, out var asked)) return;
            quota = asked;
        }
        if (await RunAsync(() => Admin.SetAppPublicAsync(app.Name, true, quota))) await RefreshAsync();
    }

    private async void OnQuota(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        AppSpace? space = null;
        if (!await RunAsync(async () => space = await Admin.AppSpaceAsync(app.Name))) return;
        if (!AppQuotaDialog.Ask(this, app, space!, mandatory: app.Public, out var quota)) return;
        if (quota == app.QuotaBytes) return;
        if (await RunAsync(() => Admin.SetAppQuotaAsync(app.Name, quota))) await RefreshAsync();
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        // 先記下視窗：切到檔案頁之後這一頁就不在視窗裡了，那時再找會找不到。
        var window = Window.GetWindow(this) as MainWindow;
        Services.Navigate?.Invoke("files");
        if (window?.CurrentPage is FilesPage files) _ = files.ShowFolderAsync(app.Root);
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } app) return;
        if (!Ui.ConfirmDanger(
                this,
                $"刪除程式 {app.Name}？\n\n它的金鑰會失效、設定會刪掉。它存過的檔案不會動，還在 /{app.Root}。" +
                "之後要再用，得重新新增（會拿到新的金鑰）。"))
        {
            return;
        }
        if (await RunAsync(() => Admin.RemoveAppAsync(app.Name))) await RefreshAsync();
    }
}
