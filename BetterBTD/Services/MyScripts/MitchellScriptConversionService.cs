using System.Globalization;
using System.Text.RegularExpressions;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.ScriptEditor;
using BetterBTD.Services.Editor;

namespace BetterBTD.Services.MyScripts;

public sealed class MitchellScriptConversionResult
{
    public required ScriptDocument Document { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public int ConvertedInstructionCount { get; init; }

    public int UnsupportedCommandCount { get; init; }

    public bool IsNoPlay { get; init; }
}

public sealed class MitchellScriptConversionService
{
    private const double CoordinateScale = 1.5;
    private const int ReferenceWidth = 1280;
    private const int ReferenceHeight = 720;
    private const int DefaultInstructionIntervalMilliseconds = 100;
    private const int DefaultClickIntervalMilliseconds = 80;
    private const int MaxSwitchCountPerInstruction = 3;

    private static readonly Regex PointAssignmentRegex = new(
        @"^(?<name>[A-Za-z_]\w*)\s*=\s*(?<rhs>.+)$",
        RegexOptions.Compiled);

    private static readonly Regex PointTupleRegex = new(
        @"\(\s*(?<x>-?\d+(?:\.\d+)?)\s*,\s*(?<y>-?\d+(?:\.\d+)?)\s*\)",
        RegexOptions.Compiled);

    private static readonly Regex FunctionCallRegex = new(
        @"^(?<name>[A-Za-z_]\w*)\s*\((?<args>.*)\)$",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, MonkeyTowerType> TowerNameMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dart"] = MonkeyTowerType.DartMonkey,
        ["Boomerang"] = MonkeyTowerType.BoomerangMonkey,
        ["Bomb"] = MonkeyTowerType.BombShooter,
        ["Tack"] = MonkeyTowerType.TackShooter,
        ["Ice"] = MonkeyTowerType.IceMonkey,
        ["Glue"] = MonkeyTowerType.GlueGunner,
        ["Desperado"] = MonkeyTowerType.Desperado,
        ["Sniper"] = MonkeyTowerType.SniperMonkey,
        ["Sub"] = MonkeyTowerType.MonkeySub,
        ["Buccaneer"] = MonkeyTowerType.MonkeyBuccaneer,
        ["Ace"] = MonkeyTowerType.MonkeyAce,
        ["Heli"] = MonkeyTowerType.HeliPilot,
        ["Mortar"] = MonkeyTowerType.MortarMonkey,
        ["Dartling"] = MonkeyTowerType.DartlingGunner,
        ["Wizard"] = MonkeyTowerType.WizardMonkey,
        ["Super"] = MonkeyTowerType.SuperMonkey,
        ["Ninja"] = MonkeyTowerType.NinjaMonkey,
        ["Alchemist"] = MonkeyTowerType.Alchemist,
        ["Druid"] = MonkeyTowerType.Druid,
        ["Mer"] = MonkeyTowerType.MerMonkey,
        ["Skywarden"] = MonkeyTowerType.Skywarden,
        ["Farm"] = MonkeyTowerType.BananaFarm,
        ["Spike"] = MonkeyTowerType.SpikeFactory,
        ["Village"] = MonkeyTowerType.MonkeyVillage,
        ["Engineer"] = MonkeyTowerType.EngineerMonkey,
        ["Beast"] = MonkeyTowerType.BeastHandler
    };

    private static readonly Lazy<MitchellScriptConversionService> InstanceHolder =
        new(() => new MitchellScriptConversionService());

    private MitchellScriptConversionService()
    {
    }

    public static MitchellScriptConversionService Instance => InstanceHolder.Value;

    public MitchellScriptConversionResult Convert(
        string rawScriptText,
        HeroType hero = HeroType.Quincy,
        GameMapType? map = null)
    {
        ArgumentNullException.ThrowIfNull(rawScriptText);

        var context = new ConversionContext(rawScriptText, hero, map == GameMapType.Sanctuary);
        return context.Convert();
    }

