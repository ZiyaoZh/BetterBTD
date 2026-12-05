using Btd6.AutoVision;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;

namespace BetterBTD.Services.Tasks.AutoTasks;

internal sealed record GoldBalloonFilterAttempt(long Sequence, DateTimeOffset ClickedAt, string InitialCards)
{
    public static string CardSignature(VisionSnapshot vision) => string.Join("|", vision.Controls
        .Where(c => c.Id == "map")
        .OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X)
        .Select(c => c.InstanceId));

    public bool TryGetResult(GameUiSnapshot snapshot, out GameMapType map)
    {
        map = default;
        if (snapshot.State != GameUiStateId.MapSearch || snapshot.Vision is not { } vision ||
            snapshot.SourceFrameSequence <= Sequence || snapshot.CapturedAt <= ClickedAt ||
            CardSignature(vision) == InitialCards)
        {
            return false;
        }

        var candidates = new List<GameMapType>();
        foreach (var card in vision.Controls.Where(c => c.Id == "map" && c.CanClick))
        {
            if (!VisionGameElements.TryGetMap(card.InstanceId, out var recognized))
            {
                return false;
            }

            if (GameElementCatalog.Maps.Any(m => m.Type == recognized && m.Tier == MapDifficultyTier.Beginner))
            {
                candidates.Add(recognized);
            }
        }

        if (candidates.Count != 1)
        {
            return false;
        }

        map = candidates[0];
        return true;
    }
}
