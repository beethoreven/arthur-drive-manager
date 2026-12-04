using System.Windows;
using ArthurDriveManager.Core;
using ArthurDriveManager.Infrastructure;

namespace ArthurDriveManager.Pages;

public partial class AwakePage : PageBase
{
    private AwakeReport? _report;
    private string _loadedSchedule = "";

    public AwakePage(AppServices services) : base(services)
    {
        InitializeComponent();
    }

    public override async Task RefreshAsync()
    {
        var report = await LatestAsync(() => Admin.AwakeAsync());
        if (report is not null) Show(report, resetSchedule: false);
    }

    private void Show(AwakeReport report, bool resetSchedule)
    {
        _report = report;
        HoldText.Text = report.HoldText;
        var now = DateTimeOffset.UtcNow;
        var lines = new List<string>();
        if (report.CurrentWindowEnd is not null) lines.Add($"現在在時段內，這一段到 {Formatting.LocalTime(report.CurrentWindowEnd)}");
        if (report.KeepAwakeUntil > now) lines.Add($"保持清醒到 {Formatting.LocalTime(report.KeepAwakeUntil)}");
        if (report.SkipUntil > now) lines.Add($"已按「現在可以睡了」：到 {Formatting.LocalTime(report.SkipUntil)} 前不因時段撐住");
        if (report.Transfers > 0) lines.Add($"有 {report.Transfers} 個傳輸在進行，傳完才放手（最多撐 2 小時）");
        lines.Add(report.NextWake is null ? "不會自動叫醒電腦" : $"下一次叫醒電腦：{Formatting.LocalTime(report.NextWake)}");
        if (report.WakeSupported == false) lines.Add("⚠ 這台電腦不支援用計時器從睡眠叫醒：時段開始時電腦要本來就醒著");
        if (!report.Managed) lines.Add("服務的清醒管理還沒開始（雲端資料夾還沒準備好）");
        DetailText.Text = string.Join("\n", lines);
        ClearButton.IsEnabled = report.KeepAwakeUntil > now || report.SkipUntil > now;
        // 時段的輸入框裡有還沒儲存的修改時不蓋掉（例如視窗從右下角叫出來時會重新整理）。
        var text = Inputs.ScheduleText(report.Windows);
        if (resetSchedule || ScheduleBox.Text == _loadedSchedule) ScheduleBox.Text = text;
        _loadedSchedule = text;
    }

    private async void OnSaveSchedule(object sender, RoutedEventArgs e)
    {
        var windows = Inputs.ScheduleWindows(ScheduleBox.Text);
        if (windows.Count == 0
            && !Ui.Confirm(this, "不設任何時段？\n\n電腦不會再被自動叫醒；睡著的期間雲端不在線上，你的程式會先排隊。"))
        {
            return;
        }
        AwakeReport? report = null;
        if (await RunAsync(async () => report = await Admin.PutScheduleAsync(windows))) Show(report!, resetSchedule: true);
    }

    private void OnResetSchedule(object sender, RoutedEventArgs e)
    {
        if (_report is not null) ScheduleBox.Text = Inputs.ScheduleText(_report.Windows);
    }

    private async void OnKeepAwake(object sender, RoutedEventArgs e)
    {
        var time = UntilBox.Text.Trim().Replace('：', ':');
        if (time.Length == 0)
        {
            Ui.ShowError(this, "請填時間，例如 23:30");
            return;
        }
        await Apply(() => Admin.KeepAwakeUntilAsync(time));
    }

    private async void OnSleepNow(object sender, RoutedEventArgs e) => await Apply(() => Admin.SleepNowAsync());

    private async void OnClear(object sender, RoutedEventArgs e) => await Apply(() => Admin.ClearAwakeAsync());

    private async Task Apply(Func<Task<AwakeReport>> action)
    {
        AwakeReport? report = null;
        if (await RunAsync(async () => report = await action())) Show(report!, resetSchedule: false);
    }
}