    private sealed class ConversionContext
    {
        private readonly string _rawScriptText;
        private readonly HeroType _heroType;
        private readonly bool _isSanctuary;
        private readonly string _heroSelectionCode;
        private readonly Dictionary<string, PlacementCoordinate[]> _points = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ActiveMonkeyBinding> _activeBindings = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<MonkeyTowerType, int> _towerPlacementCounts = [];
        private readonly List<ScriptMonkeyObjectDocument> _monkeyObjects = [];
        private readonly List<ScriptInstructionDocument> _instructions = [];
        private readonly List<string> _warnings = [];
        private int _heroPlacementCount;
        private int _placementOrder;
        private int _unsupportedCommandCount;
        private bool _isNoPlay;

        public ConversionContext(string rawScriptText, HeroType heroType, bool isSanctuary)
        {
            _rawScriptText = rawScriptText;
            _heroType = heroType;
            _isSanctuary = isSanctuary;
            _heroSelectionCode = ScriptEditorInstructionService.BuildHeroObjectKey(heroType);
        }

        public MitchellScriptConversionResult Convert()
        {
            var lines = _rawScriptText.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');

            for (var index = 0; index < lines.Length; index++)
            {
                var lineNumber = index + 1;
                ProcessLine(lineNumber, lines[index]);
            }

            var document = new ScriptDocument
            {
                Metadata = new ScriptMetadataDocument
                {
                    Hero = _heroType.ToString()
                },
                MonkeyObjects = _monkeyObjects,
                Instructions = _instructions
            };

            var optimized = ScriptInstructionOptimizationService.Instance.OptimizeDocument(document);

            return new MitchellScriptConversionResult
            {
                Document = optimized,
                Warnings = _warnings,
                ConvertedInstructionCount = optimized.Instructions.Count,
                UnsupportedCommandCount = _unsupportedCommandCount,
                IsNoPlay = _isNoPlay
            };
        }

        private void ProcessLine(int lineNumber, string rawLine)
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                return;
            }

            string codePart;
            string inlineComment;
            var commentIndex = trimmed.IndexOf('#');
            if (commentIndex >= 0)
            {
                codePart = trimmed[..commentIndex].Trim();
                inlineComment = trimmed[(commentIndex + 1)..].Trim();
            }
            else
            {
                codePart = trimmed;
                inlineComment = string.Empty;
            }

            if (string.IsNullOrEmpty(codePart))
            {
                if (!string.IsNullOrEmpty(inlineComment))
                {
                    AddCommentInstruction(inlineComment);
                }

                return;
            }

            var normalizedCode = NormalizePunctuation(codePart);
            if (!string.Equals(normalizedCode, codePart, StringComparison.Ordinal))
            {
                _warnings.Add($"Line {lineNumber}: normalized full-width punctuation in '{codePart}'.");
            }

            if (TryParsePointDefinition(lineNumber, normalizedCode))
            {
                return;
            }

            var fnMatch = FunctionCallRegex.Match(normalizedCode);
            if (!fnMatch.Success)
            {
                AddUnsupportedInstruction(lineNumber, trimmed, "Unrecognized syntax");
                return;
            }

            var functionName = fnMatch.Groups["name"].Value;
            var rawArgs = fnMatch.Groups["args"].Value.Trim();
            var args = string.IsNullOrEmpty(rawArgs)
                ? []
                : rawArgs.Split(',').Select(x => x.Trim()).ToArray();

            var startInstructionIndex = _instructions.Count;
            HandleFunctionCall(lineNumber, trimmed, functionName, args);

            if (!string.IsNullOrEmpty(inlineComment) && _instructions.Count > startInstructionIndex)
            {
                var firstAdded = _instructions[startInstructionIndex];
                if (string.IsNullOrWhiteSpace(firstAdded.Notes))
                {
                    firstAdded.Notes = inlineComment;
                }
            }
        }

