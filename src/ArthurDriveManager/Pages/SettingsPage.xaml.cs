using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class SettingsPage : PageBase
{
    /// <summary>數字設定的排列順序（服務回傳的順序不固定）。服務多了這裡不認得的，排在最後。</summary>
    private static readonly string[] NumberOrder =
        ["quota_gb", "min_free_disk_gb", "others_file_limit_mb", "archive_limit_gb", "trash_retention_days", "private_port", "public_port"];

    private static readonly string[] PortKeys = ["private_port", "public_port"];

    private readonly List<Field> _fields = new();
    private readonly List<string> _restartLabels = new();
    private bool _numbersBuilt;
    private string _message = "";
    private int? _restartPid;

    public SettingsPage(AppServices services) : base(services)
    {
        InitializeComponent();
        AddText("data_root", "雲端資料夾", DataRootBox, FieldKind.Folder);
        AddText("owner_email", "你的 Google 帳號", OwnerBox, FieldKind.Text);
        AddText("google_client_id", "Google 用戶端 ID", ClientIdBox, FieldKind.Text);
        AddText("app_client_ids", "App 用的 Google 用戶端 ID", AppClientIdsBox, FieldKind.Lines);
        AddText("min_app_version", "App 的最低版本", MinAppVersionBox, FieldKind.Text);
        AddText("web_url", "網頁的網址", WebUrlBox, FieldKind.Text);
        AddText("web_origins", "另外允許的網頁來源", OriginsBox, FieldKind.Lines);
        _fields.Add(new Field("public_enabled", "公開入口", FieldKind.Flag,
            () => PublicBox.IsChecked == true ? "true" : "false", text => PublicBox.IsChecked = text == "true"));
        PublicBox.Click += (_, _) => UpdateDirty();
        HomeLink.Content = services.Home.Path;
        VersionText.Text = services.Version;
        ShowAutostart();
        UpdateDirty();
    }

    public override async Task RefreshAsync()
    {
        var report = await LatestAsync(() => Admin.SettingsAsync());
        if (report is not null) Show(report);
    }

    private void Show(SettingsReport report)
    {
        if (!_numbersBuilt) BuildNumbers(report);
        foreach (var field in _fields)
        {
            var text = report.Values.TryGetValue(field.Key, out var value) ? Inputs.TextOf(value) : "";
            // 有還沒儲存的修改就不蓋掉（例如視窗從右下角叫出來、或切到別頁再回來時會重新整理）。
            if (!field.Dirty) field.Write(text);
            field.Loaded = text;
        }
        if (_restartPid is not null && Services.Host.Status.Pid != _restartPid)
        {
            // 服務已經重新啟動過，新的值都生效了。
            _restartPid = null;
            _restartLabels.Clear();
        }
        RestartBar.Visibility = _restartLabels.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RestartText.Text = $"改了{string.Join("、", _restartLabels)}，重新啟動服務之後才會生效。";
        ShowAutostart();
        UpdateDirty();
    }

    // ------------------------------------------------------------ 欄位

    private enum FieldKind
    {
        Text,
        Folder,
        Integer,
        Lines,
        Flag,
    }

    /// <summary>一個設定的輸入框：服務上存的值（Loaded）與框裡現在的文字比，就知道有沒有改。</summary>
    private sealed class Field
    {
        public Field(string key, string label, FieldKind kind, Func<string> read, Action<string> write)
        {
            Key = key;
            Label = label;
            Kind = kind;
            Read = read;
            Write = write;
            Loaded = read();
        }

        public string Key { get; }
        public string Label { get; }
        public FieldKind Kind { get; }
        public Func<string> Read { get; }
        public Action<string> Write { get; }
        public string Loaded { get; set; }
        public Control? Input { get; init; }

        /// <summary>只多打了空白、或清單換了分隔方式，不算修改。</summary>
        public bool Dirty => Normalize(Read()) != Normalize(Loaded);

        private string Normalize(string text) => Kind switch
        {
            FieldKind.Lines => string.Join("\n", Inputs.Lines(text)),
            FieldKind.Integer => Inputs.Integer(text)?.ToString() ?? text.Trim(),
            FieldKind.Flag => text,
            _ => text.Trim(),
        };
    }

    private void AddText(string key, string label, TextBox box, FieldKind kind)
    {
        _fields.Add(new Field(key, label, kind, () => box.Text, text => box.Text = text) { Input = box });
        AutomationProperties.SetName(box, label);
        box.TextChanged += (_, _) => UpdateDirty();
    }

    /// <summary>數字設定的名稱與範圍由服務提供（規則只寫在服務）。</summary>
    private void BuildNumbers(SettingsReport report)
    {
        _numbersBuilt = true;
        var keys = report.Limits.Keys.OrderBy(OrderOf).ThenBy(key => key, StringComparer.Ordinal);
        foreach (var key in keys)
        {
            AddNumber(PortKeys.Contains(key) ? PortsGrid : LimitsGrid, key, report.Limits[key]);
        }
    }

    private static int OrderOf(string key)
    {
        var index = Array.IndexOf(NumberOrder, key);
        return index >= 0 ? index : int.MaxValue;
    }

    private void AddNumber(Grid grid, string key, SettingLimit limit)
    {
        var row = grid.RowDefinitions.Count;
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var label = new TextBlock
        {
            Text = limit.Label,
            Style = (Style)FindResource("Body"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 4, 16, 4),
        };
        var box = new TextBox { Width = 110, Margin = new Thickness(0, 4, 12, 4) };
        var hint = new TextBlock
        {
            Text = $"{limit.Min}–{limit.Max}，預設 {limit.Default}",
            Style = (Style)FindResource("Secondary"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, limit.Label);
        Place(grid, label, row, 0);
        Place(grid, box, row, 1);
        Place(grid, hint, row, 2);
        _fields.Add(new Field(key, limit.Label, FieldKind.Integer, () => box.Text, text => box.Text = text) { Input = box });
        box.TextChanged += (_, _) => UpdateDirty();
    }

    private static void Place(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private string LabelOf(string key) => _fields.FirstOrDefault(field => field.Key == key)?.Label ?? key;

    private void UpdateDirty()
    {
        var dirty = _fields.Any(field => field.Dirty);
        SaveButton.IsEnabled = RevertButton.IsEnabled = dirty;
        SaveText.Text = dirty ? "有還沒儲存的修改" : _message;
    }

    // ------------------------------------------------------------ 儲存

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        var changed = _fields.Where(field => field.Dirty).ToList();
        if (changed.Count == 0) return;
        var changes = new Dictionary<string, object?>();
        foreach (var field in changed)
        {
            var text = field.Read();
            switch (field.Kind)
            {
                case FieldKind.Integer:
                    if (Inputs.Integer(text) is not { } number)
                    {
                        Ui.ShowError(this, $"「{field.Label}」要填整數");
                        field.Input?.Focus();
                        return;
                    }
                    changes[field.Key] = number;
                    break;
                case FieldKind.Folder:
                    var folder = text.Trim();
                    if (folder.Length == 0 || !Path.IsPathFullyQualified(folder))
                    {
                        Ui.ShowError(this, "請填完整的資料夾位置，例如 D:\\ArthurDrive");
                        field.Input?.Focus();
                        return;
                    }
                    changes[field.Key] = folder;
                    break;
                case FieldKind.Lines:
                    changes[field.Key] = Inputs.Lines(text);
                    break;
                case FieldKind.Flag:
                    changes[field.Key] = text == "true";
                    break;
                default:
                    changes[field.Key] = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
                    break;
            }
        }
        if (changes.TryGetValue("data_root", out var root)
            && !Ui.Confirm(this,
                $"雲端資料夾換成 {root}？\n\n" +
                "不會搬動任何檔案：舊資料夾裡的東西（包括垃圾桶）留在原處，雲端上看到的會變成新資料夾的內容。" +
                "指到舊位置的分享與連結，對不上新資料夾裡的項目時會自動停用。\n\n重新啟動服務後生效。"))
        {
            return;
        }
        if (changes.TryGetValue("public_enabled", out var enabled) && enabled is false
            && !Ui.Confirm(this, "關閉公開入口？\n\n網頁、分享與連結會全部暫停，直到你再打開；設定都會保留。你的程式不受影響。"))
        {
            return;
        }

        SettingsChange? result = null;
        if (!await RunAsync(async () => result = await Admin.PatchSettingsAsync(changes))) return;
        // 已經存進服務了；等一下重新整理時，框裡換成服務整理過的寫法（例如帳號轉小寫）。
        foreach (var field in changed) field.Loaded = field.Read();
        _message = result!.Changed.Count == 0 ? "沒有改動" : $"已儲存（{DateTime.Now:HH:mm}）";
        if (result.RestartRequired.Count > 0)
        {
            var pid = Services.Host.Status.Pid;
            if (_restartPid != pid) _restartLabels.Clear();
            _restartPid = pid;
            foreach (var label in result.RestartRequired.Select(LabelOf))
            {
                if (!_restartLabels.Contains(label)) _restartLabels.Add(label);
            }
        }
        UpdateDirty();

        var notes = string.Join("\n\n", result.Notes);
        if (result.RestartRequired.Count > 0)
        {
            var names = string.Join("、", result.RestartRequired.Select(LabelOf));
            var message = $"已儲存。{names}要重新啟動服務才會生效。"
                          + (notes.Length > 0 ? $"\n\n{notes}" : "")
                          + "\n\n現在重新啟動服務？重新啟動的那幾秒雲端不在線上，程式會先排隊。";
            if (Ui.Confirm(this, message))
            {
                // 服務重新開好之後，主視窗會重新整理目前這一頁。
                await Services.Host.RestartAsync();
                return;
            }
        }
        else if (notes.Length > 0)
        {
            Ui.ShowInfo(this, notes);
        }
        await RunAsync(RefreshAsync);
    }

    private void OnRevert(object sender, RoutedEventArgs e)
    {
        foreach (var field in _fields) field.Write(field.Loaded);
        UpdateDirty();
    }

    private async void OnRestart(object sender, RoutedEventArgs e) => await Services.Host.RestartAsync();

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "選擇雲端資料夾" };
        var current = DataRootBox.Text.Trim();
        if (Directory.Exists(current)) dialog.InitialDirectory = current;
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) DataRootBox.Text = dialog.FolderName;
    }

    // ------------------------------------------------------------ 阿舍雲管理本身

    private void OnAutostart(object sender, RoutedEventArgs e)
    {
        try
        {
            Services.Autostart.SetEnabled(AutostartBox.IsChecked == true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            Ui.ShowError(this, $"改不了自動啟動的設定：{ex.Message}");
        }
        ShowAutostart();
    }

    private void ShowAutostart()
    {
        bool enabled;
        string? other;
        try
        {
            enabled = Services.Autostart.IsEnabled;
            other = Services.Autostart.OtherLocation;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException)
        {
            enabled = false;
            other = null;
        }
        AutostartBox.IsChecked = enabled;
        AutostartWarning.Visibility = other is null ? Visibility.Collapsed : Visibility.Visible;
        AutostartWarningText.Text = other is null
            ? ""
            : $"登入時會啟動的是另一個位置的阿舍雲管理：{other}\n勾選這一項，會改成啟動現在這一份。";
    }

    private void OnOpenHome(object sender, RoutedEventArgs e)
    {
        if (Directory.Exists(Services.Home.Path)) Ui.OpenFolder(Services.Home.Path);
        else Ui.ShowInfo(this, $"還沒有設定資料夾：{Services.Home.Path}");
    }
}
