using System.Windows.Input;
using BetterBTD.Core.Config;
using BetterBTD.Core.ScriptExecution.Humanization;
using BetterBTD.Core.Simulator.Extensions;
using Fischless.WindowsInput;
using InputMouseButton = Fischless.WindowsInput.MouseButton;

namespace BetterBTD.Core.Simulator;

internal static class InputSimulationCommandBuilder
{
    private const int DefaultKeyPressHoldMilliseconds = 32;
    private const int DefaultCombinationSettleMilliseconds = 16;

    public static IReadOnlyList<InputSimulationCommand> BuildMoveMouseToVirtualDesktop(double x, double y)
    {
        return
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MoveMouseToVirtualDesktop,
                X = x,
                Y = y
            }
        ];
    }

    public static IReadOnlyList<InputSimulationCommand> BuildMoveMouseBy(int deltaX, int deltaY)
    {
        return
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MoveMouseBy,
                DeltaX = deltaX,
                DeltaY = deltaY
            }
        ];
    }

    public static IReadOnlyList<InputSimulationCommand> BuildDelay(int milliseconds)
    {
        return
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.Delay,
                Milliseconds = Math.Max(0, milliseconds)
            }
        ];
    }

    public static IReadOnlyList<InputSimulationCommand> BuildClickMouse(
        InputMouseButton button,
        int clickCount,
        int holdMilliseconds,
        int doubleClickIntervalMilliseconds,
        IScriptHumanizationPolicy? humanizationPolicy = null)
    {
        var commands = new List<InputSimulationCommand>();
        var effectiveClickCount = Math.Max(1, clickCount);
        var baseHoldMilliseconds = Math.Max(0, holdMilliseconds);
        var baseDoubleClickIntervalMilliseconds = Math.Max(0, doubleClickIntervalMilliseconds);

        for (var index = 0; index < effectiveClickCount; index++)
        {
            commands.Add(new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MouseButtonDown,
                MouseButton = button
            });

            var effectiveHoldMilliseconds = humanizationPolicy is { IsEnabled: true }
                ? humanizationPolicy.SampleClickHoldMilliseconds(baseHoldMilliseconds)
                : baseHoldMilliseconds;
            if (effectiveHoldMilliseconds > 0)
            {
                commands.Add(new InputSimulationCommand
                {
                    Type = InputSimulationCommandType.Delay,
                    Milliseconds = effectiveHoldMilliseconds
                });
            }

            commands.Add(new InputSimulationCommand
            {
                Type = InputSimulationCommandType.MouseButtonUp,
                MouseButton = button
            });

            if (index < effectiveClickCount - 1 && baseDoubleClickIntervalMilliseconds > 0)
            {
                var effectiveDoubleClickIntervalMilliseconds = humanizationPolicy is { IsEnabled: true }
                    ? humanizationPolicy.SampleDoubleClickIntervalMilliseconds(baseDoubleClickIntervalMilliseconds)
                    : baseDoubleClickIntervalMilliseconds;
                if (effectiveDoubleClickIntervalMilliseconds > 0)
                {
                    commands.Add(new InputSimulationCommand
                    {
                        Type = InputSimulationCommandType.Delay,
                        Milliseconds = effectiveDoubleClickIntervalMilliseconds
                    });
                }
            }
        }

        return commands;
    }

    public static IReadOnlyList<InputSimulationCommand> BuildSimulateKey(
        KeyId key,
        KeyType type = KeyType.KeyPress,
        IScriptHumanizationPolicy? humanizationPolicy = null)
    {
        return type switch
        {
            KeyType.KeyDown => BuildSingleKeyCommand(InputSimulationCommandType.KeyDown, key),
            KeyType.KeyUp => BuildSingleKeyCommand(InputSimulationCommandType.KeyUp, key),
            KeyType.Hold => BuildHoldKey(key),
            _ => BuildTapKey(key, humanizationPolicy)
        };
    }

    public static IReadOnlyList<InputSimulationCommand> BuildSimulateHotkey(
        HotkeyBinding hotkey,
        IScriptHumanizationPolicy? humanizationPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(hotkey);

        var modifierKeys = ExpandModifierKeys(hotkey.Modifiers);
        return modifierKeys.Count == 0
            ? BuildSimulateKey(hotkey.Key, KeyType.KeyPress, humanizationPolicy)
            : BuildSimulateCombination(modifierKeys, [hotkey.Key], humanizationPolicy);
    }

    public static IReadOnlyList<InputSimulationCommand> BuildSimulateCombination(
        ModifierKeys modifiers,
        params KeyId[] keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return BuildSimulateCombination(ExpandModifierKeys(modifiers), keys);
    }

    public static IReadOnlyList<InputSimulationCommand> BuildSimulateCombination(
        ModifierKeys modifiers,
        IEnumerable<KeyId> keys,
        IScriptHumanizationPolicy? humanizationPolicy)
    {
        ArgumentNullException.ThrowIfNull(keys);
        return BuildSimulateCombination(ExpandModifierKeys(modifiers), keys, humanizationPolicy);
    }

    public static IReadOnlyList<InputSimulationCommand> BuildSimulateCombination(
        IEnumerable<KeyId> modifierKeys,
        IEnumerable<KeyId> keys,
        IScriptHumanizationPolicy? humanizationPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(modifierKeys);
        ArgumentNullException.ThrowIfNull(keys);

        var commands = new List<InputSimulationCommand>();
        var effectiveModifierKeys = modifierKeys
            .Where(IsValidKey)
            .Distinct()
            .ToList();
        var effectiveKeys = keys
            .Where(IsValidKey)
            .ToList();

        foreach (var modifierKey in effectiveModifierKeys)
        {
            commands.Add(new InputSimulationCommand
            {
                Type = InputSimulationCommandType.KeyDown,
                Key = modifierKey
            });
        }

        if (effectiveModifierKeys.Count > 0 && effectiveKeys.Count > 0)
        {
            var settleBeforeMs = humanizationPolicy is { IsEnabled: true }
                ? humanizationPolicy.SampleCombinationSettleMilliseconds(DefaultCombinationSettleMilliseconds)
                : DefaultCombinationSettleMilliseconds;
            commands.Add(new InputSimulationCommand
            {
                Type = InputSimulationCommandType.Delay,
                Milliseconds = settleBeforeMs
            });
        }

        try
        {
            foreach (var key in effectiveKeys)
            {
                commands.AddRange(BuildTapKey(key, humanizationPolicy));
            }
        }
        finally
        {
            if (effectiveModifierKeys.Count > 0 && effectiveKeys.Count > 0)
            {
                var settleAfterMs = humanizationPolicy is { IsEnabled: true }
                    ? humanizationPolicy.SampleCombinationSettleMilliseconds(DefaultCombinationSettleMilliseconds)
                    : DefaultCombinationSettleMilliseconds;
                commands.Add(new InputSimulationCommand
                {
                    Type = InputSimulationCommandType.Delay,
                    Milliseconds = settleAfterMs
                });
            }

            for (var index = effectiveModifierKeys.Count - 1; index >= 0; index--)
            {
                commands.Add(new InputSimulationCommand
                {
                    Type = InputSimulationCommandType.KeyUp,
                    Key = effectiveModifierKeys[index]
                });
            }
        }

        return commands;
    }

    private static IReadOnlyList<InputSimulationCommand> BuildSingleKeyCommand(InputSimulationCommandType type, KeyId key)
    {
        return
        [
            new InputSimulationCommand
            {
                Type = type,
                Key = key
            }
        ];
    }

    private static IReadOnlyList<InputSimulationCommand> BuildTapKey(
        KeyId key,
        IScriptHumanizationPolicy? humanizationPolicy = null)
    {
        if (!IsValidKey(key))
        {
            return [];
        }

        var holdMilliseconds = humanizationPolicy is { IsEnabled: true }
            ? humanizationPolicy.SampleKeyPressHoldMilliseconds(DefaultKeyPressHoldMilliseconds)
            : DefaultKeyPressHoldMilliseconds;

        return
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.KeyDown,
                Key = key
            },
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.Delay,
                Milliseconds = holdMilliseconds
            },
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.KeyUp,
                Key = key
            }
        ];
    }

    private static IReadOnlyList<InputSimulationCommand> BuildHoldKey(KeyId key)
    {
        if (!IsValidKey(key))
        {
            return [];
        }

        return
        [
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.KeyDown,
                Key = key
            },
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.Delay,
                Milliseconds = 1000
            },
            new InputSimulationCommand
            {
                Type = InputSimulationCommandType.KeyUp,
                Key = key
            }
        ];
    }

    private static List<KeyId> ExpandModifierKeys(ModifierKeys modifiers)
    {
        var keys = new List<KeyId>(4);

        if (modifiers.HasFlag(ModifierKeys.Control))
        {
            keys.Add(KeyId.LeftCtrl);
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            keys.Add(KeyId.LeftShift);
        }

        if (modifiers.HasFlag(ModifierKeys.Alt))
        {
            keys.Add(KeyId.LeftAlt);
        }

        if (modifiers.HasFlag(ModifierKeys.Windows))
        {
            keys.Add(KeyId.LeftWin);
        }

        return keys;
    }

    private static bool IsValidKey(KeyId key)
    {
        return key is not KeyId.None and not KeyId.Unknown;
    }
}
