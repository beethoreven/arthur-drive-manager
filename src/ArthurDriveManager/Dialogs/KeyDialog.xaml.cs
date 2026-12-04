using System.Windows;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

public partial class KeyDialog : Window
{
    private KeyDialog()
    {
        InitializeComponent();
    }

    public static void Show(DependencyObject owner, string appName, string key, bool rotated)
    {
        var dialog = new KeyDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = rotated ? $"程式 {appName} 的新金鑰（舊的已經失效）" : $"程式 {appName} 的金鑰";
        dialog.KeyBox.Text = key;
        var profile = appName.Replace("\"", "");
        dialog.UsageBox.Text =
            $"python -m arthur_drive --profile \"{profile}\" setup --url https://<這台電腦的名稱>.<tailnet>.ts.net\n" +
            $"python -m arthur_drive --profile \"{profile}\" status\n\n" +
            "或在程式裡：Drive.from_profile(\"" + profile + "\")；也可以改用環境變數 ARTHUR_DRIVE_URL、ARTHUR_DRIVE_KEY 與 Drive.from_env()\n\n" +
            "不用 Python 的程式直接打 HTTP：每個請求帶 Authorization: Bearer <金鑰>，API 見服務 README 的「程式的 API」";
        dialog.Loaded += (_, _) =>
        {
            dialog.KeyBox.Focus();
            dialog.KeyBox.SelectAll();
        };
        dialog.ShowDialog();
    }

    private void OnCopy(object sender, RoutedEventArgs e) => Ui.Copy(this, KeyBox.Text);

    private void OnDone(object sender, RoutedEventArgs e) => DialogResult = true;
}
