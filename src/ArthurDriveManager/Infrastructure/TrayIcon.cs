using System.Windows;
using ArthurDriveManager.Core;
using Forms = System.Windows.Forms;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 右下角通知區域的圖示與選單。WPF 沒有內建，照官方的做法借用 Windows Forms 的 NotifyIcon。
/// 只能在 UI 執行緒上建立與更新。
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _status;
    private readonly Forms.ToolStripMenuItem _exit;

    public TrayIcon(Action open, Action exit)
    {
        _icon = new Forms.NotifyIcon { Icon = LoadIcon(), Text = Ui.AppTitle, Visible = true };
        var menu = new Forms.ContextMenuStrip();
        var openItem = new Forms.ToolStripMenuItem("打開阿舍雲管理", null, (_, _) => open())
        {
            Font = new System.Drawing.Font(Forms.Control.DefaultFont, System.Drawing.FontStyle.Bold),
        };
        _status = new Forms.ToolStripMenuItem("服務：啟動中") { Enabled = false };
        _exit = new Forms.ToolStripMenuItem("結束（雲端會停止）", null, (_, _) => exit());
        menu.Items.Add(openItem);
        menu.Items.Add(_status);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_exit);
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) open();
        };
    }

    public void Update(HostStatus status)
    {
        _status.Text = $"服務：{status.Text}";
        var text = $"阿舍雲：{status.Text}";
        // NotifyIcon 的提示文字最多 63 個字元
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void SetExiting()
    {
        _exit.Enabled = false;
        _status.Text = "正在停止阿舍雲服務…";
        _icon.Text = "阿舍雲：正在停止…";
    }

    public void Notify(string title, string text, bool warning = false) =>
        _icon.ShowBalloonTip(8000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    private static System.Drawing.Icon LoadIcon()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/AppIcon.ico"));
        if (resource is null) return System.Drawing.SystemIcons.Application;
        using var stream = resource.Stream;
        return new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
