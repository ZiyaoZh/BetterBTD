using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using BetterBTD.Core.AutoTasks.Runtime;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Models.GameElements;
using BetterBTD.Models.RobotControl;

namespace BetterBTD.Core.RobotControl;

internal readonly record struct NetworkAddressCandidate(
    IPAddress Address,
    NetworkInterfaceType InterfaceType,
    string Name,
    string Description,
    bool HasIPv4Gateway);

public static class RobotTaskConstants
{
    public const string TaskKey = "robot";
    public const int DefaultListenPort = 18766;
    public const string DefaultListenUrl = "http://127.0.0.1:18766/";
    public const string DefaultLanListenUrl = "http://0.0.0.0:18766/";
    public const int MinAccessTokenLength = 8;

    private const string DefaultTokenPrefix = "BTBTD-";
    private const string DefaultTokenAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private static readonly string[] VirtualAdapterKeywords =
    [
        "virtual",
        "vmware",
        "virtualbox",
        "vbox",
        "hyper-v",
        "vethernet",
        "wsl",
        "docker",
        "tunnel",
        "wintun",
        "wireguard",
        "tailscale",
        "zerotier",
        "clash",
        "mihomo",
        "meta",
        "vpn",
        "openvpn",
        "tap-",
        "tap ",
        "bluetooth",
        "pseudo",
        "loopback",
        "npcap",
        "hamachi",
        "radmin"
    ];

    public static string BuildListenUrl(string host, string? currentListenUrl = null)
    {
        var port = DefaultListenPort;
        if (!string.IsNullOrWhiteSpace(currentListenUrl) &&
            Uri.TryCreate(currentListenUrl.Trim(), UriKind.Absolute, out var currentUri) &&
            currentUri.Port is > 0 and <= 65535)
        {
            port = currentUri.Port;
        }

        return $"http://{host}:{port}/";
    }

    public static bool TryGetLocalLanIPv4Address(out string ipAddress)
    {
        var candidates = new List<NetworkAddressCandidate>();
        foreach (var networkInterface in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            IPInterfaceProperties ipProperties;
            try
            {
                ipProperties = networkInterface.GetIPProperties();
            }
            catch (NetworkInformationException)
            {
                continue;
            }

            var hasIPv4Gateway = ipProperties.GatewayAddresses.Any(static gateway =>
                gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                !gateway.Address.Equals(IPAddress.Any));

            foreach (var unicast in ipProperties.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                candidates.Add(new NetworkAddressCandidate(
                    unicast.Address,
                    networkInterface.NetworkInterfaceType,
                    networkInterface.Name ?? string.Empty,
                    networkInterface.Description ?? string.Empty,
                    hasIPv4Gateway));
            }
        }

        return TrySelectPreferredLanIPv4Address(candidates, out ipAddress);
    }

