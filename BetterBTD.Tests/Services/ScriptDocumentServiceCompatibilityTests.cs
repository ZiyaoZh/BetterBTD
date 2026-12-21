using BetterBTD.Models.ScriptEditor;

namespace BetterBTD.Tests.Services;

public sealed class ScriptDocumentServiceCompatibilityTests
{
    [Fact]
    public void PlacementCycle_RoundTripsThroughEditorCloneAndOptimizedFile()
    {
        var editor = ScriptEditorInstructionService.Instance;
        var templates = editor.CreateInstructionLibrary().ToDictionary(t => t.Type);
        var place = editor.CreateInstructionInstance(templates[ScriptCommandType.PlaceMonkey], "", "", "");
        place.PositionX = 110;
        place.PositionY = 220;
        place.CoordinatePeriod = 3;
        place.AdditionalRows[0].X = 330;
        place.AdditionalRows[1].Y = 440;
        var clone = editor.CloneInstructionInstance(place);
        place.AdditionalRows[0].X = 0;
        place.CoordinatePeriod = 1;
        Assert.Null(place.AdditionalCoordinates);

        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.btd");
        try
        {
            var service = ScriptDocumentService.Instance;
            service.Save(path, new ScriptDocument { Instructions = editor.BuildInstructionDocuments([clone]) });
            var saved = Assert.Single(service.Load(path).Instructions);
            var restored = editor.CreateInstructionInstanceFromDocument(
                saved, new Dictionary<string, ScriptMonkeyObjectDocument>(), templates, "", "", "");
            Assert.Equal(3, restored.CoordinatePeriod);
            Assert.Equal(110, restored.PositionX);
            Assert.Equal(220, restored.PositionY);
            Assert.Equal(new PlacementCoordinate(330, 220), restored.AdditionalCoordinates?[0]);
            Assert.Equal(new PlacementCoordinate(110, 440), restored.AdditionalCoordinates?[1]);

            service.Save(path, new ScriptDocument { Instructions = editor.BuildInstructionDocuments([place]) });
            Assert.DoesNotContain("additionalCoordinates", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void LoadCompatible_CurrentScript_ReturnsCurrentSourceKindWithoutWarnings()
    {
        var service = ScriptDocumentService.Instance;
        var filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.btd");

        try
        {
            service.Save(filePath, new ScriptDocument
            {
                Instructions =
                [
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.Comment.ToString(),
                        CommentContent = "ok"
                    }
                ]
            });

            var result = service.LoadCompatible(filePath);
            var json = File.ReadAllText(filePath);

            Assert.Equal(ScriptDocumentSourceKind.Current, result.SourceKind);
            Assert.Empty(result.Warnings);
            Assert.DoesNotContain("\"name\"", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"category\"", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public void Save_ConsecutiveOptimizableInstructions_PersistsOptimizedScript()
    {
        var service = ScriptDocumentService.Instance;
        var filePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.btd");

        try
        {
            service.Save(filePath, new ScriptDocument
            {
                Instructions =
                [
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                        TargetMonkeyBindingId = "dart-bind",
                        TargetMonkeyObjectId = "DartMonkey:1",
                        UpgradePath = UpgradePathType.Top.ToString(),
                        UpgradeCount = 1,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                        TargetMonkeyBindingId = "dart-bind",
                        TargetMonkeyObjectId = "DartMonkey:1",
                        UpgradePath = UpgradePathType.Top.ToString(),
                        UpgradeCount = 2,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.NextRound.ToString(),
                        NextRoundAction = "SendNextRound",
                        NextRoundSendCount = 1,
                        IntervalToNextInstructionMs = 0
                    },
                    new ScriptInstructionDocument
                    {
                        CommandType = ScriptCommandType.NextRound.ToString(),
                        NextRoundAction = "SendNextRound",
                        NextRoundSendCount = 2,
                        IntervalToNextInstructionMs = 0
                    }
                ]
            });

            var loaded = service.Load(filePath);

            Assert.Equal(2, loaded.Instructions.Count);
            Assert.Equal(3, loaded.Instructions[0].UpgradeCount);
            Assert.Equal(3, loaded.Instructions[1].NextRoundSendCount);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }
}

