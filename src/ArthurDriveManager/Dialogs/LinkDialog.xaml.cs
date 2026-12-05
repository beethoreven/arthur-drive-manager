using System.Globalization;
using System.Windows;
using System.Windows.Input;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

public partial class LinkDialog : Window
{
    private int? _days = 30;
    private long? _quotaBytes;
    private const long GiB = 1024L * 1024 * 1024;

    private LinkDialog()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 失效的天數（null 代表不會失效）、權限（viewer／editor）、可以編輯時資料夾的上限，
    /// 以及公開（public，不用登入，一定只能檢視）或不公開（signed_in，要登入）。
    /// </summary>
    public sealed record Answer(string Path, int? Days, string Role = "viewer", long? QuotaBytes = null, string Access = "public");

    /// <summary>建立新的連結：要問位置與期限。</summary>
    /// <param name="isFile">確定是單一檔案時不能選「編輯」。</param>
    public static Answer? AskNew(DependencyObject owner, string path, bool isFile = false)
    {
        var dialog = new LinkDialog { Owner = Window.GetWindow(owner) };
        dialog.PathBox.Text = path;
        if (isFile)
        {
            dialog.EditRole.IsEnabled = false;
            dialog.EditRole.ToolTip = "檔案的連結只能檢視；要讓別人上傳，請對資料夾建立不公開的連結";
        }
        if (dialog.ShowDialog() != true) return null;
        return new Answer(Inputs.CloudPath(dialog.PathBox.Text), dialog._days, dialog.Role, dialog._quotaBytes, dialog.Access);
    }

    /// <summary>改既有連結的公開／不公開與權限（期限不變）。</summary>
    public static Answer? AskPermission(DependencyObject owner, LinkInfo link)
    {
        var dialog = new LinkDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = $"改權限：{link.PathText}";
        dialog.Explain.Text = "拿著這條連結的人下一個動作就照新的設定。從不公開改成公開時，權限會變成只能檢視。";
        if (link.SignedIn) dialog.SignedInAccess.IsChecked = true;
        dialog.PathPanel.Visibility = Visibility.Collapsed;
        dialog.ExpiryPanel.Visibility = Visibility.Collapsed;
        dialog.PathBox.Text = link.Path;
        dialog.OkButton.Content = "儲存";
        if (link.Kind != "dir") dialog.EditRole.IsEnabled = false;
        if (link.Editable)
        {
            dialog.EditRole.IsChecked = true;
            if (link.QuotaBytes is { } quota) dialog.QuotaBox.Text = (quota / (double)GiB).ToString("0.##", CultureInfo.InvariantCulture);
        }
        if (dialog.ShowDialog() != true) return null;
        return new Answer(link.Path, null, dialog.Role, dialog._quotaBytes, dialog.Access);
    }

    private string Access => SignedInAccess.IsChecked == true ? "signed_in" : "public";

    /// <summary>公開的連結一定只能檢視：選公開時編輯的選項整個拿掉。</summary>
    private string Role => SignedInAccess.IsChecked == true && EditRole.IsChecked == true ? "editor" : "viewer";

    private void OnAccessChanged(object sender, RoutedEventArgs e)
    {
        if (PermissionPanel is null) return;
        PermissionPanel.Visibility = SignedInAccess.IsChecked == true && AccessPanel.Visibility == Visibility.Visible
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void OnRoleChanged(object sender, RoutedEventArgs e)
    {
        if (QuotaPanel is not null) QuotaPanel.IsEnabled = EditRole.IsChecked == true;
    }

    /// <summary>改既有連結的期限：從現在起算。</summary>
    public static Answer? AskExpiry(DependencyObject owner, string path)
    {
        var dialog = new LinkDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = $"改期限：/{path}";
        dialog.Explain.Text = "從現在起算。已經失效的連結改了期限之後，若沒有停用就會恢復可以用。";
        dialog.PathPanel.Visibility = Visibility.Collapsed;
        dialog.AccessPanel.Visibility = Visibility.Collapsed;
        dialog.PermissionPanel.Visibility = Visibility.Collapsed;
        dialog.PathBox.Text = path;
        dialog.OkButton.Content = "儲存";
        if (dialog.ShowDialog() != true) return null;
        return new Answer(path, dialog._days);
    }

    private void OnCustomFocus(object sender, KeyboardFocusChangedEventArgs e) => Custom.IsChecked = true;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (PathPanel.Visibility == Visibility.Visible && Inputs.CloudPath(PathBox.Text).Length == 0)
        {
            Ui.ShowError(this, "請填要建立連結的位置（不能對整個雲端資料夾建立連結）");
            return;
        }
        if (PermissionPanel.Visibility == Visibility.Visible && Role == "editor")
        {
            var text = QuotaBox.Text.Trim();
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gb)
                && !double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out gb)
                || double.IsNaN(gb) || gb < 0.01 || gb > 1000)
            {
                Ui.ShowError(this, "資料夾的上限要是 0.01 到 1000 之間的數字（單位 GB）");
                return;
            }
            _quotaBytes = (long)Math.Round(gb * GiB);
        }
        if (ExpiryPanel.Visibility != Visibility.Visible)
        {
            DialogResult = true;
            return;
        }
        if (Custom.IsChecked == true)
        {
            if (!int.TryParse(CustomDays.Text.Trim(), out var days) || days < 1 || days > 3650)
            {
                Ui.ShowError(this, "自訂的天數要是 1 到 3650 的整數");
                return;
            }
            _days = days;
        }
        else
        {
            _days = Days7.IsChecked == true ? 7 : Days90.IsChecked == true ? 90 : Never.IsChecked == true ? null : 30;
        }
        DialogResult = true;
    }
}
