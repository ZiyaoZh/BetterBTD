using System.Drawing;
using System.Text.Json;
using BetterBTD.Models.GameElements;
using Btd6.AutoVision;
using Xunit;

namespace BetterBTD.Tests.Vision;

public sealed class GameElementIdentityTests
{
    [Fact]
    public void EachRecognitionMapHasOneTaskIdentityInTheSameTier()
    {
        using var catalog = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "data", "map-catalog.json")));
        var unmatched = GameElementCatalog.Maps.ToDictionary(map => map.Type);
        foreach (var entry in catalog.RootElement.EnumerateArray())
        {
            var name = entry.GetProperty("name").GetString();
            Assert.True(VisionGameElements.TryGetMap(name, out var map), name);
            Assert.True(unmatched.Remove(map, out var definition), name);
            Assert.Equal(entry.GetProperty("tier").GetString(), definition!.Tier.ToString());
        }
        Assert.Empty(unmatched);
    }

    [Fact]
    public void StandardMedalsAreDifficultySpecificAndRedChimpsStillNeedsBlack()
    {
        var value = JsonSerializer.SerializeToElement(new { medals = new[] { "Easy", "CHIMPS（重试通关）" } });
        var card = new VisionControl("map", "Logs", Rectangle.Empty, "available", true, value);
        Assert.True(VisionGameElements.HasMedal(card, StageDifficulty.Easy, StageMode.Standard));
        Assert.False(VisionGameElements.HasMedal(card, StageDifficulty.Hard, StageMode.Standard));
        Assert.False(VisionGameElements.HasMedal(card, StageDifficulty.Hard, StageMode.CHIMPS));
    }
}
