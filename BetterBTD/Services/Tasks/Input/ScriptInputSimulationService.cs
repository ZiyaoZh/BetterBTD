using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Core.Simulator;
using BetterBTD.Helpers;
using BetterBTD.Models;
using BetterBTD.Services.ChildSession;
using Fischless.WindowsInput;
using InputMouseButton = Fischless.WindowsInput.MouseButton;

namespace BetterBTD.Services.Tasks.Input;

public sealed class ScriptInputSimulationService
{
    private static readonly Lazy<ScriptInputSimulationService> InstanceHolder = new(() => new ScriptInputSimulationService());
    private static readonly InputSimulationCommand[] ReleaseAllKeyCommands = Enum.GetValues<KeyId>()
        .Where(static key => key is not (KeyId.None or KeyId.Unknown))
        .Select(static key => new InputSimulationCommand
        {
            Type = InputSimulationCommandType.KeyUp,
            Key = key
        })
        .ToArray();
    private const int DefaultClickHoldMilliseconds = 50;
    private const int DefaultDoubleClickIntervalMilliseconds = 80;
    private const int DefaultMouseMoveSettleMilliseconds = 24;
    private const int DefaultTargetWindowActivationSettleMilliseconds = 50;

    private readonly IScriptInputSimulationEnvironment _environment;
    private readonly IInputSimulationCommandDispatcher _dispatcher;
    private Point? _lastScreenCoordinate;

    private ScriptInputSimulationService()
        : this(new ScriptInputSimulationEnvironment(), new InputSimulationCommandDispatcher())
    {
    }