        private bool TryParsePointDefinition(int lineNumber, string code)
        {
            var match = PointAssignmentRegex.Match(code);
            if (!match.Success)
            {
                return false;
            }

            var name = match.Groups["name"].Value;
            var rhs = match.Groups["rhs"].Value;
            var tupleMatches = PointTupleRegex.Matches(rhs);
            if (tupleMatches.Count == 0)
            {
                return false;
            }

            _points.Remove(name);
            if (tupleMatches.Count > ScriptDocumentFormat.MaxCoordinatePeriod)
            {
                _warnings.Add($"Line {lineNumber}: '{name}' exceeds the limit of {ScriptDocumentFormat.MaxCoordinatePeriod} coordinates.");
                return true;
            }

            var coordinates = new PlacementCoordinate[tupleMatches.Count];
            for (var i = 0; i < tupleMatches.Count; i++)
            {
                var tuple = tupleMatches[i];
                if (!TryParseDouble(tuple.Groups["x"].Value, out var rawX) ||
                    !TryParseDouble(tuple.Groups["y"].Value, out var rawY))
                {
                    _warnings.Add($"Line {lineNumber}: failed to parse coordinate values for '{name}'.");
                    return true;
                }

                if (rawX < 0 || rawX > ReferenceWidth || rawY < 0 || rawY > ReferenceHeight)
                {
                    _warnings.Add(
                        $"Line {lineNumber}: coordinate '{name} = ({rawX}, {rawY})' is outside the 1280x720 reference range.");
                }

                coordinates[i] = new PlacementCoordinate(ScaleCoordinate(rawX), ScaleCoordinate(rawY));
            }

            // Sanctuary lists platform positions starting at round 1, not remainder 0.
            if (_isSanctuary && coordinates.Length is 2 or 4)
            {
                coordinates = [coordinates[^1], .. coordinates.AsSpan(0, coordinates.Length - 1)];
            }

            _points[name] = coordinates;
            return true;
        }

        private void HandleFunctionCall(int lineNumber, string rawLine, string functionName, string[] args)
        {
            switch (functionName)
            {
                case "p_mk":
                    ConvertPlaceMonkey(lineNumber, rawLine, args);
                    break;
                case "lv_up":
                    ConvertUpgradeMonkey(lineNumber, rawLine, args, UpgradePathType.Top);
                    break;
                case "lv_mid":
                    ConvertUpgradeMonkey(lineNumber, rawLine, args, UpgradePathType.Middle);
                    break;
                case "lv_down":
                    ConvertUpgradeMonkey(lineNumber, rawLine, args, UpgradePathType.Bottom);
                    break;
                case "sell":
                    ConvertSellMonkey(lineNumber, rawLine, args);
                    break;
                case "start":
                    ConvertStart(lineNumber, rawLine, args);
                    break;
                case "wait_round":
                    ConvertWaitRound(lineNumber, rawLine, args);
                    break;
                case "wait_money":
                    ConvertWaitMoney(lineNumber, rawLine, args);
                    break;
                case "sleep":
                    ConvertSleep(lineNumber, rawLine, args);
                    break;
                case "c_t":
                    ConvertSwitchTarget(lineNumber, rawLine, args);
                    break;
                case "c_tt":
                    ConvertTargetCoordinateAbility(lineNumber, rawLine, args);
                    break;
                case "beast_change":
                    ConvertBeastChange(lineNumber, rawLine, args);
                    break;
                case "skill":
                    ConvertActivateAbility(lineNumber, rawLine, args);
                    break;
                case "hero_shop":
                    ConvertHeroShop(lineNumber, rawLine, args);
                    break;
                case "auto_start":
                    ConvertAutoStart(lineNumber, rawLine, args);
                    break;
                case "barrier":
                    ConvertBarrier(lineNumber, rawLine, args);
                    break;
                case "click":
                    ConvertClick(lineNumber, rawLine, args);
                    break;
                case "end":
                    break;
                case "noplay":
                    _isNoPlay = true;
                    _warnings.Add($"Line {lineNumber}: script is marked as 'noplay()'.");
                    break;
                case "c_t_s":
                case "tower_skill":
                case "close_skill":
                case "move_to":
                    AddUnsupportedInstruction(lineNumber, rawLine, $"Unsupported command '{functionName}'");
                    break;
                default:
                    AddUnsupportedInstruction(lineNumber, rawLine, $"Unknown command '{functionName}'");
                    break;
            }
        }

