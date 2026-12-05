internal class BasicPage(string id, params GameControl[] controls) : GamePage(id)
{
    protected override IReadOnlyList<GameControl> DefineControls() => controls;
}

internal sealed class RewardPage() : GamePage("reward")
{
    public override Button FixedAction { get; } = new("dismiss", "点击任意位置继续");
    public Button SkipAll { get; } = new("skip_all", "跳过全部");
    public Button Ok { get; } = new("ok", "OK");
    protected override IReadOnlyList<GameControl> DefineControls() => [FixedAction, SkipAll, Ok];

    public Detection Read(Bitmap image, string name, List<VisualControl> visible)
    {
        if (visible.Any(Ok.Matches))
            return new(Id, name, visible.ToArray());

        Color Pixel(int x, int y) => image.GetPixel(x * image.Width / Area.ReferenceWidth, y * image.Height / Area.ReferenceHeight);
        bool RedRibbon(int x)
        {
            var color = Pixel(x, 348);
            return color.R > 95 && color.R > 2 * color.G && color.R > 2 * color.B;
        }
        // The wide summary ribbon can appear before its OK button settles.
        if (RedRibbon(650) && RedRibbon(1270))
            return new(Id, name, []);

        List<VisualControl> controls = [new(FixedAction.Label, new(0, 0, 1920, 1080), null)];
        // Sample the two white triangles and their dark gaps, independent of the caption language.
        bool White(int x, int y)
        {
            var color = Pixel(x, y);
            return Math.Min(color.R, Math.Min(color.G, color.B)) > 190;
        }
        bool Triangle(int x) =>
            White(x, 975) && White(x, 992) && White(x + 12, 983) &&
            !White(x + 12, 970) && !White(x + 12, 998) && !White(x - 8, 983);
        if (Triangle(1826) && Triangle(1857))
            controls.Add(new(SkipAll.Label, new(1802, 956, 112, 118), null));
        return new(Id, name, controls.ToArray());
    }
}