    internal ScriptInputSimulationService(
        IScriptInputSimulationEnvironment environment,
        IInputSimulationCommandDispatcher dispatcher)
    {
        _environment = environment ?? throw new ArgumentNullException(nameof(environment));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public static ScriptInputSimulationService Instance => InstanceHolder.Value;

    public bool TryGetTargetWindowInfo(out GameWindowInfo windowInfo)
    {
        return _environment.TryGetTargetWindowInfo(out windowInfo);
    }

    public bool TryConvertScriptToScreenCoordinate(Point scriptCoordinate, out Point screenCoordinate)
    {
        screenCoordinate = default;
        if (!TryGetTargetWindowInfo(out var windowInfo))
        {
            return false;
        }

        screenCoordinate = ConvertScriptToScreenCoordinate(scriptCoordinate, windowInfo);
        return true;
    }

    public Point ConvertScriptToScreenCoordinate(Point scriptCoordinate)
    {
        return ConvertScriptToScreenCoordinate(scriptCoordinate, GetRequiredTargetWindowInfo());
    }

    public Point ConvertScriptToScreenCoordinate(Point scriptCoordinate, GameWindowInfo windowInfo)
    {
        return _environment.ConvertScriptToScreenCoordinate(scriptCoordinate, windowInfo);
    }

    public void MoveMouseToScriptCoordinate(double x, double y)
    {
        MoveMouseToScriptCoordinate(new Point(x, y));
    }

    public void MoveMouseToScriptCoordinate(Point scriptCoordinate)
    {
        EnsureInputAllowed();
        var windowInfo = GetRequiredTargetWindowInfo();
        MoveMouseToScreenCoordinateCore(ConvertScriptToScreenCoordinate(scriptCoordinate, windowInfo));
    }

    public void MoveMouseToScreenCoordinate(double x, double y)
    {
        MoveMouseToScreenCoordinate(new Point(x, y));
    }

    public void MoveMouseToScreenCoordinate(Point screenCoordinate)
    {
        EnsureInputAllowed();
        MoveMouseToScreenCoordinateCore(screenCoordinate);
    }

    public void MoveMouseBy(int deltaX, int deltaY)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildMoveMouseBy(deltaX, deltaY));
    }

    public void ClickMouseAtScriptCoordinate(
        double x,
        double y,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = DefaultClickHoldMilliseconds)
    {
        ClickMouseAtScriptCoordinate(new Point(x, y), button, clickCount, holdMilliseconds);
    }

    public void ClickMouseAtScriptCoordinate(
        Point scriptCoordinate,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = DefaultClickHoldMilliseconds)
    {
        var windowInfo = GetRequiredTargetWindowInfo();
        ClickMouseAtScreenCoordinate(ConvertScriptToScreenCoordinate(scriptCoordinate, windowInfo), button, clickCount, holdMilliseconds);
    }

    public void ClickMouseAtScreenCoordinate(
        double x,
        double y,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = DefaultClickHoldMilliseconds)
    {
        ClickMouseAtScreenCoordinate(new Point(x, y), button, clickCount, holdMilliseconds);
    }

    public void ClickMouseAtScreenCoordinate(
        Point screenCoordinate,
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = DefaultClickHoldMilliseconds)
    {
        PrepareMouseClick(screenCoordinate);
        ClickMouseCore(button, clickCount, holdMilliseconds);
    }

    internal bool IsCursorOnTarget(Point scriptCoordinate)
    {
        if (!TryGetTargetWindowInfo(out var window) || !_environment.IsForegroundWindow(window.Handle) ||
            !_environment.TryGetCursorScreenPosition(out var cursor)) return false;

        var target = ConvertScriptToScreenCoordinate(scriptCoordinate, window);
        return Math.Abs(cursor.X - target.X) <= 2 && Math.Abs(cursor.Y - target.Y) <= 2;
    }

    internal Action<CancellationToken> PreparePlacementClick(
        Point scriptCoordinate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        PrepareMouseClick(ConvertScriptToScreenCoordinate(scriptCoordinate));
        var click = InputSimulationCommandBuilder.BuildClickMouse(
            InputMouseButton.LeftButton, 1, DefaultClickHoldMilliseconds,
            DefaultDoubleClickIntervalMilliseconds, ScriptInputHumanizationScope.Current);

        // Dispatch the prepared button sequence in place as soon as placement is confirmed.
        return token =>
        {
            token.ThrowIfCancellationRequested();
            EnsureInputAllowed();
            _dispatcher.Dispatch(click);
        };
    }

    private void PrepareMouseClick(Point screenCoordinate)
    {
        EnsureInputAllowed();
        MoveMouseToScreenCoordinateCore(screenCoordinate);

        var humanizationPolicy = ScriptInputHumanizationScope.Current;
        var settleMilliseconds = humanizationPolicy.IsEnabled
            ? humanizationPolicy.SampleMouseMoveSettleMilliseconds(DefaultMouseMoveSettleMilliseconds)
            : DefaultMouseMoveSettleMilliseconds;
        if (settleMilliseconds > 0)
        {
            _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildDelay(settleMilliseconds));
        }
    }

    public void ClickMouse(
        InputMouseButton button = InputMouseButton.LeftButton,
        int clickCount = 1,
        int holdMilliseconds = DefaultClickHoldMilliseconds)
    {
        EnsureInputAllowed();
        ClickMouseCore(button, clickCount, holdMilliseconds);
    }

    public void ScrollMouseWheelVertical(int delta)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MouseWheelVertical,
                DeltaY = delta
            }
        ]);
    }

    public void MouseDown(InputMouseButton button = InputMouseButton.LeftButton)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MouseButtonDown,
                MouseButton = button
            }
        ]);
    }

    public void MouseUp(InputMouseButton button = InputMouseButton.LeftButton)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MouseButtonUp,
                MouseButton = button
            }
        ]);
    }

    internal void EnterText(string text)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch([new() { Type = InputSimulationCommandType.TextEntry, Text = text }]);
    }

    public void PressKey(KeyId key)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateKey(
            key,
            Core.Simulator.Extensions.KeyType.KeyPress,
            ScriptInputHumanizationScope.Current));
    }

    public void KeyDown(KeyId key)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateKey(key, Core.Simulator.Extensions.KeyType.KeyDown));
    }

    public void KeyUp(KeyId key)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateKey(key, Core.Simulator.Extensions.KeyType.KeyUp));
    }

    public void HoldKey(KeyId key)
    {
        EnsureInputAllowed();
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateKey(key, Core.Simulator.Extensions.KeyType.Hold));
    }

    public void PressHotkey(HotkeyBinding hotkey)
    {
        EnsureInputAllowed();
        ArgumentNullException.ThrowIfNull(hotkey);
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateHotkey(
            hotkey,
            ScriptInputHumanizationScope.Current));
    }

    public void PressCombination(ModifierKeys modifiers, params KeyId[] keys)
    {
        EnsureInputAllowed();
        ArgumentNullException.ThrowIfNull(keys);
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateCombination(
            modifiers,
            keys,
            ScriptInputHumanizationScope.Current));
    }

    public void PressCombination(IEnumerable<KeyId> modifierKeys, IEnumerable<KeyId> keys)
    {
        EnsureInputAllowed();
        ArgumentNullException.ThrowIfNull(modifierKeys);
        ArgumentNullException.ThrowIfNull(keys);
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildSimulateCombination(
            modifierKeys,
            keys,
            ScriptInputHumanizationScope.Current));
    }

    public void ReleaseAllKeys()
    {
        _dispatcher.Dispatch(ReleaseAllKeyCommands);
    }

    internal bool IsTargetForeground(nint handle) =>
        TryGetTargetWindowInfo(out var current) && current.Handle == handle && _environment.IsForegroundWindow(handle);

    public void PrepareTargetWindowForInput()
    {
        ChildSessionRuntimeState.EnsurePrimaryCanControl();
        var windowInfo = GetRequiredTargetWindowInfo();
        if (!_environment.IsForegroundWindow(windowInfo.Handle) &&
            NativeWindowHelper.TryActivateWindow(windowInfo.Handle))
        {
            Thread.Sleep(DefaultTargetWindowActivationSettleMilliseconds);
        }
    }

    private static void EnsureInputAllowed()
    {
        ChildSessionRuntimeState.EnsurePrimaryCanControl();
    }

    private void MoveMouseToScreenCoordinateCore(Point screenCoordinate)
    {
        var humanizationPolicy = ScriptInputHumanizationScope.Current;
        if (humanizationPolicy.IsEnabled && TryResolveCursorStartPosition(out var startScreenCoordinate))
        {
            var trajectory = humanizationPolicy.BuildCursorTrajectory(startScreenCoordinate, screenCoordinate);
            if (trajectory.Count > 1)
            {
                var commands = new List<InputSimulationCommand>(trajectory.Count * 2);
                foreach (var step in trajectory)
                {
                    var stepAbsolute = _environment.ToVirtualDesktopAbsoluteCoordinate(step.ScreenCoordinate);
                    commands.Add(new InputSimulationCommand
                    {
                        Type = InputSimulationCommandType.MoveMouseToVirtualDesktop,
                        X = stepAbsolute.X,
                        Y = stepAbsolute.Y
                    });

                    if (step.DelayMilliseconds > 0)
                    {
                        commands.Add(new InputSimulationCommand
                        {
                            Type = InputSimulationCommandType.Delay,
                            Milliseconds = step.DelayMilliseconds
                        });
                    }
                }

                _dispatcher.Dispatch(commands);
                _lastScreenCoordinate = screenCoordinate;
                return;
            }
        }

        var absolutePoint = _environment.ToVirtualDesktopAbsoluteCoordinate(screenCoordinate);
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildMoveMouseToVirtualDesktop(absolutePoint.X, absolutePoint.Y));
        _lastScreenCoordinate = screenCoordinate;
    }

    private bool TryResolveCursorStartPosition(out Point startScreenCoordinate)
    {
        if (_environment.TryGetCursorScreenPosition(out startScreenCoordinate))
        {
            return true;
        }

        if (_lastScreenCoordinate.HasValue)
        {
            startScreenCoordinate = _lastScreenCoordinate.Value;
            return true;
        }

        startScreenCoordinate = default;
        return false;
    }

    private void ClickMouseCore(
        InputMouseButton button,
        int clickCount,
        int holdMilliseconds)
    {
        _dispatcher.Dispatch(InputSimulationCommandBuilder.BuildClickMouse(
            button,
            clickCount,
            holdMilliseconds,
            DefaultDoubleClickIntervalMilliseconds,
            ScriptInputHumanizationScope.Current));
    }

    private GameWindowInfo GetRequiredTargetWindowInfo()
    {
        if (_environment.TryGetTargetWindowInfo(out var windowInfo))
        {
            return windowInfo;
        }

        throw ScriptExecutionException.WithLocalization(
            new InvalidOperationException($"Target game window '{_environment.TargetWindowTitle}' was not found or is not available."),
            "Editor.Runtime.Error.TargetWindowUnavailable",
            _environment.TargetWindowTitle);
    }
}

