using System.Collections;
using System.Globalization;

namespace ArthurDriveManager.Core;

/// <summary>
/// 名稱的排序：不分大小寫、全形半形，名稱裡的數字照數值排（「檔案2」在「檔案10」前面）。
/// 跟網頁的 sortEntries（Intl.Collator 的 numeric）同一套規則。
/// </summary>
public static class NaturalOrder
{
    private static readonly CompareInfo Culture = CultureInfo.GetCultureInfo("zh-TW").CompareInfo;

    private const CompareOptions Options =
        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth | CompareOptions.IgnoreKanaType;

    public static int Compare(string? a, string? b)
    {
        a ??= "";
        b ??= "";
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                var startA = i;
                var startB = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var numberA = a[startA..i].TrimStart('0');
                var numberB = b[startB..j].TrimStart('0');
                if (numberA.Length != numberB.Length) return numberA.Length < numberB.Length ? -1 : 1;
                var digits = string.CompareOrdinal(numberA, numberB);
                if (digits != 0) return digits < 0 ? -1 : 1;
                continue;
            }
            var endA = i;
            var endB = j;
            while (endA < a.Length && !char.IsAsciiDigit(a[endA])) endA++;
            while (endB < b.Length && !char.IsAsciiDigit(b[endB])) endB++;
            var text = Culture.Compare(a, i, endA - i, b, j, endB - j, Options);
            if (text != 0) return text < 0 ? -1 : 1;
            i = endA;
            j = endB;
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }
}

/// <summary>
/// 清單照某一欄排序（阿舍雲管理的每一頁共用）：
/// - 照實際的值排（大小、時間是數字與時間，不是畫面上的文字）；文字照 NaturalOrder。
/// - 空值（null、空字串，例如「還沒連線過」）不管遞增遞減都排最後。
/// - group 先分組、永遠遞增（檔案頁的資料夾一律在前面）；值相同時照 tieBreak 的名稱 A→Z，不跟著反過來（跟檔案總管一樣）。
/// </summary>
public sealed class ListOrder : IComparer, IComparer<object?>
{
    private readonly Func<object?, object?> _key;
    private readonly bool _descending;
    private readonly Func<object?, int>? _group;
    private readonly Func<object?, string?>? _tieBreak;

    public ListOrder(Func<object?, object?> key, bool descending, Func<object?, int>? group = null, Func<object?, string?>? tieBreak = null)
    {
        _key = key;
        _descending = descending;
        _group = group;
        _tieBreak = tieBreak;
    }

    public bool Descending => _descending;

    public int Compare(object? x, object? y)
    {
        if (_group is not null)
        {
            var groups = _group(x).CompareTo(_group(y));
            if (groups != 0) return groups;
        }
        var a = _key(x);
        var b = _key(y);
        var emptyA = IsEmpty(a);
        var emptyB = IsEmpty(b);
        if (emptyA != emptyB) return emptyA ? 1 : -1;
        if (!emptyA)
        {
            var result = CompareValues(a!, b!);
            if (result != 0) return _descending ? -result : result;
        }
        return _tieBreak is null ? 0 : NaturalOrder.Compare(_tieBreak(x), _tieBreak(y));
    }

    private static bool IsEmpty(object? value) => value is null || value is string { Length: 0 };

    private static int CompareValues(object a, object b)
    {
        if (a is string textA && b is string textB) return NaturalOrder.Compare(textA, textB);
        if (a.GetType() == b.GetType() && a is IComparable comparable) return Math.Sign(comparable.CompareTo(b));
        return NaturalOrder.Compare(Convert.ToString(a, CultureInfo.InvariantCulture), Convert.ToString(b, CultureInfo.InvariantCulture));
    }

    /// <summary>照這個順序排好一份新的清單（測試與不經過畫面的地方用）。</summary>
    public List<T> Sort<T>(IEnumerable<T> items)
    {
        var list = items.ToList();
        // List.Sort 不穩定：值完全相同時用原本的位置決定，畫面每次重新整理順序才不會跳來跳去。
        var indexed = list.Select((item, index) => (item, index)).ToList();
        indexed.Sort((p, q) =>
        {
            var result = Compare(p.item, q.item);
            return result != 0 ? result : p.index.CompareTo(q.index);
        });
        return indexed.Select(pair => pair.item).ToList();
    }
}