    internal static bool TrySelectPreferredLanIPv4Address(
        IEnumerable<NetworkAddressCandidate> candidates,
        out string ipAddress)
    {
        ArgumentNullException.ThrowIfNull(candidates);

        var best = candidates
            .Where(static candidate => IsEligibleLanIPv4(candidate))
            .OrderByDescending(static candidate => ScoreLanCandidate(candidate))
            .ThenByDescending(static candidate => candidate.HasIPv4Gateway)
            .ThenBy(static candidate => candidate.Address.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();

        if (best.Address is null)
        {
            ipAddress = string.Empty;
            return false;
        }

        ipAddress = best.Address.ToString();
        return true;
    }

    private static bool IsEligibleLanIPv4(NetworkAddressCandidate candidate)
    {
        if (candidate.Address is null ||
            candidate.Address.AddressFamily != AddressFamily.InterNetwork ||
            candidate.InterfaceType == NetworkInterfaceType.Loopback ||
            IPAddress.IsLoopback(candidate.Address) ||
            candidate.Address.Equals(IPAddress.Any) ||
            candidate.Address.Equals(IPAddress.Broadcast))
        {
            return false;
        }

        var bytes = candidate.Address.GetAddressBytes();
        // Exclude APIPA link-local (169.254.0.0/16) and RFC 2544 benchmark/fake-IP tunnel range (198.18.0.0/15).
        if ((bytes[0] == 169 && bytes[1] == 254) ||
            (bytes[0] == 198 && (bytes[1] == 18 || bytes[1] == 19)))
        {
            return false;
        }

        return true;
    }

    private static int ScoreLanCandidate(NetworkAddressCandidate candidate)
    {
        var score = 0;

        score += candidate.InterfaceType switch
        {
            NetworkInterfaceType.Ethernet or
            NetworkInterfaceType.GigabitEthernet or
            NetworkInterfaceType.FastEthernetT or
            NetworkInterfaceType.FastEthernetFx or
            NetworkInterfaceType.Ethernet3Megabit or
            NetworkInterfaceType.Wireless80211 => 40,
            NetworkInterfaceType.Tunnel or
            NetworkInterfaceType.Ppp or
            NetworkInterfaceType.Unknown or
            (NetworkInterfaceType)53 => -40,
            _ => 0
        };

        if (IsVirtualOrTunnelAdapter(candidate.Name, candidate.Description))
        {
            score -= 60;
        }

        if (candidate.HasIPv4Gateway)
        {
            score += 50;
        }

        var bytes = candidate.Address.GetAddressBytes();
        if (bytes[0] == 192 && bytes[1] == 168)
        {
            score += 35;
        }
        else if (bytes[0] == 10)
        {
            score += 25;
        }
        else if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
        {
            score += 20;
        }
        else if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
        {
            score -= 10;
        }

        return score;
    }

    private static bool IsVirtualOrTunnelAdapter(string name, string description)
    {
        foreach (var keyword in VirtualAdapterKeywords)
        {
            if (name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                description.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string GenerateDefaultAccessToken()
    {
        Span<char> suffix = stackalloc char[6];
        for (var i = 0; i < suffix.Length; i++)
        {
            suffix[i] = DefaultTokenAlphabet[RandomNumberGenerator.GetInt32(DefaultTokenAlphabet.Length)];
        }

        return string.Concat(DefaultTokenPrefix, suffix);
    }
}

public sealed class RobotTaskRuntimeOptions
{
    internal RobotTaskConfiguration? Configuration { get; init; }

    public string ListenUrl { get; init; } = RobotTaskConstants.DefaultListenUrl;

    public string AccessToken { get; init; } = string.Empty;

    public int UiAutomationPollIntervalMs { get; init; } = 300;
}

public sealed class RobotActionContext
{
    internal RobotScriptRecovery Recovery { get; init; } = new();
    internal AutoTaskRequest? PreparedTask { get; set; }
    internal RobotTaskConfiguration? Configuration { get; init; }

    public required string OperationId { get; init; }

    public required GameUiSnapshot CurrentSnapshot { get; init; }

    public GameUiSnapshot? ObservedSnapshot { get; set; }

    public required IGameUiStateService GameUiState { get; init; }

    public required GameCaptureService GameCapture { get; init; }

    public required ScriptInputSimulationService InputSimulation { get; init; }

    public required CoordinateTransformService CoordinateTransform { get; init; }
}

public interface IRobotGameAction
{
    string Key { get; }

    RobotActionMetadata Metadata { get; }

    Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context,
        RobotActionRequest request,
        CancellationToken cancellationToken = default);

    Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context,
        RobotActionRequest request,
        IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default);
}

public interface IRobotUiAutomationRule
{
    int Priority { get; }

    string Key { get; }

    bool CanHandle(GameUiSnapshot snapshot);

    Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context,
        IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default);
}

public interface IRobotActionRegistry
{
    IReadOnlyList<RobotActionMetadata> GetMetadata();

    bool TryGetAction(string key, out IRobotGameAction action);
}

public sealed class RobotActionRegistry : IRobotActionRegistry
{
    private static readonly Lazy<RobotActionRegistry> InstanceHolder =
        new(() => new RobotActionRegistry(RobotGameActionCatalog.CreateDefaultActions()));

    private readonly IReadOnlyDictionary<string, IRobotGameAction> _actions;

    internal RobotActionRegistry(IEnumerable<IRobotGameAction> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);

        _actions = actions
            .GroupBy(static action => action.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.OrdinalIgnoreCase);
    }

