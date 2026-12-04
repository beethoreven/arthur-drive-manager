using System.Windows;
using System.Windows.Input;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

public partial class LinkDialog : Window
{
    private int? _days = 30;

    private LinkDialog()
    {
        InitializeComponent();
    }

    /// <summary>失效的天數；Never 代表不會失效。</summary>
    public sealed record Answer(string Path, int? Days);

    /// <summary>建立新的連結：要問位置與期限。</summary>
    public static Answer? AskNew(DependencyObject owner, string path)
    {
        var dialog = new LinkDialog { Owner = Window.GetWindow(owner) };
        dialog.PathBox.Text = path;
        if (dialog.ShowDialog() != true) return null;
        return new Answer(Inputs.CloudPath(dialog.PathBox.Text), dialog._days);
    }

    /// <summary>改既有連結的期限：從現在起算。</summary>
    public static Answer? AskExpiry(DependencyObject owner, string path)
    {
        var dialog = new LinkDialog { Owner = Window.GetWindow(owner) };
        dialog.Heading.Text = $"改期限：/{path}";
        dialog.Explain.Text = "從現在起算。已經失效的連結改了期限之後，若沒有停用就會恢復可以用。";
        dialog.PathPanel.Visibility = Visibility.Collapsed;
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
            Ui.ShowError(this, "請填要公開的位置（不能公開整個雲端資料夾）");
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
