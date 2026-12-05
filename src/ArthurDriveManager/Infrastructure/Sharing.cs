using System.Windows;

namespace ArthurDriveManager.Infrastructure;

internal static class Sharing
{
    /// <summary>剛建好分享或連結：有網址就問要不要複製；還沒設定網頁網址就說明怎麼辦。</summary>
    public static void OfferCopy(DependencyObject owner, string? url, string done, string lead)
    {
        if (url is null)
        {
            Ui.ShowInfo(
                owner,
                done + "\n\n還沒設定網頁的網址，所以還沒有可以給對方的連結。到「設定」填好網頁網址之後，" +
                "可以在「分享」或「連結」頁複製。");
            return;
        }
        if (Ui.Confirm(owner, $"{done}\n\n{lead}\n{url}\n\n按「確定」複製網址。阿舍雲不會替你寄出，請自己傳給對方。"))
        {
            Ui.Copy(owner, url);
        }
    }

    /// <summary>剛建好連結（公開或不公開）：說清楚拿到網址的人能做什麼，再問要不要複製。</summary>
    public static void OfferLinkCopy(DependencyObject owner, Core.LinkInfo link)
    {
        var expiry = link.ExpiresAt is null ? "不會到期" : $"{link.ExpiresText} 到期";
        var who = link.SignedIn ? "拿到這個網址、再用 Google 帳號登入的人" : "拿到這個網址的人不用登入";
        var lead = link.Editable
            ? $"{who}，就能看、下載、上傳、刪除（資料夾最多放 {Core.Formatting.Bytes(link.QuotaBytes ?? 0)}）："
            : $"{who}，就能看與下載：";
        var kind = link.SignedIn ? "不公開" : "公開";
        OfferCopy(owner, link.Url, $"已經建立 {link.PathText} 的{kind}連結（{expiry}）。", lead);
    }
}