    public static RobotActionRegistry Instance => InstanceHolder.Value;

    public IReadOnlyList<RobotActionMetadata> GetMetadata()
    {
        return _actions.Values
            .Select(static action => action.Metadata)
            .OrderBy(static metadata => metadata.Key, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool TryGetAction(string key, out IRobotGameAction action)
    {
        action = null!;
        return !string.IsNullOrWhiteSpace(key) && _actions.TryGetValue(key.Trim(), out action!);
    }
}

public sealed class RobotUiAutomationRuleRegistry
{
    private static readonly Lazy<RobotUiAutomationRuleRegistry> InstanceHolder =
        new(() => new RobotUiAutomationRuleRegistry([]));

    private readonly IReadOnlyList<IRobotUiAutomationRule> _rules;

    internal RobotUiAutomationRuleRegistry(IEnumerable<IRobotUiAutomationRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        _rules = rules
            .OrderByDescending(static rule => rule.Priority)
            .ToArray();
    }

    public static RobotUiAutomationRuleRegistry Instance => InstanceHolder.Value;

    public IReadOnlyList<IRobotUiAutomationRule> Rules => _rules;
}

public static class RobotGameActionCatalog
{
    public const string ClickControl = "click_control";
    public const string InputText = "input_text";
    public const string CreateMultiplayerRoom = "create_multiplayer_room";
    public const string JoinMultiplayerRoom = "join_multiplayer_room";
    public const string SelectHero = "select_hero";
    public const string StartChallenge = "start_challenge";
    public const string SendMoney = "send_money";
    public const string DisableAutoStart = "disable_auto_start";
    public const string StartNextRound = "start_next_round";

    public static IReadOnlyList<IRobotGameAction> CreateDefaultActions()
    {
        return
        [
            new RobotClickControlAction(),
            new RobotInputTextAction(),
            new RobotScriptAction(),
            new BetterBTD.Services.Tasks.RobotControl.RobotAutoTaskAction(),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = CreateMultiplayerRoom,
                DisplayName = "Create multiplayer room",
                Description = "Create a multiplayer room and return the room code.",
                Parameters =
                [
                    EnumParameter("map", "Map", Enum.GetNames<GameMapType>()),
                    EnumParameter("difficulty", "Difficulty", Enum.GetNames<StageDifficulty>()),
                    EnumParameter("mode", "Mode", Enum.GetNames<StageMode>())
                ],
                TimeoutMs = 30000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = JoinMultiplayerRoom,
                DisplayName = "Join multiplayer room",
                Description = "Join an existing multiplayer room by room code.",
                Parameters =
                [
                    StringParameter("roomCode", "Room code")
                ],
                TimeoutMs = 30000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = SelectHero,
                DisplayName = "Select hero",
                Description = "Select the specified hero.",
                Parameters =
                [
                    EnumParameter("hero", "Hero", Enum.GetNames<HeroType>())
                ],
                TimeoutMs = 15000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = StartChallenge,
                DisplayName = "Start challenge",
                Description = "Start the current challenge.",
                TimeoutMs = 10000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = SendMoney,
                DisplayName = "Send money",
                Description = "Send money to the specified player.",
                Parameters =
                [
                    EnumParameter("player", "Player", ["p1", "p2", "p3", "p4"])
                ],
                TimeoutMs = 10000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = DisableAutoStart,
                DisplayName = "Disable auto start",
                Description = "Disable automatic round start.",
                TimeoutMs = 10000
            }),
            new PlaceholderRobotGameAction(new RobotActionMetadata
            {
                IsImplemented = false,
                Key = StartNextRound,
                DisplayName = "Start next round",
                Description = "Start the next round.",
                TimeoutMs = 10000
            })
        ];
    }

    private static RobotActionParameterDescriptor StringParameter(string key, string displayName)
    {
        return new RobotActionParameterDescriptor
        {
            Key = key,
            DisplayName = displayName,
            Type = RobotActionParameterType.String,
            IsRequired = true
        };
    }

    private static RobotActionParameterDescriptor EnumParameter(
        string key,
        string displayName,
        IReadOnlyList<string> allowedValues)
    {
        return new RobotActionParameterDescriptor
        {
            Key = key,
            DisplayName = displayName,
            Type = RobotActionParameterType.Enum,
            IsRequired = true,
            AllowedValues = allowedValues
        };
    }
}

