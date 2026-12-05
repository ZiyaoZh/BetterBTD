internal sealed class HeroesPage() : GamePage("heroes")
{
    protected override IReadOnlyList<GameControl> DefineControls() =>
        [new Button("back", "返回"), new HeroCard(), new HeroInfo("heroList", "英雄列表", "scrollArea"),
            new HeroInfo("previewHero", "预览英雄", "label"), new SelectHeroButton(), new HeroSkinCard()];
}

internal sealed class HeroInfo(string id, string label, string kind) : GameControl(id, label, false)
{
    public override string Kind => kind;
    public override Type ValueType => typeof(string);
    protected override object? ReadValue(VisualControl visual) => visual.State;
}

internal sealed record HeroCardState(bool? Locked, bool Previewed);

internal sealed class HeroCard() : GameControl("heroCard", "英雄肖像", true)
{
    // Display order in the two supported three-column layouts.
    internal static readonly (string Label, string Id)[] Roster =
    [
        ("昆西", "quincy"), ("格温多琳", "gwendolin"), ("先锋琼斯", "strikerJones"),
        ("奥本·格林福特", "obynGreenfoot"), ("丹·迪蒙克", "dan"), ("本杰明", "benjamin"),
        ("帕特·法斯弟", "patFusty"), ("上尉丘吉尔", "captainChurchill"), ("艾泽里", "ezili"),
        ("西拉斯", "silas"), ("艾蒂安", "etienne"), ("萨乌达", "sauda"),
        ("罗莎莉娅", "rosalia"), ("阿多拉", "adora"), ("海军上将布里克尔", "admiralBrickell"),
        ("灵机", "psi"), ("杰拉尔多", "geraldo"), ("科沃斯", "corvus"),
    ];
    internal static readonly IReadOnlyDictionary<string, string> Ids = Roster.ToDictionary(c => c.Label, c => c.Id);

    public override string Kind => "card";
    public override Type ValueType => typeof(HeroCardState);
    public override bool Repeated => true;
    public override bool Matches(VisualControl visual) => Ids.ContainsKey(visual.Label);
    protected override string InstanceId(VisualControl visual) => Ids[visual.Label];
    protected override object ReadValue(VisualControl visual) =>
        new HeroCardState(visual.State switch
        {
            "有锁" or "锁定预览" => true, "无锁" or "预览" => false, _ => null
        }, visual.State is "预览" or "锁定预览" or "预览锁态未知");
}

internal sealed class SelectHeroButton() : Button("selectHero", "选择")
{
    public override bool Matches(VisualControl visual) => visual.Label is "选择" or "已选中";
    public override Type ValueType => typeof(string);
    protected override ControlAvailability ReadAvailability(VisualControl visual) =>
        visual.Label == "选择" ? ControlAvailability.Available : ControlAvailability.Disabled;
    protected override object ReadValue(VisualControl visual) => visual.Label == "选择" ? "select" : "selected";
}

internal sealed class HeroSkinCard() : GameControl("skinCard", "皮肤", true)
{
    public override string Kind => "card";
    public override bool Repeated => true;
    public override Type ValueType => typeof(bool);
    public override bool Matches(VisualControl visual) => visual.Label.StartsWith("皮肤 ", StringComparison.Ordinal);
    protected override string InstanceId(VisualControl visual) => visual.Label[3..];
    protected override object? ReadValue(VisualControl visual) => visual.State switch
    {
        "当前预览" => true, "未勾选" => false, _ => null
    };
}
