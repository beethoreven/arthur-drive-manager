using ArthurDriveManager.Core;

namespace ArthurDriveManager.Core.Tests;

[TestClass]
public sealed class PersonSuggestTests
{
    private static PersonInfo Person(string email, string? google = null, string? own = null, bool owner = false, bool disabled = false) =>
        new(email, google, owner, disabled, null, [], [], DisplayName: own, Label: own ?? google ?? email);

    private static readonly PersonInfo[] People =
    [
        Person("me@gmail.com", "擁有者", owner: true),
        Person("ray@gmail.com", "Ray Chen"),
        Person("rita@gmail.com", own: "芮塔"),
        Person("bob@gmail.com", "Robert"),
        Person("123abc@gmail.com"),
        Person("ming@gmail.com", "Ming", own: "明華"),
        Person("xiao@gmail.com", own: "小明"),
        Person("old@gmail.com", own: "明哥", disabled: true),
    ];

    private static List<string> Emails(string text, int? caret = null) =>
        PersonSuggest.Find(People, text, caret ?? text.Length).Select(s => s.Email).ToList();

    [TestMethod]
    public void Segment_is_between_the_commas_around_the_caret()
    {
        const string text = "a@x.com, bo ,\n c";
        Assert.AreEqual(new PersonSuggest.Segment(0, 7, "a@x.com"), PersonSuggest.SegmentAt(text, 3));
        Assert.AreEqual(new PersonSuggest.Segment(8, 4, "bo"), PersonSuggest.SegmentAt(text, 10));
        Assert.AreEqual(new PersonSuggest.Segment(13, 3, "c"), PersonSuggest.SegmentAt(text, text.Length));
        Assert.AreEqual("", PersonSuggest.SegmentAt("a@x.com, ", 9).Text, "剛打完逗號時，這一段是空的");
    }

    [TestMethod]
    public void English_matches_the_start_of_the_email_or_an_english_name_ignoring_case()
    {
        CollectionAssert.AreEquivalent(new[] { "ray@gmail.com", "rita@gmail.com", "bob@gmail.com" }, Emails("R"),
            "ray、rita 是信箱開頭，bob 的 Google 名字是 Robert");
        CollectionAssert.AreEquivalent(new[] { "ray@gmail.com" }, Emails("ray"));
        CollectionAssert.AreEquivalent(new[] { "123abc@gmail.com" }, Emails("12"), "數字也一樣比信箱開頭");
        CollectionAssert.AreEquivalent(new[] { "ming@gmail.com" }, Emails("mi"), "信箱與 Google 名字 Ming 都是同一個人，只列一次");
        Assert.AreEqual(0, Emails("ita").Count, "不比中間的字");
        Assert.AreEqual(0, Emails("").Count);
    }

    [TestMethod]
    public void Chinese_matches_only_the_start_of_a_name()
    {
        CollectionAssert.AreEquivalent(new[] { "ming@gmail.com", "old@gmail.com" }, Emails("明"),
            "明華、明哥是開頭；小明不是");
        CollectionAssert.AreEquivalent(new[] { "rita@gmail.com" }, Emails("芮"), "擁有者設的名字");
        Assert.AreEqual(0, Emails("Ray陳").Count, "有中文就當成名字比，Ray Chen 不是這樣開頭");
        Assert.AreEqual(0, Emails("擁").Count, "不列擁有者");
    }

    [TestMethod]
    public void Disabled_people_are_listed_with_a_mark_and_typed_emails_are_not_listed_again()
    {
        var old = PersonSuggest.Find(People, "明哥", 2).Single();
        Assert.IsTrue(old.Disabled);
        Assert.AreEqual("（已停用）", old.StatusText);
        Assert.AreEqual("明哥", old.NameText);
        CollectionAssert.AreEquivalent(new[] { "rita@gmail.com", "bob@gmail.com" }, Emails("ray@gmail.com, r"));
    }

    [TestMethod]
    public void Apply_replaces_only_the_segment_at_the_caret()
    {
        Assert.AreEqual(("ray@gmail.com, ", 15), PersonSuggest.Apply("R", 1, "ray@gmail.com"));
        Assert.AreEqual(("a@x.com, ray@gmail.com, ", 24), PersonSuggest.Apply("a@x.com, ra", 11, "ray@gmail.com"));
        Assert.AreEqual(("a@x.com, 明華@x.com, c@x.com", 17),
            PersonSuggest.Apply("a@x.com,明, c@x.com", 9, "明華@x.com"), "中間那段換掉，逗號與後面不動");
        Assert.AreEqual(("ming@gmail.com, b@x.com", 14), PersonSuggest.Apply("明華 , b@x.com", 2, "ming@gmail.com"));
    }

    [TestMethod]
    public void Names_typed_without_picking_are_resolved_before_sending()
    {
        var (text, problems) = PersonSuggest.ResolveNames("a@x.com, 明華,\n小明 , Ray Chen", People);
        Assert.AreEqual("a@x.com, ming@gmail.com, xiao@gmail.com, Ray Chen", text,
            "只有中文的段落會換；英文名字照樣交給服務，格式不對會在確認畫面列出");
        Assert.AreEqual(0, problems.Count);

        var twins = People.Append(Person("ming2@gmail.com", own: "明華")).ToArray();
        (_, problems) = PersonSuggest.ResolveNames("明華, 阿土", twins);
        Assert.AreEqual(2, problems.Count);
        StringAssert.Contains(problems[0], "有 2 個人");
        StringAssert.Contains(problems[1], "沒有這個名字");
        Assert.AreEqual(1, PersonSuggest.ResolveNames("擁有者", People).Problems.Count, "擁有者不能分享給自己");
    }
}
