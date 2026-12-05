using BetterBTD.Services.Tasks.CaptureAnalysis;
using OpenCvSharp;

namespace BetterBTD.Tests.Vision;

public sealed class AutoVisionFrameTests
{
    [Theory]
    [InlineData("insta-reward-zh.jpg", "skip_all")]
    [InlineData("insta-reward-en.jpg", "dismiss")]
    public void ReadsAvailableRewardAction(string fixture, string expectedAction)
    {
        using var bgr = OpenFixture(fixture);
        var snapshot = AutoVisionFrames.Read(bgr);
        Assert.Equal("reward", snapshot.PageId);
        Assert.Null(snapshot.PopupId);
        Assert.Contains(snapshot.Controls, control => control.Id == expectedAction && control.CanClick);
    }

    [Fact]
    public void ReadsEnglishHudFromFourChannelCapture()
    {
        using var bgr = OpenFixture("english-sandbox.png");
        using var bgra = new Mat();
        Cv2.CvtColor(bgr, bgra, ColorConversionCodes.BGR2BGRA);
        var snapshot = AutoVisionFrames.Read(bgra);
        Assert.Equal("battle", snapshot.PageId);
        var values = snapshot.Controls.ToDictionary(control => control.Id, control => control.Value);
        Assert.Equal(890L, values["lives"].GetInt64());
        Assert.Equal(1234567L, values["cash"].GetInt64());
        Assert.Equal(1, values["round"].GetProperty("current").GetInt32());
    }

    private static Mat OpenFixture(string name) =>
        Cv2.ImRead(Path.Combine(AppContext.BaseDirectory, "Vision", "Fixtures", name), ImreadModes.Color);
}
