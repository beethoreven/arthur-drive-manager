using System.Windows;

namespace ArthurDriveManager.Infrastructure;

internal static class Sharing
{
    /// <summary>剛建好分享或公開連結：有網址就問要不要複製；還沒設定網頁網址就說明怎麼辦。</summary>
    public static void OfferCopy(DependencyObject owner, string? url, string done, string lead)
    {
        if (url is null)
        {
            Ui.ShowInfo(
                owner,
                done + "\n\n還沒設定網頁的網址，所以還沒有可以給對方的連結。到「設定」填好網頁網址之後，" +
                "可以在「分享」或「公開連結」頁複製。");
            return;
        }
        if (Ui.Confirm(owner, $"{done}\n\n{lead}\n{url}\n\n按「確定」複製網址。阿舍雲不會替你寄出，請自己傳給對方。"))
        {
            Ui.Copy(owner, url);
        }
    }
}
