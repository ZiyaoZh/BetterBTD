internal abstract class ControlContainer(string id)
{
    public string Id { get; } = id;
    private IReadOnlyList<GameControl>? controls;
    public IReadOnlyList<GameControl> Controls => LazyInitializer.EnsureInitialized(ref controls, DefineControls);

    protected abstract IReadOnlyList<GameControl> DefineControls();

    public IEnumerable<ObservedControl> Observe(Detection detection)
    {
        if (detection.ActiveContainer != this)
            yield break;
        foreach (var visual in detection.Controls)
        {
            var control = Controls.FirstOrDefault(control => control.Matches(visual));
            if (control is not null)
                yield return control.Read(visual);
        }
    }
}

internal enum NavigationRole { GraphNode, FixedAction }

internal abstract class GamePage(string id) : ControlContainer(id)
{
    public virtual Button? FixedAction => null;
    public NavigationRole NavigationRole => FixedAction is null ? NavigationRole.GraphNode : NavigationRole.FixedAction;
    protected virtual IReadOnlyList<GamePopup> DeclaredPopups => [];
    public virtual IReadOnlyList<GamePopup> Popups =>
        [GamePopups.RaceResults, GamePopups.BossRushResults, GamePopups.BossResults, GamePopups.DlcOffer, .. DeclaredPopups];
    public virtual bool MatchesProfile(ProfileDefinition profile, byte[] frame, Bitmap bitmap) => true;
}
