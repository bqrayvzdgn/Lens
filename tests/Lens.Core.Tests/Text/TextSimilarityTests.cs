using Lens.Core.Text;

namespace Lens.Core.Tests.Text;

public class TextSimilarityTests
{
    [Theory]
    [InlineData("Gather your things, traveler.", "Gather your things, traveler.", 1.0)]
    [InlineData("", "", 1.0)]
    [InlineData("abc", "", 0.0)]
    [InlineData("kitten", "sitting", 0.571)]
    public void Ratio_KnownPairs_ReturnsExpectedSimilarity(string a, string b, double expected)
    {
        Assert.Equal(expected, TextSimilarity.Ratio(a, b), precision: 3);
    }

    [Fact]
    public void AreSimilar_SingleOcrCharacterSlip_IsSimilar()
    {
        Assert.True(TextSimilarity.AreSimilar(
            "We can only cross the northern pass before dawn.",
            "We can only cross the northem pass before dawn.",
            threshold: 0.9));
    }

    [Fact]
    public void AreSimilar_DifferentDialogLine_IsNotSimilar()
    {
        Assert.False(TextSimilarity.AreSimilar(
            "We can only cross the northern pass before dawn.",
            "The king is dead. Long live the queen.",
            threshold: 0.9));
    }
}
