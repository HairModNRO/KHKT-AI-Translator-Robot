using System.Text.Json;
using TranslatorProxy.Pipeline.Offline;

namespace TranslatorProxy.Tests;

public class PhraseBookTests
{
    public static IEnumerable<object[]> Cases() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "offline", "normalize_cases.json")))
            .RootElement.EnumerateArray()
            .Select(c => new object[] { c.GetProperty("in").GetString()!, c.GetProperty("out").GetString()! });

    [Theory]
    [MemberData(nameof(Cases))]
    public void Normalize_MatchesSharedVectors(string input, string expected) =>
        Assert.Equal(expected, PhraseText.Normalize(input));

    [Theory]
    [InlineData("abc", "abc", 1.0)]
    [InlineData("abcd", "abce", 0.75)]
    [InlineData("", "", 1.0)]
    [InlineData("abc", "", 0.0)]
    public void Similarity_IsOneMinusRelativeEditDistance(string a, string b, double expected) =>
        Assert.Equal(expected, PhraseText.Similarity(a, b), 3);

    static PhraseBook Book(double threshold = 0.9) => new(TestPhraseDb.Create(
        ("Xin chào", "Hello", 3.0),
        ("Xin chào", "Hi there", 1.0),
        ("Món này giá bao nhiêu?", "How much is this?", 3.0),
        ("Cảm ơn anh rất nhiều", "Thank you very much", 2.0)), threshold);

    [Fact]
    public void Exact_IgnoresCaseAndPunctuation_PicksHighestWeight()
    {
        using var b = Book();
        Assert.Equal(new PhraseMatch("Xin chào", "Hello", 1.0), b.Find("xin CHÀO!!", "vi"));
        Assert.Equal(4, b.Count);
    }

    [Fact]
    public void Exact_WorksFromEnglish()
    {
        using var b = Book();
        Assert.Equal("Món này giá bao nhiêu?", b.Find("How much is this", "en")!.Translation);
    }

    [Fact]
    public void Fuzzy_AboveThreshold_Matches()
    {
        using var b = Book();
        var m = b.Find("Món này giá bao nhiêu vậy", "vi");
        Assert.Null(m);
        var close = b.Find("Món này giá bao nhiu", "vi");
        Assert.NotNull(close);
        Assert.Equal("How much is this?", close!.Translation);
        Assert.InRange(close.Score, 0.9, 0.999);
    }

    [Fact]
    public void Fuzzy_BelowThreshold_ReturnsNull()
    {
        using var b = Book();
        Assert.Null(b.Find("Hôm nay trời đẹp quá", "vi"));
        Assert.Null(b.Find("", "vi"));
        Assert.Null(b.Find("?!", "vi"));
    }

    [Fact]
    public void LowerThreshold_AcceptsLooserMatch()
    {
        using var b = Book(0.75);
        Assert.Equal("How much is this?", b.Find("Món này giá bao nhiêu vậy", "vi")!.Translation);
    }

    [Fact]
    public void Fuzzy_RejectsDifferentNumberWords()
    {
        using var b = new PhraseBook(TestPhraseDb.Create(
            ("Bớt cho tôi còn ba mươi nghìn đồng được không", "Make it thirty thousand dong", 1.0),
            ("Nếu mua ba cái thì giảm bao nhiêu", "How much off for three", 1.0),
            ("Cho tôi mua hai cái này nhé", "I will take two of these", 1.0),
            ("I want three of these", "Tôi muốn ba cái này", 1.0)), 0.9);
        Assert.Null(b.Find("Bớt cho tôi còn bốn mươi nghìn đồng được không", "vi"));
        Assert.Null(b.Find("Nếu mua hai cái thì giảm bao nhiêu", "vi"));
        Assert.Null(b.Find("I want two of these", "en"));
        Assert.Equal("I will take two of these", b.Find("Cho tôi mua hai cái này nha", "vi")!.Translation);
    }

    [Fact]
    public void Fuzzy_RejectsDifferentNumbers_ButAcceptsSameNumbers()
    {
        using var b = new PhraseBook(TestPhraseDb.Create(("Món này giá 50 nghìn", "This costs 50 thousand", 1.0)), 0.9);
        Assert.Null(b.Find("Món này giá 40 nghìn", "vi"));
        Assert.Equal("This costs 50 thousand", b.Find("Món này giá 50 nghìn ạ", "vi")!.Translation);
        Assert.Equal(1.0, b.Find("món này giá 50 nghìn", "vi")!.Score);
    }

    [Fact]
    public void EmptyPhraseBook_NeverMatches() => Assert.Null(new EmptyPhraseBook().Find("Xin chào", "vi"));
}