internal sealed class PlaceholderRobotGameAction : IRobotGameAction
{
    public PlaceholderRobotGameAction(RobotActionMetadata metadata)
    {
        Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
    }

    public string Key => Metadata.Key;

    public RobotActionMetadata Metadata { get; }

    public Task<RobotActionPrecheckResult> CheckAsync(
        RobotActionContext context,
        RobotActionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);

        cancellationToken.ThrowIfCancellationRequested();

        if (Metadata.AllowedUiStates.Count > 0 &&
            !Metadata.AllowedUiStates.Contains(context.CurrentSnapshot.State))
        {
            return Task.FromResult(RobotActionPrecheckResult.Reject(
                RobotActionErrorCodes.InvalidGameState,
                $"Current UI state '{context.CurrentSnapshot.State}' cannot execute action '{Key}'.",
                new Dictionary<string, object?>
                {
                    ["currentUiState"] = context.CurrentSnapshot.State.ToString(),
                    ["requiredUiStates"] = Metadata.AllowedUiStates.Select(static state => state.ToString()).ToArray()
                }));
        }

        foreach (var parameter in Metadata.Parameters.Where(static parameter => parameter.IsRequired))
        {
            if (!RobotActionParameterReader.TryGetString(request.Parameters, parameter.Key, out var value) ||
                string.IsNullOrWhiteSpace(value))
            {
                return Task.FromResult(RobotActionPrecheckResult.Reject(
                    RobotActionErrorCodes.InvalidParameter,
                    $"Required parameter '{parameter.Key}' is missing or empty."));
            }

            if (parameter.AllowedValues.Count > 0 &&
                !parameter.AllowedValues.Any(allowed =>
                    string.Equals(allowed, value, StringComparison.OrdinalIgnoreCase)))
            {
                return Task.FromResult(RobotActionPrecheckResult.Reject(
                    RobotActionErrorCodes.InvalidParameter,
                    $"Parameter '{parameter.Key}' value '{value}' is not supported.",
                    new Dictionary<string, object?>
                    {
                        ["parameter"] = parameter.Key,
                        ["allowedValues"] = parameter.AllowedValues
                    }));
            }
        }

        return Task.FromResult(RobotActionPrecheckResult.Success($"Action '{Key}' passed precheck."));
    }

    public Task<RobotActionResult> ExecuteAsync(
        RobotActionContext context,
        RobotActionRequest request,
        IProgress<RobotActionProgress> progress,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(progress);

        cancellationToken.ThrowIfCancellationRequested();

        var message = $"Action '{Key}' is registered but its execution logic is not implemented yet.";
        progress.Report(new RobotActionProgress
        {
            OperationId = context.OperationId,
            Action = Key,
            Status = RobotActionExecutionStatus.Failed,
            Message = message,
            ProgressPercent = 100d
        });

        return Task.FromResult(RobotActionResult.Failed(
            RobotActionErrorCodes.NotImplemented,
            message));
    }
}

internal static class RobotActionParameterReader
{
    public static bool TryGetString(
        IReadOnlyDictionary<string, object?> parameters,
        string key,
        out string value)
    {
        value = string.Empty;

        if (parameters.Count == 0 ||
            !parameters.TryGetValue(key, out var rawValue) ||
            rawValue is null)
        {
            return false;
        }

        switch (rawValue)
        {
            case string stringValue:
                value = stringValue.Trim();
                return true;
            case JsonElement { ValueKind: JsonValueKind.String } jsonElement:
                value = jsonElement.GetString()?.Trim() ?? string.Empty;
                return true;
            case JsonElement { ValueKind: JsonValueKind.Number } jsonElement:
                value = jsonElement.ToString();
                return true;
            case JsonElement { ValueKind: JsonValueKind.True }:
                value = bool.TrueString;
                return true;
            case JsonElement { ValueKind: JsonValueKind.False }:
                value = bool.FalseString;
                return true;
            default:
                value = rawValue.ToString()?.Trim() ?? string.Empty;
                return value.Length > 0;
        }
    }
}
