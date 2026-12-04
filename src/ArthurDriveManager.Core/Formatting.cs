using System.Globalization;

namespace ArthurDriveManager.Core;

/// <summary>大小與時間的顯示格式。大小的寫法跟服務的 rules.format_bytes 一致，兩邊看到的數字才對得上。</summary>
public static class Formatting
{
    private static readonly string[] Units = { "KB", "MB", "GB", "TB" };

    public static string Bytes(long count)
    {
        if (count < 1024) return $"{count} bytes";
        double value = count;
        foreach (var unit in Units)
        {
            value /= 1024;
            if (value < 1024 || unit == "TB")
            {
                // 跟 Python 的 f"{value:.1f}" 一樣：剛好在中間時取偶數（1280 bytes 是 1.2 KB，不是 1.3 KB）。
                // 除以 1024 不會有誤差，乘以 10 再四捨五入也是精確的，所以結果跟 Python 逐字相同。100 以上不帶小數。
                return value < 100
                    ? $"{Math.Round(value, 1, MidpointRounding.ToEven).ToString("0.0", CultureInfo.InvariantCulture)} {unit}"
                    : $"{Math.Round(value, 0, MidpointRounding.ToEven).ToString("0", CultureInfo.InvariantCulture)} {unit}";
            }
        }
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>換成這台電腦的時間：今天、昨天、明天只寫時間；今年的省略年份。</summary>
    public static string LocalTime(DateTimeOffset? value, string empty = "") =>
        LocalTime(value, empty, DateTime.Now, TimeZoneInfo.Local);

    public static string LocalTime(DateTimeOffset? value, string empty, DateTime now, TimeZoneInfo zone)
    {
        if (value is null) return empty;
        var local = TimeZoneInfo.ConvertTime(value.Value, zone).DateTime;
        var days = (local.Date - now.Date).Days;
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        return days switch
        {
            0 => $"今天 {time}",
            -1 => $"昨天 {time}",
            1 => $"明天 {time}",
            _ when local.Year == now.Year => $"{local.Month}/{local.Day} {time}",
            _ => $"{local.Year}/{local.Month}/{local.Day} {time}",
        };
    }
}
