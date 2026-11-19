using Lens.Core.Text;

namespace Lens.Core.Tests.Text;

public class TextNormalizerTests
{
    [Theory]
    [InlineData("  Hello   world  ", "Hello world")]
    [InlineData("Line one\r\nline two", "Line one line two")]
    [InlineData("Tab\tseparated\n\nwords", "Tab separated words")]
    [InlineData("", "")]
    [InlineData("   \n\t ", "")]
    public void Normalize_WhitespaceVariants_CollapsesToSingleSpaces(string raw, string expected)
    {
        Assert.Equal(expected, TextNormalizer.Normalize(raw));
    }

    // Real OCR readings from NFS Heat while subtitles faded in and out (2026-11-18 log).
    [Theory]
    [InlineData("' Now get rid of that laptop so they can't track us!'", "Now get rid of that laptop so they can't track us!")]
    [InlineData("Uh, message sent! Haha! We did it! -", "Uh, message sent! Haha! We did it!")]
    [InlineData("Uh, message sent! Haha! We did it! •", "Uh, message sent! Haha! We did it!")]
    [InlineData("-Nowget rid of that laptop!-", "Nowget rid of that laptop!")]
    [InlineData("LUCAS: Now take us home.", "LUCAS: Now take us home.")]
    [InlineData("Wait...", "Wait...")]
    [InlineData("- | .", "")]
    public void Normalize_StrayMarksAtEdges_AreRemoved(string raw, string expected)
    {
        Assert.Equal(expected, TextNormalizer.Normalize(raw));
    }

    [Fact]
    public void Normalize_DecomposedUnicode_ReturnsComposedForm()
    {
        var decomposed = "ş"; // 's' + combining cedilla
        Assert.Equal("ş", TextNormalizer.Normalize(decomposed));
    }

    // Variants OCR produced for the same NFS Heat lines (2026-11-18 log).
    [Theory]
    [InlineData("Aw, I dunno...", "Aw, Idunno...")]
    [InlineData("Let's go right here.", "Let's go righthere.")]
    [InlineData("Throw a right.", "throw a right.")]
    [InlineData("Don’t hold back…", "Don't hold back...")]
    [InlineData("Good news – the League", "Good news - the League")]
    public void ToCacheKey_OcrVariantsOfTheSameLine_ShareOneKey(string a, string b)
    {
        Assert.Equal(TextNormalizer.ToCacheKey(a), TextNormalizer.ToCacheKey(b));
    }

    [Theory]
    [InlineData("Let's take a right.", "Let's take a left.")]
    [InlineData("You can win this.", "You can't win this.")]
    public void ToCacheKey_DifferentWords_GetDifferentKeys(string a, string b)
    {
        Assert.NotEqual(TextNormalizer.ToCacheKey(a), TextNormalizer.ToCacheKey(b));
    }

    [Fact]
    public void ToCacheKey_AppliedTwice_IsIdempotent()
    {
        var once = TextNormalizer.ToCacheKey("Don’t hold back – push it…");

        Assert.Equal(once, TextNormalizer.ToCacheKey(once));
    }

    [Fact]
    public void ToCacheKey_UppercaseI_UsesInvariantCultureNotTurkish()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            Assert.Equal("title", TextNormalizer.ToCacheKey("TITLE"));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
