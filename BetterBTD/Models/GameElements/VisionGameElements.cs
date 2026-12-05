using System.Text.Json;
using Btd6.AutoVision;

namespace BetterBTD.Models.GameElements;

/// <summary>Resolves AutoVision controls to the identities used in scripts and task bindings.</summary>
internal static class VisionGameElements
{
    private static readonly Dictionary<string, GameMapType> Maps = CreateMapIndex();
    private static readonly Lazy<Dictionary<GameMapType, string>> CatalogNames = new(ReadCatalogNames);

    public static string MapName(GameMapType map) => CatalogNames.Value[map];

    private static Dictionary<GameMapType, string> ReadCatalogNames()
    {
        using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "data", "map-catalog.json"));
        using var catalog = JsonDocument.Parse(stream);
        var names = new Dictionary<GameMapType, string>();
        foreach (var entry in catalog.RootElement.EnumerateArray())
        {
            if (entry.GetProperty("name").GetString() is string name && TryGetMap(name, out var map))
                names.Add(map, name);
        }
        return names;
    }

    private static Dictionary<string, GameMapType> CreateMapIndex()
    {
        var result = Enum.GetValues<GameMapType>().ToDictionary(map => map.ToString(), StringComparer.OrdinalIgnoreCase);
        result.Add("ThreeMinesRound", GameMapType.ThreeMilesRound);
        result.Add("KartsNDarts", GameMapType.KartMonkey);
        result.Add("DarkDungeons", GameMapType.DarkDungeon);
        result.Add("MushroomGrotto", GameMapType.MushroomGortto);
        return result;
    }

    public static bool TryGetMap(string? instanceId, out GameMapType map) =>
        Maps.TryGetValue(new string((instanceId ?? "").Where(char.IsLetterOrDigit).ToArray()), out map);

    public static string HeroId(HeroType hero) => JsonNamingPolicy.CamelCase.ConvertName(hero.ToString());

    public static string ModeId(StageMode mode) => mode == StageMode.AlternateBloonsRounds
        ? "alternateRounds"
        : JsonNamingPolicy.CamelCase.ConvertName(mode.ToString());

    public static bool HasMedal(VisionControl card, StageDifficulty difficulty, StageMode mode)
    {
        if (card.Value.ValueKind != JsonValueKind.Object ||
            !card.Value.TryGetProperty("medals", out var medals) || medals.ValueKind != JsonValueKind.Array)
            return false;

        var expected = mode switch
        {
            StageMode.Standard => difficulty.ToString(),
            StageMode.PrimaryOnly => "Primary Only",
            StageMode.MilitaryOnly => "Military Only",
            StageMode.MagicOnly => "Magic Monkeys Only",
            StageMode.DoubleHpMoabs => "Double HP MOABs",
            StageMode.HalfCash => "Half Cash",
            StageMode.AlternateBloonsRounds => "Alternate Bloons Rounds",
            StageMode.CHIMPS => "CHIMPS（无重试）",
            _ => mode.ToString()
        };
        return medals.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.ValueEquals(expected));
    }
}
