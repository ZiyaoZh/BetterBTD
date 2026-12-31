using System.Globalization;

internal enum ControlAvailability { Unknown, Available, Locked, Disabled }

internal abstract class GameControl(string id, string label, bool clickable)
{
    public string Id { get; } = id;
    public string Label { get; } = label;
    public bool Clickable { get; } = clickable;
    public abstract string Kind { get; }
    public virtual bool Repeated => false;
    public virtual Type? ValueType => null;

    public virtual bool Matches(VisualControl visual) => visual.Label == Label;
    protected virtual string? InstanceId(VisualControl visual) => null;
    protected abstract object? ReadValue(VisualControl visual);

    public ObservedControl Read(VisualControl visual)
    {
        var availability = visual.State switch
        {
            "锁定" => ControlAvailability.Locked,
            "禁用" => ControlAvailability.Disabled,
            _ => ReadAvailability(visual)
        };
        return new(this, InstanceId(visual), visual.Label, visual.Bounds, availability, ReadValue(visual));
    }

    protected virtual ControlAvailability ReadAvailability(VisualControl visual) =>
        ControlAvailability.Available;
}

internal sealed record ObservedControl(GameControl Definition, string? InstanceId, string Label, Area Bounds,
    ControlAvailability Availability, object? Value)
{
    public bool CanClick => Definition.Clickable && Availability == ControlAvailability.Available;
}

internal class Button(string id, string label) : GameControl(id, label, true)
{
    public override string Kind => "button";
    protected override object? ReadValue(VisualControl visual) => null;
}

internal sealed class CollectionCard() : Button("card", "翻卡")
{
    public override bool Repeated => true;
    public override bool Matches(VisualControl visual) => visual.Label.StartsWith(Label, StringComparison.Ordinal);
    protected override string InstanceId(VisualControl visual) => visual.Label[Label.Length..];
}

internal sealed class FeaturedInstaCard() : Button("featuredInsta", "精选Insta:")
{
    public override bool Repeated => true;
    public override Type ValueType => typeof(bool);
    public override bool Matches(VisualControl visual) => visual.Label.StartsWith(Label, StringComparison.Ordinal);
    protected override string InstanceId(VisualControl visual) => visual.Label[Label.Length..];
    protected override object? ReadValue(VisualControl visual) => visual.State switch
    {
        "已选中" => true,
        "未选中" => false,
        _ => null
    };
}

internal sealed class TextLabel(string id, string label) : GameControl(id, label, false)
{
    public override string Kind => "label";
    public override Type ValueType => typeof(string);
    protected override object? ReadValue(VisualControl visual) => visual.State;
}

internal sealed class StateButton(string id, string label) : Button(id, label)
{
    public override Type ValueType => typeof(string);
    protected override object? ReadValue(VisualControl visual) => visual.State;
}

internal sealed class Toggle(string id, string label) : GameControl(id, label, true)
{
    public override string Kind => "toggle";
    public override Type ValueType => typeof(bool);
    protected override object? ReadValue(VisualControl visual) => visual.State switch
    {
        "开启" => true,
        "关闭" => false,
        _ => null
    };
}

internal sealed class RadioButton(string id, string label) : Button(id, label)
{
    public override string Kind => "radioButton";
    public override Type ValueType => typeof(bool);
    protected override object? ReadValue(VisualControl visual) => visual.State switch
    {
        "已选中" => true,
        "未选中" => false,
        _ => null
    };
}

internal sealed class TextField(string id, string label, string alternateLabel) : GameControl(id, label, true)
{
    public override string Kind => "textField";
    public override Type ValueType => typeof(string);
    public override bool Matches(VisualControl visual) => base.Matches(visual) || visual.Label == alternateLabel;
    protected override object? ReadValue(VisualControl visual) => visual.State;
}

internal sealed class Slider(string id, string label) : GameControl(id, label, true)
{
    public override string Kind => "slider";
    public override Type ValueType => typeof(double);
    protected override object? ReadValue(VisualControl visual) => null;
}

internal sealed class ChoiceButton<T>(string id, string label, T option) : Button(id, label)
    where T : struct, Enum
{
    public T Option { get; } = option;
    public override string Kind => "choice";
    public override Type ValueType => typeof(T);
    protected override object ReadValue(VisualControl visual) => Option;
}

internal sealed class ModeButton(string id, string label) : Button(id, label)
{
    protected override ControlAvailability ReadAvailability(VisualControl visual) =>
        visual.State == "已解锁" || Id == "standard"
            ? ControlAvailability.Available : ControlAvailability.Unknown;
}

internal sealed class MapCard() : GameControl("map", "地图卡", true)
{
    public override string Kind => "card";
    public override Type ValueType => typeof(MapProgress);
    public override bool Repeated => true;
    public override bool Matches(VisualControl visual) => visual.Map is not null;
    protected override string InstanceId(VisualControl visual) => visual.Label;
    protected override object? ReadValue(VisualControl visual) => visual.Map;
}

internal sealed class Counter(string id, string label) : GameControl(id, label, false)
{
    public override string Kind => "counter";
    public override Type ValueType => typeof(long);
    protected override object? ReadValue(VisualControl visual) =>
        long.TryParse(visual.State, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var number)
            ? number : null;
}

internal sealed record RoundProgress(int Current, int? Total);

internal sealed class RoundCounter() : GameControl("round", BattleNumbers.Round, false)
{
    public override string Kind => "roundCounter";
    public override Type ValueType => typeof(RoundProgress);
    protected override object? ReadValue(VisualControl visual)
    {
        if (visual.State is not { } state)
            return null;
        var parts = state.Split('/', 2);
        if (!int.TryParse(parts[0], out int current))
            return null;
        int? total = parts.Length == 2 && int.TryParse(parts[1], out int count) ? count : null;
        return new RoundProgress(current, total);
    }
}

internal enum RoundAction { StartRound, NormalSpeed, FastSpeed }

internal sealed class RoundButton() : Button("roundControl", "开始回合")
{
    public override Type ValueType => typeof(RoundAction);

    public override bool Matches(VisualControl visual) => base.Matches(visual) || visual.Label == "游戏速度";

    protected override object? ReadValue(VisualControl visual) => (visual.Label, visual.State) switch
    {
        ("开始回合", _) => RoundAction.StartRound,
        ("游戏速度", "普通") => RoundAction.NormalSpeed,
        ("游戏速度", "快速") => RoundAction.FastSpeed,
        _ => null
    };
}


internal sealed class UpgradeButton(string id, string label) : Button(id, label)
{
    public override Type ValueType => typeof(int);
    protected override object? ReadValue(VisualControl visual) =>
        visual.State == "锁定" ? 0 :
        int.TryParse(visual.State, out int level) && level is >= 0 and <= 5 ? level : null;
}
