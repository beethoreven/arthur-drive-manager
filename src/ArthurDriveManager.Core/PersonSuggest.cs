namespace ArthurDriveManager.Core;

/// <summary>
/// 分享時從人員清單找人：信箱框裡游標所在的那一段（信箱之間用半形逗號分隔）拿來比對。
/// 這一段只有英文、數字與信箱用的符號時，比信箱開頭與名字開頭（不分大小寫）；
/// 有中文（任何非 ASCII 的字）時一定是名字，只比名字開頭。
/// 名字有兩個來源：擁有者設的名字與 Google 登入時拿到的名字，兩個都比。
/// </summary>
public static class PersonSuggest
{
    public const int MaxSuggestions = 8;

    /// <summary>框裡的一段：從 Start 起 Length 個字（不含逗號），Text 是去掉前後空白的內容。</summary>
    public sealed record Segment(int Start, int Length, string Text);

    /// <summary>清單裡的一個人。</summary>
    public sealed record Suggestion(string Email, string? Name, bool Disabled)
    {
        public string NameText => string.IsNullOrEmpty(Name) ? "" : Name;
        /// <summary>名字與信箱之間的空白；沒有名字時不留，信箱靠左對齊。</summary>
        public string Gap => string.IsNullOrEmpty(Name) ? "" : "  ";
        public string StatusText => Disabled ? "（已停用）" : "";
    }

    /// <summary>游標所在的那一段：前一個逗號之後到下一個逗號之前。</summary>
    public static Segment SegmentAt(string text, int caret)
    {
        text ??= "";
        caret = Math.Clamp(caret, 0, text.Length);
        var start = caret == 0 ? 0 : text.LastIndexOf(',', caret - 1) + 1;
        var end = text.IndexOf(',', caret);
        if (end < 0) end = text.Length;
        return new Segment(start, end - start, text[start..end].Trim());
    }

    /// <summary>每一段（去掉前後空白，空的不算）。</summary>
    public static IReadOnlyList<string> Parts(string text) =>
        (text ?? "").Split(',').Select(part => part.Trim()).Where(part => part.Length > 0).ToList();

    /// <summary>有任何非 ASCII 的字（中文）＝這一段是名字。</summary>
    public static bool IsName(string text) => text.Any(c => c > 0x7F);

    public static IReadOnlyList<Suggestion> Find(IEnumerable<PersonInfo> people, string text, int caret)
    {
        var segment = SegmentAt(text, caret);
        var typed = segment.Text;
        if (typed.Length == 0) return [];
        // 框裡其他段已經打好的信箱不再列出（游標所在的這一段本身不算）
        var others = Parts(text.Remove(segment.Start, segment.Length))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var byName = IsName(typed);
        return people
            .Where(person => !person.Owner && !others.Contains(person.Email))
            .Where(person => byName
                ? Names(person).Any(name => name.StartsWith(typed, StringComparison.OrdinalIgnoreCase))
                : person.Email.StartsWith(typed, StringComparison.OrdinalIgnoreCase)
                  || Names(person).Any(name => name.StartsWith(typed, StringComparison.OrdinalIgnoreCase)))
            .Select(person => new Suggestion(person.Email, ShownName(person), person.Disabled))
            .OrderBy(s => string.IsNullOrEmpty(s.Name) ? s.Email : s.Name, Comparer<string>.Create(NaturalOrder.Compare))
            .ThenBy(s => s.Email, StringComparer.OrdinalIgnoreCase)
            .Take(MaxSuggestions)
            .ToList();
    }

    /// <summary>把游標所在的那一段換成信箱，後面補「, 」方便接著打；回傳新的內容與游標位置。</summary>
    public static (string Text, int Caret) Apply(string text, int caret, string email)
    {
        text ??= "";
        var segment = SegmentAt(text, caret);
        var before = text[..segment.Start];
        var after = text[(segment.Start + segment.Length)..];
        // 不是第一段時，逗號後面留一個空白
        var lead = segment.Start > 0 ? " " : "";
        if (after.StartsWith(','))
        {
            var replaced = before + lead + email + after;
            return (replaced, (before + lead + email).Length);
        }
        var result = before + lead + email + ", " + after.TrimStart();
        return (result, (before + lead + email + ", ").Length);
    }

    /// <summary>
    /// 送出前：還有打了名字、沒從清單選的段落時，名字完全相同而且只有一個人，就換成他的信箱。
    /// 找不到或同名不只一個時，Problems 寫明是哪一段、為什麼，這時不要送出。
    /// </summary>
    public static (string Text, IReadOnlyList<string> Problems) ResolveNames(string text, IEnumerable<PersonInfo> people)
    {
        var candidates = people.Where(person => !person.Owner).ToList();
        var problems = new List<string>();
        var parts = Parts(text).Select(part =>
        {
            if (!IsName(part)) return part;
            var matches = candidates
                .Where(person => Names(person).Any(name => string.Equals(name, part, StringComparison.OrdinalIgnoreCase)))
                .Select(person => person.Email)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (matches.Count == 1) return matches[0];
            problems.Add(matches.Count == 0
                ? $"「{part}」：人員清單裡沒有這個名字"
                : $"「{part}」：有 {matches.Count} 個人叫這個名字（{string.Join("、", matches)}），請從清單選");
            return part;
        }).ToList();
        return (string.Join(", ", parts), problems);
    }

    private static IEnumerable<string> Names(PersonInfo person) =>
        new[] { person.DisplayName, person.Name }
            .Select(name => (name ?? "").Trim())
            .Where(name => name.Length > 0 && !string.Equals(name, person.Email, StringComparison.OrdinalIgnoreCase));

    /// <summary>清單上顯示的名字：擁有者設的 > Google 的；都沒有就空白（只顯示信箱）。</summary>
    private static string? ShownName(PersonInfo person) => Names(person).FirstOrDefault();
}
