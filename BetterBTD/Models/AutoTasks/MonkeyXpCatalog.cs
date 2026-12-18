using BetterBTD.Helpers;
using BetterBTD.Services.ChildSession;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using static BetterBTD.Models.GameElements.MonkeyTowerType;

namespace BetterBTD.Models.AutoTasks;

public static class MonkeyXpCatalog
{
    public static IReadOnlyList<string> Ids { get; } = Array.AsReadOnly(Enum.GetNames<MonkeyTowerType>());

    public static string MapId(string id) => ParseTower(id) is MonkeySub or MonkeyBuccaneer
        ? nameof(GameMapType.SpaPits)
        : nameof(GameMapType.MonkeyMeadow);

    private static MonkeyTowerType ParseTower(string id) => Ids.Contains(id, StringComparer.Ordinal)
        ? Enum.Parse<MonkeyTowerType>(id)
        : throw new ArgumentOutOfRangeException(nameof(id));

    public static string ScriptPath(string id)
    {
        var script = CreateScript(id);
        if (ChildSessionRuntimeState.IsChildSession)
        {
            // Child sessions can run scripts but cannot write the shared User directory.
            var cache = Path.Combine(Path.GetTempPath(), "BetterBTD", ChildSessionRuntimeState.LogSessionDirectoryName, "MonkeyXp");
            Directory.CreateDirectory(cache);
            var local = Path.Combine(cache, $"{id}.btd");
            File.WriteAllText(local, ScriptDocumentService.Serialize(script));
            return local;
        }

        var path = UserDataPathHelper.ResolveUserDataFilePath("MonkeyXp", "BuiltIn", $"{id}.btd");
        ScriptDocumentService.Instance.Save(path, script);
        return path;
    }

    internal static ScriptDocument CreateScript(string id)
    {
        var tower = ParseTower(id);
        var water = tower is MonkeySub or MonkeyBuccaneer;
        var script = new ScriptDocument
        {
            Metadata = new ScriptMetadataDocument
            {
                ScriptId = $"MonkeyXp.{id}",
                Map = MapId(id),
                Difficulty = nameof(StageDifficulty.Easy),
                Mode = nameof(StageMode.Standard),
                Hero = nameof(HeroType.Quincy)
            }
        };

        // Start the round before buying the cannon. Without double cash the opening
        // balance only covers Quincy. Detected placements wait until affordable.
        Place("Hero:Quincy", water ? (654, 321) : (732, 535));
        for (var i = 0; i < 2; i++)
        {
            script.Instructions.Add(new ScriptInstructionDocument
            {
                CommandType = nameof(ScriptCommandType.NextRound),
                NextRoundAction = "PlayFastForward",
                NextRoundSendCount = 1,
                IntervalToNextInstructionMs = 350
            });
        }

        Place(nameof(BombShooter), water ? (592, 658) : (473, 532));
        foreach (var point in Positions(tower))
            Place(id, point);
        return script;

        void Place(string name, (int X, int Y) point)
        {
            var selection = name.StartsWith("Hero:", StringComparison.Ordinal) ? name : $"Tower:{name}";
            var order = script.MonkeyObjects.Count + 1;
            var instance = script.MonkeyObjects.Count(obj => obj.SelectionCode == selection) + 1;
            var obj = new ScriptMonkeyObjectDocument
            {
                BindingId = $"MonkeyXp.{id}.{order}",
                ObjectId = $"{name}:{instance}",
                PlacementOrder = order,
                SelectionCode = selection
            };
            script.MonkeyObjects.Add(obj);
            script.Instructions.Add(new ScriptInstructionDocument
            {
                CommandType = nameof(ScriptCommandType.PlaceMonkey),
                SelectedMonkeyTower = selection,
                MonkeyBindingId = obj.BindingId,
                MonkeyObjectId = obj.ObjectId,
                PositionX = point.X,
                PositionY = point.Y,
                PlacementDetectionEnabled = true,
                PlacementFailureAdjustmentEnabled = true,
                IntervalToNextInstructionMs = 160
            });
        }
    }

    // Limit the number of purchases for normal income, leaving a margin before
    // round 40. The placing handler performs the actual cash/availability check.
    private static IEnumerable<(int X, int Y)> Positions(MonkeyTowerType tower)
    {
        if (tower is MonkeyBuccaneer or MonkeySub)
            return Pools(tower == MonkeySub ? 77 : 86).Take(tower == MonkeySub ? 32 : 26);

        if (tower is BananaFarm or HeliPilot or MonkeyAce)
        {
            (int, int)[] pads =
            [
                (383, 287), (955, 208), (1390, 561), (161, 686),
                (991, 945), (1190, 962), (446, 978), (1390, 768), (1390, 323)
            ];
            return pads.Take(tower switch { BananaFarm => 9, HeliPilot => 8, _ => 9 });
        }

        var (spacing, count) = tower switch
        {
            DartMonkey => (67, 64),
            BoomerangMonkey => (78, 39),
            BombShooter => (82, 35),
            TackShooter => (68, 45),
            IceMonkey => (77, 28),
            GlueGunner => (69, 49),
            Desperado => (78, 34),
            SniperMonkey => (69, 39),
            MortarMonkey => (100, 17),
            DartlingGunner => (93, 15),
            WizardMonkey => (76, 33),
            SuperMonkey => (99, 5),
            NinjaMonkey => (74, 27),
            Alchemist => (79, 24),
            Druid => (78, 32),
            MerMonkey => (82, 24),
            Skywarden => (98, 12),
            SpikeFactory => (98, 13),
            MonkeyVillage => (121, 10),
            EngineerMonkey => (79, 31),
            BeastHandler => (79, 40),
            Bloonscrapper => (100, 12),
            _ => throw new ArgumentOutOfRangeException(nameof(tower))
        };
        return Meadow(spacing).Take(count);
    }

    private static IEnumerable<(int X, int Y)> Meadow(int spacing)
    {
        // The central strips are too narrow for the larger footprints.
        if (spacing <= 82)
        {
            yield return (474, 371);
            yield return (963, 529);
            yield return (685, 330);
            yield return (411, 735);
            yield return (649, 534);
            yield return (822, 534);
            yield return (389, 532);
            yield return (305, 532);
            yield return (879, 692);
            yield return (790, 693);
            yield return (697, 696);
            yield return (1144, 457);
            yield return (1144, 543);
            yield return (1144, 629);
        }
        else if (spacing <= 100)
        {
            yield return (685, 330);
            yield return (411, 735);
            yield return (932, 228);
        }

        // Rows start next to the path and extend out into the surrounding grass.
        foreach (var (x, y, end) in new[]
        {
            (431, 284, 490), (1314, 444, 1530), (870, 890, 1280),
            (110, 354, 346), (125, 568, 221), (686, 102, 960),
            (1120, 232, 1430), (115, 754, 205), (241, 948, 594),
            (1314, 581, 1480), (180, 210, 359), (858, 1000, 1240),
            (1334, 716, 1470), (145, 879, 196)
        })
        {
            for (var px = x; px <= end; px += spacing)
                yield return (px, y);
        }
    }

    private static IEnumerable<(int X, int Y)> Pools(int spacing)
    {
        foreach (var (x, y) in new[] { (840, 575), (465, 458), (1220, 472), (1068, 891), (600, 904), (843, 201) })
        {
            yield return (x, y);
            for (var i = 0; i < 6; i++)
            {
                var angle = i * Math.PI / 3;
                yield return (x + (int)Math.Round(spacing * Math.Cos(angle)),
                    y + (int)Math.Round(spacing * Math.Sin(angle)));
            }
        }
    }
}
