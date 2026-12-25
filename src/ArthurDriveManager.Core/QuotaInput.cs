using System.Globalization;

namespace ArthurDriveManager.Core;

/// <summary>資料夾上限的輸入（單位 GB，1 GB＝1024³ 位元組）：連結、分享與程式共用同一個範圍。</summary>
public static class QuotaInput
{
    public const long GiB = 1024L * 1024 * 1024;
    public const double MinGb = 0.01;
    public const double MaxGb = 1000;

    /// <summary>打的字轉成位元組；不是 0.01–1000 之間的數字回傳 null。小數點用「.」或系統的寫法都可以。</summary>
    public static long? ParseGb(string text)
    {
        text = text.Trim();
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var gb)
            && !double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out gb))
            return null;
        if (double.IsNaN(gb) || gb < MinGb || gb > MaxGb) return null;
        return (long)Math.Round(gb * GiB);
    }

    /// <summary>
    /// 第一次替程式設上限時先填的數字：至少 10 GB，已經用很多的給用量的四倍（蓋掉與刪掉的舊版在垃圾桶清掉之前也算），
    /// 整數 GB。
    /// </summary>
    public static long Suggest(long usedBytes) =>
        (long)Math.Clamp(Math.Ceiling(usedBytes * 4.0 / GiB), 10, MaxGb) * GiB;

    public static string FormatGb(long bytes) => (bytes / (double)GiB).ToString("0.##", CultureInfo.InvariantCulture);
}