internal interface IScriptInputSimulationEnvironment
{
    bool IsForegroundWindow(nint handle) => NativeWindowHelper.IsForegroundWindow(handle);

    string TargetWindowTitle { get; }

    bool TryGetTargetWindowInfo(out GameWindowInfo windowInfo);

    Point ConvertScriptToScreenCoordinate(Point scriptCoordinate, GameWindowInfo windowInfo);

    Point ToVirtualDesktopAbsoluteCoordinate(Point screenCoordinate);

    bool TryGetCursorScreenPosition(out Point screenCoordinate)
    {
        screenCoordinate = default;
        return false;
    }
}

internal sealed class ScriptInputSimulationEnvironment : IScriptInputSimulationEnvironment
{
    private readonly CoordinateTransformService _coordinateTransformService = CoordinateTransformService.Instance;
    private readonly GameWindowInfoService _gameWindowInfoService = GameWindowInfoService.Instance;

    public string TargetWindowTitle => _gameWindowInfoService.TargetWindowTitle;

    public bool TryGetTargetWindowInfo(out GameWindowInfo windowInfo)
    {
        return _gameWindowInfoService.TryGetTargetWindowInfo(out windowInfo);
    }

    public Point ConvertScriptToScreenCoordinate(Point scriptCoordinate, GameWindowInfo windowInfo)
    {
        return _coordinateTransformService.ToScreenCoordinate(scriptCoordinate, windowInfo);
    }

    public Point ToVirtualDesktopAbsoluteCoordinate(Point screenCoordinate)
    {
        return NativeWindowHelper.ToVirtualDesktopAbsoluteCoordinate(screenCoordinate);
    }

    public bool TryGetCursorScreenPosition(out Point screenCoordinate)
    {
        return NativeWindowHelper.TryGetCursorPosition(out screenCoordinate);
    }
}

