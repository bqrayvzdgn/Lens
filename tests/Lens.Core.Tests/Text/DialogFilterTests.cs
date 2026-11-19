using Lens.Core.Imaging;
using Lens.Core.Text;

namespace Lens.Core.Tests.Text;

public class DialogFilterTests
{
    // Every case below was read by OCR in a real NFS Heat session (2026-11-18 log).
    [Theory]
    [InlineData("ANA: Any news?")]
    [InlineData("ANA: Okay, got it.")]
    [InlineData("ROSHNI: Just be sure to make this stick. If you can take down those cops")]
    [InlineData("PLAYER: I'm sending you some software to unlock the laptop.")]
    [InlineData("ANA: Yes.")]
    [InlineData("We can only cross the northern pass before dawn.")]
    public void IsDialogLine_SubtitleLines_AreKept(string line)
    {
        Assert.True(DialogFilter.IsDialogLine(line));
    }

    [Theory]
    [InlineData("GAMZE")]
    [InlineData("GAMZE?")]
    [InlineData("HIGH")]
    [InlineData("SELECT ESC BACK ACCESSIBILITY o PARTY")]
    [InlineData("SETTINGS")]
    [InlineData("240 km/h")]
    [InlineData("")]
    public void IsDialogLine_PlatesHudAndMenus_AreDropped(string line)
    {
        Assert.False(DialogFilter.IsDialogLine(line));
    }

    [Fact]
    public void Combine_MixedLines_KeepsDialogWithUnionBoundsAndMedianHeight()
    {
        OcrLine[] lines =
        [
            new("GAMZE", new PixelRect(500, 10, 80, 20)),
            new("ROSHNI: Just be sure to make this stick.", new PixelRect(300, 100, 700, 30)),
            new("If you can take down those cops you'll be fine.", new PixelRect(320, 134, 640, 28)),
        ];

        var result = DialogFilter.Combine(lines);

        Assert.Equal("ROSHNI: Just be sure to make this stick. If you can take down those cops you'll be fine.", result.Text);
        Assert.Equal(new PixelRect(300, 100, 700, 62), result.Bounds);
        Assert.Equal(30, result.LineHeight);
    }

    // Real readings from NFS Heat (2026-11-18/19 logs).
    [Theory]
    [InlineData("Keep going.")]
    [InlineData("You're not messing around, huh?!")]
    [InlineData("Few years now. Used to be up in Aspen.")]
    [InlineData("Aw, I dunno...")]
    [InlineData("Eh, complicated…")]
    [InlineData("He said \"run!\"")]
    [InlineData("WAYNE: The track isn't far. Let's go.")]
    [InlineData("LUCAS: Got it")]
    public void IsPlausibleDialog_RealSubtitles_AreAccepted(string text)
    {
        Assert.True(DialogFilter.IsPlausibleDialog(text, requireSentenceEnd: true));
    }

    [Theory]
    [InlineData("Unlocked at REP Level")]
    [InlineData("Unlocked at REP Level Unlocked from High Heat Races")]
    [InlineData("Linkup, Rank Up, Gear up in NFS Unbi")]
    [InlineData("Yep, they")]
    [InlineData("Keep goingl")]
    public void IsPlausibleDialog_MenusAndHalfReadLines_AreRejected(string text)
    {
        Assert.False(DialogFilter.IsPlausibleDialog(text, requireSentenceEnd: true));
    }

    [Theory]
    [InlineData("Welcome back! I know QlßCilåééåilftRéåSy to find.")]
    [InlineData("Now get rid of thatÄaptop so they can't track us!")]
    [InlineData("Yåu been workin' on that car, huh?")]
    public void IsPlausibleDialog_OcrGarbageWithNonAsciiLetters_IsRejected(string text)
    {
        Assert.False(DialogFilter.IsPlausibleDialog(text, requireSentenceEnd: false));
    }

    [Fact]
    public void IsPlausibleDialog_SentenceEndCheckOff_AcceptsUnpunctuatedSubtitle()
    {
        Assert.True(DialogFilter.IsPlausibleDialog("We ride at dawn", requireSentenceEnd: false));
    }

    [Fact]
    public void Combine_MenuTooltipOffToTheSide_IsDropped()
    {
        // 1536 px capture area (80% of a 1920 px window). NFS Heat pause menu: subtitle-like tip on the right.
        OcrLine[] lines =
        [
            new("Subscribe to Origin Access Great Games. Early Trials. Extra Savings.", new PixelRect(1000, 40, 420, 60)),
        ];

        var result = DialogFilter.Combine(lines, areaWidth: 1536, centerTolerance: 0.15);

        Assert.Same(RecognizedText.Empty, result);
    }

    [Fact]
    public void Combine_CenteredSubtitleNextToSideText_KeepsOnlyTheSubtitle()
    {
        OcrLine[] lines =
        [
            new("You expect Mercer's buddies to play fair?", new PixelRect(468, 120, 600, 34)),
            new("Press any key to skip this scene", new PixelRect(1200, 160, 300, 20)),
        ];

        var result = DialogFilter.Combine(lines, areaWidth: 1536, centerTolerance: 0.15);

        Assert.Equal("You expect Mercer's buddies to play fair?", result.Text);
    }

    [Fact]
    public void Combine_ToleranceHalf_DisablesTheCenterCheck()
    {
        OcrLine[] lines = [new("Left aligned subtitle text here.", new PixelRect(0, 0, 300, 30))];

        var result = DialogFilter.Combine(lines, areaWidth: 1536, centerTolerance: 0.5);

        Assert.Equal("Left aligned subtitle text here.", result.Text);
    }

    [Fact]
    public void Combine_OnlyNoise_ReturnsEmpty()
    {
        var result = DialogFilter.Combine([new OcrLine("HIGH", new PixelRect(0, 0, 40, 20))]);

        Assert.Same(RecognizedText.Empty, result);
    }
}
