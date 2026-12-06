using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Dialogs;

/// <summary>一筆可以編輯的分享的空間上限：預設「不設上限」，也可以設 0.01–1000 GB（跟連結的上限同一個範圍）。</summary>
public partial class ShareQuotaDialog : Window
{
    private long? _quotaBytes;

    private ShareQuotaDialog()
    {
        InitializeComponent();
    }

    /// <summary>問上限。按取消回傳 false；確定時 quotaBytes 是 null（不設上限）或位元組數。</summary>
    public static bool Ask(DependencyObject owner, ShareGroupInfo group, out long? quotaBytes)
    {
        var dialog = new ShareQuotaDialog { Owner = Window.GetWindow(owner) };
        dialog.Prompt.Text = $"{group.PathText}（{group.RoleText}，{group.MembersText}）" +
            (group.UsedBytes is { } used ? $"\n現在用了 {Formatting.Bytes(used)}。" : "");
        if (group.QuotaBytes is { } quota)
        {
            dialog.Limit.IsChecked = true;
            dialog.QuotaBox.Text = QuotaInput.FormatGb(quota);
        }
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
