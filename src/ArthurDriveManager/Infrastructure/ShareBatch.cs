using System.Windows;
using ArthurDriveManager.Core;

namespace ArthurDriveManager.Infrastructure;

/// <summary>
/// 一次把好幾個人加進一筆分享（檔案頁「分享…」、分享頁「新增分享…」、「看細節…」的加人共用）：
/// 先請服務算好會怎樣、列給你確認，按確定才送出（服務在一個交易裡寫入，整批成功或整批不寫）。
/// </summary>
internal static class ShareBatch
{
    /// <summary>信箱的格式說明，寫在每個可以一次加好幾個人的地方。</summary>
    public const string FormatHint = "打信箱的開頭或名字，可以從人員清單選。可以一次加好幾個人：信箱之間用半形逗號「,」分隔，前後的空白與換行都可以，例如 a@gmail.com, b@gmail.com,c@gmail.com";

    /// <summary>回傳送出後的結果；按取消、或沒有要加的人時回傳 null。</summary>
    public static async Task<ShareBatchResult?> RunAsync(FrameworkElement owner, AdminClient admin, string path, string emails, string role)
    {
        ShareBatchResult? preview = null;
        if (!await Ui.RunAsync(owner, async () => preview = await admin.AddSharesAsync(path, emails, role, dryRun: true))) return null;
        var heading = $"/{path}（{Display.Role(role)}）";
        if (!preview!.HasChanges)
        {
            Ui.ShowInfo(owner, $"{heading}：沒有要加的人。\n\n{preview.Summary}".TrimEnd());
            return null;
        }
        if (!Ui.Confirm(owner, $"加進 {heading} 這一筆分享？\n\n{preview.Summary}\n\n按「確定」送出；格式不對、重複、已經在這一筆裡的不會加。"))
        {
            return null;
        }
        ShareBatchResult? done = null;
        if (!await Ui.RunAsync(owner, async () => done = await admin.AddSharesAsync(path, emails, role, dryRun: false))) return null;
        return done;
    }
}
