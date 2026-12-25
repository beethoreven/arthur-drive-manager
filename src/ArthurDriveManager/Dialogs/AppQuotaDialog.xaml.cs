using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

/// <summary>一個程式的空間上限：0.01–1000 GB，或「不設上限」。允許從網際網路連的一定要設，那時沒有「不設上限」可以選。</summary>
public partial class AppQuotaDialog : Window
{
    private long? _quotaBytes;

    private AppQuotaDialog()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 問上限。按取消回傳 false；確定時 quotaBytes 是 null（不設上限）或位元組數。space 是現在的上限與用量。
    /// mandatory：一定要設（允許從網際網路連的程式）。
    /// </summary>
    public static bool Ask(DependencyObject owner, AppInfo app, AppSpace space, bool mandatory, out long? quotaBytes)
    {
        var dialog = new AppQuotaDialog { Owner = Window.GetWindow(owner) };
        dialog.Prompt.Text = $"程式 {app.Name}（{app.RootText}）\n現在用了 {Formatting.Bytes(space.UsedBytes)}。";
        if (mandatory)
        {
            dialog.Prompt.Text += "\n\n允許從網際網路連的程式一定要有上限：金鑰被別人拿走時，最多用掉這麼多，不會把整個阿舍雲塞滿。";
            dialog.NoLimit.Visibility = Visibility.Collapsed;
        }
        dialog.QuotaBox.Text = QuotaInput.FormatGb(space.QuotaBytes ?? QuotaInput.Suggest(space.UsedBytes));
        if (mandatory || space.QuotaBytes is not null) dialog.Limit.IsChecked = true;
        quotaBytes = null;
        if (dialog.ShowDialog() != true) return false;
        quotaBytes = dialog._quotaBytes;
        return true;
    }

    private void OnChoice(object sender, RoutedEventArgs e)
    {
        if (LimitPanel is null) return; // InitializeComponent 途中
        LimitPanel.IsEnabled = Limit.IsChecked == true;
        if (LimitPanel.IsEnabled) QuotaBox.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (Limit.IsChecked != true)
        {
            _quotaBytes = null;
            DialogResult = true;
            return;
        }
        if (QuotaInput.ParseGb(QuotaBox.Text) is not { } bytes)
        {
            Ui.ShowError(this, "上限要是 0.01 到 1000 之間的數字（單位 GB）");
            return;
        }
        _quotaBytes = bytes;
        DialogResult = true;
    }
}
