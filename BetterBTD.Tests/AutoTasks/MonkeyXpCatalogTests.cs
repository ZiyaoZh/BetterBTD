using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;

namespace BetterBTD.Tests.AutoTasks;

public sealed class MonkeyXpCatalogTests
{
    [Fact]
    public void EveryTowerGetsItsOwnPlayableScript()
    {
        Assert.Equal(Enum.GetNames<MonkeyTowerType>(), MonkeyXpCatalog.Ids);
        var scriptIds = new HashSet<string>();
        foreach (var id in MonkeyXpCatalog.Ids)
        {
            var path = MonkeyXpCatalog.ScriptPath(id);
            Assert.True(Path.IsPathFullyQualified(path));
            var document = ScriptDocumentService.Instance.LoadCompatible(path).Document;
            Assert.True(scriptIds.Add(document.Metadata.ScriptId));
            Assert.Equal(id is "MonkeySub" or "MonkeyBuccaneer" ? "SpaPits" : "MonkeyMeadow", document.Metadata.Map);
            Assert.Equal("Quincy", document.Metadata.Hero);
            Assert.Equal("Easy", document.Metadata.Difficulty);
            Assert.Equal("Standard", document.Metadata.Mode);

            var commands = document.Instructions;
            Assert.Equal("Hero:Quincy", commands[0].SelectedMonkeyTower);
            Assert.All(commands.Skip(1).Take(2), command => Assert.Equal("PlayFastForward", command.NextRoundAction));
            Assert.Equal("Tower:BombShooter", commands[3].SelectedMonkeyTower);
            Assert.True(commands.Count >= 9);
            Assert.All(commands.Skip(4), command => Assert.Equal($"Tower:{id}", command.SelectedMonkeyTower));
            var placements = commands.Where(command => command.CommandType == nameof(ScriptCommandType.PlaceMonkey)).ToList();
            Assert.Equal(commands.Count - 2, placements.Count);
            Assert.Equal(placements.Select(command => command.MonkeyBindingId), document.MonkeyObjects.Select(obj => obj.BindingId));
            Assert.Equal(placements.Count, placements.DistinctBy(command => command.MonkeyObjectId).Count());

            for (var i = 0; i < placements.Count; i++)
            {
                var command = placements[i];
                Assert.True(command.PlacementDetectionEnabled);
                Assert.True(command.PlacementFailureAdjustmentEnabled);
                Assert.InRange(command.PositionX, 0, 1600);
                Assert.InRange(command.PositionY, 0, 1080);
                foreach (var other in placements.Take(i))
                {
                    var dx = command.PositionX - other.PositionX;
                    var dy = command.PositionY - other.PositionY;
                    Assert.True(dx * dx + dy * dy >= 65 * 65, $"Overlapping {id} placements at {i}.");
                }
            }
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("MonkeySub,MonkeyBuccaneer")]
    [InlineData("../DartMonkey")]
    public void ScriptPathRejectsUnknownIds(string id) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MonkeyXpCatalog.ScriptPath(id));
}
