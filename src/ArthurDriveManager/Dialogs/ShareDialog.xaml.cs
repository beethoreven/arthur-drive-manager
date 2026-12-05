using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

public partial class ShareDialog : Window
{
    private ShareDialog()
    {
        InitializeComponent();
        FormatHint.Text = ShareBatch.FormatHint;
    }

    /// <summary>Email：一個或好幾個信箱（半形逗號分隔），原樣交給服務檢查。</summary>
    public sealed record Answer(string Path, string Email, string Role);

    public static Answer? Ask(DependencyObject owner, string path)
    {
        var dialog = new ShareDialog { Owner = Window.GetWindow(owner) };
        dialog.PathBox.Text = path;
        dialog.Loaded += (_, _) => (path.Length == 0 ? dialog.PathBox : dialog.EmailBox).Focus();
        if (dialog.ShowDialog() != true) return null;
        return new Answer(
            Inputs.CloudPath(dialog.PathBox.Text),
            dialog.EmailBox.Text.Trim(),
            dialog.EditorRadio.IsChecked == true ? "editor" : "viewer");
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Inputs.CloudPath(PathBox.Text).Length == 0)
        {
            Ui.ShowError(this, "請填要分享的位置（不能分享整個雲端資料夾）");
            return;
        }
        if (!EmailBox.Text.Contains('@'))
        {
            Ui.ShowError(this, "請填對方的 Google 帳號");
            return;
        }
        DialogResult = true;
    }
}