        private void ConvertPlaceMonkey(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 2)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid p_mk arguments");
                return;
            }

            var towerToken = args[0];
            var pointName = args[1];
            if (!_points.TryGetValue(pointName, out var coordinates))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, $"Undefined point '{pointName}'");
                return;
            }

            string selectionCode;
            string objectId;
            if (string.Equals(towerToken, "Heroes", StringComparison.OrdinalIgnoreCase))
            {
                _heroPlacementCount++;
                selectionCode = _heroSelectionCode;
                objectId = ScriptEditorInstructionService.BuildHeroObjectKey(_heroType, _heroPlacementCount);
            }
            else if (TowerNameMap.TryGetValue(towerToken, out var towerType))
            {
                _towerPlacementCounts.TryGetValue(towerType, out var count);
                count++;
                _towerPlacementCounts[towerType] = count;
                selectionCode = $"Tower:{towerType}";
                objectId = $"{towerType}:{count}";
            }
            else
            {
                AddUnsupportedInstruction(lineNumber, rawLine, $"Unknown tower '{towerToken}'");
                return;
            }

            _placementOrder++;
            var bindingId = Guid.NewGuid().ToString("N");
            _monkeyObjects.Add(new ScriptMonkeyObjectDocument
            {
                BindingId = bindingId,
                ObjectId = objectId,
                SelectionCode = selectionCode,
                PlacementOrder = _placementOrder
            });

            _activeBindings[pointName] = new ActiveMonkeyBinding(bindingId, objectId);

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.PlaceMonkey.ToString(),
                SelectedMonkeyTower = selectionCode,
                MonkeyBindingId = bindingId,
                MonkeyObjectId = objectId,
                PositionX = coordinates[0].X,
                PositionY = coordinates[0].Y,
                AdditionalCoordinates = coordinates.Length > 1 ? coordinates[1..] : null,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertUpgradeMonkey(int lineNumber, string rawLine, string[] args, UpgradePathType path)
        {
            if (args.Length < 2 || !TryParseInt(args[0], out var count) || count <= 0)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid upgrade arguments");
                return;
            }

            var pointName = args[1];
            if (!TryResolveActiveBinding(lineNumber, rawLine, pointName, out var binding))
            {
                return;
            }

            var remaining = count;
            while (remaining > 0)
            {
                var stepCount = Math.Min(5, remaining);
                _instructions.Add(new ScriptInstructionDocument
                {
                    CommandType = ScriptCommandType.UpgradeMonkey.ToString(),
                    TargetMonkeyBindingId = binding.BindingId,
                    TargetMonkeyObjectId = binding.ObjectId,
                    UpgradePath = path.ToString(),
                    UpgradeCount = stepCount,
                    IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
                });
                remaining -= stepCount;
            }
        }

        private void ConvertSellMonkey(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid sell arguments");
                return;
            }

            var pointName = args[0];
            if (!TryResolveActiveBinding(lineNumber, rawLine, pointName, out var binding))
            {
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SellMonkey.ToString(),
                TargetMonkeyBindingId = binding.BindingId,
                TargetMonkeyObjectId = binding.ObjectId,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });

            _activeBindings.Remove(pointName);
        }

        private void ConvertStart(int lineNumber, string rawLine, string[] args)
        {
            var pressCount = 1;
            if (args.Length >= 1 && (!TryParseInt(args[0], out pressCount) || pressCount <= 0))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid start argument");
                return;
            }

            for (var i = 0; i < pressCount; i++)
            {
                _instructions.Add(new ScriptInstructionDocument
                {
                    CommandType = ScriptCommandType.NextRound.ToString(),
                    NextRoundAction = "PlayFastForward",
                    IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
                });
            }
        }

        private void ConvertWaitRound(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1 || !TryParseInt(args[0], out var round) || round <= 0)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid wait_round arguments");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.Wait.ToString(),
                WaitMode = WaitModeType.Round.ToString(),
                WaitRoundCount = round,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });

            if (args.Length >= 2)
            {
                AppendOptionalExtraWait(lineNumber, rawLine, args[1]);
            }
        }

        private void ConvertWaitMoney(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1 || !TryParseInt(args[0], out var gold) || gold < 0)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid wait_money arguments");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.Wait.ToString(),
                WaitMode = WaitModeType.Gold.ToString(),
                WaitGoldAmount = gold,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });

            if (args.Length >= 2)
            {
                AppendOptionalExtraWait(lineNumber, rawLine, args[1]);
            }
        }

        private void ConvertSleep(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1 || !TryParseDouble(args[0], out var seconds) || seconds < 0)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid sleep arguments");
                return;
            }

            var milliseconds = (int)Math.Round(seconds * 1000.0, MidpointRounding.AwayFromZero);
            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.Wait.ToString(),
                WaitMode = WaitModeType.Time.ToString(),
                WaitTimeMilliseconds = Math.Max(0, milliseconds),
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertSwitchTarget(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 2 || !TryParseInt(args[0], out var count) || count <= 0)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid c_t arguments");
                return;
            }

            var pointName = args[1];
            if (!TryResolveActiveBinding(lineNumber, rawLine, pointName, out var binding))
            {
                return;
            }

            var remaining = count;
            while (remaining > 0)
            {
                var stepCount = Math.Min(MaxSwitchCountPerInstruction, remaining);
                _instructions.Add(new ScriptInstructionDocument
                {
                    CommandType = ScriptCommandType.SwitchMonkeyTarget.ToString(),
                    TargetMonkeyBindingId = binding.BindingId,
                    TargetMonkeyObjectId = binding.ObjectId,
                    SwitchDirection = SwitchDirectionType.Right.ToString(),
                    SwitchCount = stepCount,
                    IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
                });
                remaining -= stepCount;
            }
        }

        private void ConvertTargetCoordinateAbility(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 3 ||
                !TryParseDouble(args[0], out var rawX) ||
                !TryParseDouble(args[1], out var rawY))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid c_tt arguments");
                return;
            }

            var pointName = args[2];
            if (!TryResolveActiveBinding(lineNumber, rawLine, pointName, out var binding))
            {
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SetMonkeyAbility.ToString(),
                TargetMonkeyBindingId = binding.BindingId,
                TargetMonkeyObjectId = binding.ObjectId,
                SelectedAbility = MonkeyAbilityType.Ability1.ToString(),
                RequiresAbilityCoordinate = true,
                AbilityCoordinateX = ScaleCoordinate(rawX),
                AbilityCoordinateY = ScaleCoordinate(rawY),
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertBeastChange(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 2 || !TryParseInt(args[1], out var abilityIndex))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid beast_change arguments");
                return;
            }

            var abilityType = abilityIndex switch
            {
                1 => MonkeyAbilityType.Ability1,
                2 => MonkeyAbilityType.Ability2,
                _ => (MonkeyAbilityType?)null
            };

            if (abilityType is null)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, $"Unsupported beast_change ability index '{abilityIndex}'");
                return;
            }

            var pointName = args[0];
            if (!TryResolveActiveBinding(lineNumber, rawLine, pointName, out var binding))
            {
                return;
            }

            var requiresCoordinate = false;
            var abilityX = 0.0;
            var abilityY = 0.0;
            if (args.Length >= 4)
            {
                if (!TryParseDouble(args[2], out var rawX) || !TryParseDouble(args[3], out var rawY))
                {
                    AddUnsupportedInstruction(lineNumber, rawLine, "Invalid beast_change coordinate arguments");
                    return;
                }

                requiresCoordinate = true;
                abilityX = ScaleCoordinate(rawX);
                abilityY = ScaleCoordinate(rawY);
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.SetMonkeyAbility.ToString(),
                TargetMonkeyBindingId = binding.BindingId,
                TargetMonkeyObjectId = binding.ObjectId,
                SelectedAbility = abilityType.Value.ToString(),
                RequiresAbilityCoordinate = requiresCoordinate,
                AbilityCoordinateX = abilityX,
                AbilityCoordinateY = abilityY,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertActivateAbility(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1 || !TryParseInt(args[0], out var abilityIndex) || abilityIndex < 1 || abilityIndex > 12)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid skill arguments");
                return;
            }

            var requiresCoordinate = false;
            var coordX = 0.0;
            var coordY = 0.0;
            if (args.Length >= 3)
            {
                if (!TryParseDouble(args[1], out var rawX) || !TryParseDouble(args[2], out var rawY))
                {
                    AddUnsupportedInstruction(lineNumber, rawLine, "Invalid skill coordinate arguments");
                    return;
                }

                requiresCoordinate = true;
                coordX = ScaleCoordinate(rawX);
                coordY = ScaleCoordinate(rawY);
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.ActivateAbility.ToString(),
                SelectedActivatedAbility = $"ActivatedAbility{abilityIndex}",
                RequiresAbilityCoordinate = requiresCoordinate,
                AbilityCoordinateX = coordX,
                AbilityCoordinateY = coordY,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertHeroShop(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length == 0)
            {
                return;
            }

            if (args.Length < 3 ||
                !TryParseInt(args[0], out var itemIndex) ||
                itemIndex < 1 ||
                itemIndex > 16 ||
                !TryParseDouble(args[1], out var rawX) ||
                !TryParseDouble(args[2], out var rawY))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid hero_shop arguments");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.PlaceHeroInventory.ToString(),
                SelectedInventoryItem = $"Inventory{itemIndex}",
                RequiresAbilityCoordinate = true,
                PositionX = ScaleCoordinate(rawX),
                PositionY = ScaleCoordinate(rawY),
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertAutoStart(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 1)
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid auto_start arguments");
                return;
            }

            AutoStartStateType state;
            if (string.Equals(args[0], "True", StringComparison.OrdinalIgnoreCase))
            {
                state = AutoStartStateType.Enabled;
            }
            else if (string.Equals(args[0], "False", StringComparison.OrdinalIgnoreCase))
            {
                state = AutoStartStateType.Disabled;
            }
            else
            {
                AddUnsupportedInstruction(lineNumber, rawLine, $"Invalid auto_start value '{args[0]}'");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.ToggleAutoStart.ToString(),
                AutoStartState = state.ToString(),
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertBarrier(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 2 ||
                !TryParseDouble(args[0], out var rawX) ||
                !TryParseDouble(args[1], out var rawY))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid barrier arguments");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.RemoveObstacle.ToString(),
                PositionX = ScaleCoordinate(rawX),
                PositionY = ScaleCoordinate(rawY),
                ObstaclePrice = 0,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void ConvertClick(int lineNumber, string rawLine, string[] args)
        {
            if (args.Length < 2 ||
                !TryParseDouble(args[0], out var rawX) ||
                !TryParseDouble(args[1], out var rawY))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid click arguments");
                return;
            }

            var clickCount = 1;
            if (args.Length >= 3 && (!TryParseInt(args[2], out clickCount) || clickCount <= 0))
            {
                AddUnsupportedInstruction(lineNumber, rawLine, "Invalid click count");
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.MouseClick.ToString(),
                PositionX = ScaleCoordinate(rawX),
                PositionY = ScaleCoordinate(rawY),
                ClickCount = Math.Clamp(clickCount, 1, 1000),
                ClickIntervalMilliseconds = DefaultClickIntervalMilliseconds,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private void AppendOptionalExtraWait(int lineNumber, string rawLine, string delayToken)
        {
            if (!TryParseDouble(delayToken, out var extraSeconds) || extraSeconds < 0)
            {
                _warnings.Add($"Line {lineNumber}: ignored invalid extra delay '{delayToken}' in '{rawLine}'.");
                return;
            }

            var milliseconds = (int)Math.Round(extraSeconds * 1000.0, MidpointRounding.AwayFromZero);
            if (milliseconds <= 0)
            {
                return;
            }

            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.Wait.ToString(),
                WaitMode = WaitModeType.Time.ToString(),
                WaitTimeMilliseconds = milliseconds,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private bool TryResolveActiveBinding(
            int lineNumber,
            string rawLine,
            string pointName,
            out ActiveMonkeyBinding binding)
        {
            if (_activeBindings.TryGetValue(pointName, out binding))
            {
                return true;
            }

            AddUnsupportedInstruction(
                lineNumber,
                rawLine,
                $"Point '{pointName}' has no active placed monkey");
            return false;
        }

        private void AddUnsupportedInstruction(int lineNumber, string rawLine, string reason)
        {
            _unsupportedCommandCount++;
            _warnings.Add($"Line {lineNumber}: {reason} -> '{rawLine}'.");
            AddCommentInstruction($"[未适配指令] {rawLine}");
        }

        private void AddCommentInstruction(string content)
        {
            _instructions.Add(new ScriptInstructionDocument
            {
                CommandType = ScriptCommandType.Comment.ToString(),
                CommentContent = content,
                IntervalToNextInstructionMs = DefaultInstructionIntervalMilliseconds
            });
        }

        private static double ScaleCoordinate(double value)
        {
            return Math.Round(value * CoordinateScale, 1, MidpointRounding.AwayFromZero);
        }

        private static string NormalizePunctuation(string text)
        {
            return text
                .Replace('（', '(')
                .Replace('）', ')')
                .Replace('，', ',');
        }

        private static bool TryParseInt(string text, out int value)
        {
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseDouble(string text, out double value)
        {
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private readonly record struct ActiveMonkeyBinding(string BindingId, string ObjectId);
    }
}
