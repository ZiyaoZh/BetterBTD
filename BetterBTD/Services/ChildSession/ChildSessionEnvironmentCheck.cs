using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BetterBTD.Services.Shell.Localization;
using Microsoft.Win32;

namespace BetterBTD.Services.ChildSession;

public enum ChildSessionIssueSeverity
{
    Error,
    Warning,
    Pass,
}

public enum ChildSessionCheckId
{
    OsTooOld,
    TermServiceDisabled,
    TermServiceNotRunning,
    RdpHostDisabled,
    PasswordLessSignIn,
    ServiceDllHijacked,
    ServiceDllCorrupted,
    ServiceKeyDeviated,
    CrackToolPersistence,
    TermsrvIntegrity,
}

internal readonly record struct ServiceDllEntry(
    bool Exists,
    RegistryValueKind Kind,
    string? Value,
    bool Unreadable);

internal sealed record ServiceKeyDeviation(string Field, string Current, string Expected);

internal sealed record CrackToolPersistenceItem(string Kind, string Target, string Detail);

internal sealed record ChildSessionCheckIssue(
    ChildSessionCheckId Id,
    ChildSessionIssueSeverity Severity,
    string Title,
    string Summary,
    string Detail,
    bool CanFix);

internal sealed record TermServiceSnapshot(
    bool Exists,
    string StartType,
    bool IsDisabled,
    string State,
    bool IsRunning,
    string? QueryError);

internal static class ChildSessionEnvironmentCheck
{
    internal const string PasswordLessRegistryPath =
        @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
    internal const string TerminalServerRegistryPath =
        @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    internal const string TerminalServerPolicyRegistryPath =
        @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    internal const string TermServiceKeyPath =
        @"SYSTEM\CurrentControlSet\Services\TermService";
    internal const string TermServiceParametersRegistryPath =
        @"SYSTEM\CurrentControlSet\Services\TermService\Parameters";
    internal const string DefaultServiceDll = @"%SystemRoot%\System32\termsrv.dll";

    private static readonly string[] CrackToolKeywords =
    [
        "rdpwrap",
        "rdp wrapper",
        "superrdp",
        "endpwrap",
        "rdpconf",
        "rdpcheck",
        "autoupdate.bat",
    ];

    private static readonly string[] RunKeyPaths =
    [
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run",
    ];

    public static IReadOnlyList<ChildSessionCheckIssue> RunAll(bool includeSlowIntegrityCheck = true)
    {
        var en = IsEnglish();
        var results = new List<ChildSessionCheckIssue>(10);

        // 1. OS / Child Session API export
        var apiAvailable = ChildSessionNativeMethods.IsChildSessionApiAvailable();
        results.Add(apiAvailable
            ? new ChildSessionCheckIssue(
                ChildSessionCheckId.OsTooOld,
                ChildSessionIssueSeverity.Pass,
                en ? "Windows Child Session API" : "系统 Child Session 接口",
                en ? "System exports WTSEnableChildSessions." : "系统已导出 WTSEnableChildSessions 接口。",
                en ? "Windows 10 1803 or newer is required for Child Sessions." : "检查 wtsapi32.dll 是否导出 WTSEnableChildSessions（Windows 10 1803 起支持）。",
                CanFix: false)
            : new ChildSessionCheckIssue(
                ChildSessionCheckId.OsTooOld,
                ChildSessionIssueSeverity.Error,
                en ? "Windows Version Too Old" : "系统版本过低",
                en ? "WTSEnableChildSessions is missing; Desktop Clone cannot start." : "当前系统不支持 Child Session，桌面分身无法使用。",
                en ? "Upgrade to Windows 10 1803 or newer (Pro/Enterprise/Education)." : "桌面分身依赖 Windows 10 1803 起提供的 Child Session 接口，请升级系统。",
                CanFix: false));

        // 2 & 3. TermService startup type & running state
        var service = QueryTermService();
        if (!service.Exists)
        {
            results.Add(new ChildSessionCheckIssue(
                ChildSessionCheckId.TermServiceDisabled,
                ChildSessionIssueSeverity.Error,
                en ? "Remote Desktop Service Missing" : "远程桌面服务状态异常",
                service.QueryError ?? (en ? "Unable to query TermService." : "无法查询 TermService 服务。"),
                en ? "Confirm Remote Desktop Services (TermService) is installed on this Windows edition." : "请确认当前 Windows 版本包含远程桌面服务（TermService）。",
                CanFix: false));
            results.Add(new ChildSessionCheckIssue(
                ChildSessionCheckId.TermServiceNotRunning,
                ChildSessionIssueSeverity.Error,
                en ? "Remote Desktop Service Not Running" : "远程桌面服务未运行",
                en ? "TermService cannot be queried." : "TermService 当前无法查询或未运行。",
                en ? "Ensure TermService exists and can be started." : "请先确保 TermService 存在并可正常启动。",
                CanFix: false));
        }
        else
        {
            results.Add(service.IsDisabled
                ? new ChildSessionCheckIssue(
                    ChildSessionCheckId.TermServiceDisabled,
                    ChildSessionIssueSeverity.Error,
                    en ? "Remote Desktop Service Disabled" : "远程桌面服务已被禁用",
                    en ? "TermService startup type is Disabled." : "TermService 启动类型为「禁用」，桌面分身无法建立会话。",
                    en ? "Change TermService startup type to Manual (Demand) and start it." : "可将 TermService 启动类型恢复为「手动」并启动服务。支持一键修复。",
                    CanFix: true)
                : new ChildSessionCheckIssue(
                    ChildSessionCheckId.TermServiceDisabled,
                    ChildSessionIssueSeverity.Pass,
                    en ? "Remote Desktop Service Startup Type" : "远程桌面服务启动类型",
                    en ? $"Startup type: {service.StartType}" : $"当前启动类型：{service.StartType}",
                    en ? "Checks whether TermService startup type is set to Disabled." : "检查 TermService 启动类型是否为「禁用」。",
                    CanFix: false));

            results.Add(service.IsRunning
                ? new ChildSessionCheckIssue(
                    ChildSessionCheckId.TermServiceNotRunning,
                    ChildSessionIssueSeverity.Pass,
                    en ? "Remote Desktop Service State" : "远程桌面服务运行状态",
                    en ? $"State: {service.State}" : $"当前状态：{service.State}",
                    en ? "Checks whether TermService is currently running." : "检查 TermService 是否处于运行状态。",
                    CanFix: false)
                : new ChildSessionCheckIssue(
                    ChildSessionCheckId.TermServiceNotRunning,
                    ChildSessionIssueSeverity.Error,
                    en ? "Remote Desktop Service Not Running" : "远程桌面服务未运行",
                    en ? $"TermService state is {service.State}." : $"TermService 当前状态为 {service.State}，分身无法建立会话。",
                    en ? "Start TermService. If it stops immediately, inspect Windows Event Viewer." : "尝试启动 TermService；若启动后立刻停止，请查看系统事件日志。支持一键修复。",
                    CanFix: true));
        }

        // 4. fDenyTSConnections (local vs policy)
        var policyDeny = TryReadDword(Registry.LocalMachine, TerminalServerPolicyRegistryPath, "fDenyTSConnections");
        var localDeny = TryReadDword(Registry.LocalMachine, TerminalServerRegistryPath, "fDenyTSConnections");
        results.Add(EvaluateRdpHostSetting(policyDeny, localDeny, en));

        // 5. Windows Hello PasswordLess (informational)
        var passwordLess = TryReadDword(Registry.LocalMachine, PasswordLessRegistryPath, "DevicePasswordLessBuildVersion");
        results.Add(new ChildSessionCheckIssue(
            ChildSessionCheckId.PasswordLessSignIn,
            ChildSessionIssueSeverity.Pass,
            en ? "Windows Hello Sign-in Setting" : "Windows Hello 登录配置",
            en
                ? $"DevicePasswordLessBuildVersion = {passwordLess?.ToString() ?? "Not set"} (info only)"
                : $"DevicePasswordLessBuildVersion = {passwordLess?.ToString() ?? "未设置"}（仅供参考）",
            en
                ? "Informational only. If RDP repeatedly asks for a password or rejects PIN, save your Windows password via Auto-Login in the clone window."
                : "仅展示参考值，值为 2 时也可能正常连接。若每次都弹密码框或 PIN 登录失败，可在分身窗口点击「自动登录」保存账户密码。",
            CanFix: false));

        // 6 & 7. ServiceDll hijacked / corrupted
        var serviceDllEntry = ReadServiceDllEntry();
        results.Add(EvaluateServiceDllHijack(serviceDllEntry, en));
        results.Add(EvaluateServiceDllCorruption(serviceDllEntry, en));

        // 8. TermService key deviations
        var deviations = ReadServiceKeyDeviations();
        results.Add(deviations.Count == 0
            ? new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceKeyDeviated,
                ChildSessionIssueSeverity.Pass,
                en ? "TermService Registry Keys" : "TermService 服务注册表项",
                en ? "ImagePath, ObjectName, and Dependencies match defaults." : "ImagePath、ObjectName 与关键服务依赖正常。",
                en ? "Checks whether TermService registry values were overwritten by third-party tools." : "检查 TermService 的服务注册表项是否被第三方工具整体覆盖。",
                CanFix: false)
            : new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceKeyDeviated,
                ChildSessionIssueSeverity.Error,
                en ? "TermService Registry Modified" : "服务注册表项偏离默认配置",
                en
                    ? $"Detected {deviations.Count} unexpected field(s): {string.Join(", ", deviations.Select(d => d.Field))}."
                    : $"检测到 {deviations.Count} 处异常字段：{string.Join("、", deviations.Select(d => d.Field))}。",
                string.Join(
                    Environment.NewLine,
                    deviations.Select(d => $"{d.Field}: {d.Current} -> {d.Expected}")),
                CanFix: true));

        // 9. Crack tool persistence (Scheduled Tasks + Run keys)
        var persistenceItems = FindCrackToolPersistence();
        results.Add(persistenceItems.Count == 0
            ? new ChildSessionCheckIssue(
                ChildSessionCheckId.CrackToolPersistence,
                ChildSessionIssueSeverity.Pass,
                en ? "RDP Patch Startup Entries" : "RDP 破解工具自启残留",
                en ? "No RDP Wrapper / SuperRDP scheduled tasks or Run entries detected." : "未检测到 RDP Wrapper / SuperRDP 计划任务或自启残留。",
                en ? "Checks Task Scheduler and Run registry keys for third-party RDP patch persistence." : "检查计划任务与注册表 Run 自启项中是否留有 RDP 破解工具持久化项。",
                CanFix: false)
            : new ChildSessionCheckIssue(
                ChildSessionCheckId.CrackToolPersistence,
                ChildSessionIssueSeverity.Warning,
                en ? "RDP Patch Persistence Detected" : "存在破解工具的开机自启项",
                en
                    ? $"Found {persistenceItems.Count} persistence item(s) that may re-hijack termsrv.dll after reboot."
                    : $"发现 {persistenceItems.Count} 处持久化项，重启后可能再次接管 termsrv.dll。",
                string.Join(
                    Environment.NewLine,
                    persistenceItems.Select(p => $"[{p.Kind}] {p.Target} ({p.Detail})")),
                CanFix: true));

        // 10. termsrv.dll integrity via sfc /verifyfile
        results.Add(CheckTermsrvIntegrity(includeSlowIntegrityCheck, en));

        return results;
    }

    internal static ChildSessionCheckIssue EvaluateRdpHostSetting(int? policyDeny, int? localDeny, bool en)
    {
        if (policyDeny == 1)
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.RdpHostDisabled,
                ChildSessionIssueSeverity.Error,
                en ? "Remote Desktop Disabled by Group Policy" : "远程桌面主机被组策略关闭",
                en ? "Group Policy sets fDenyTSConnections = 1." : "组策略将 fDenyTSConnections 设为 1，本机修改会被覆盖。",
                en
                    ? "Open gpedit.msc -> Computer Configuration -> Administrative Templates -> Windows Components -> Remote Desktop Services -> Remote Desktop Session Host -> Connections -> Enable 'Allow users to connect remotely by using Remote Desktop Services'."
                    : "请在 gpedit.msc 的「计算机配置 → 管理模板 → Windows 组件 → 远程桌面服务 → 远程桌面会话主机 → 连接」中启用「允许用户通过使用远程桌面服务进行远程连接」。",
                CanFix: false);
        }

        if (localDeny == 1)
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.RdpHostDisabled,
                ChildSessionIssueSeverity.Error,
                en ? "Remote Desktop Host Disabled" : "远程桌面主机已关闭",
                en ? "Registry fDenyTSConnections is 1 (Remote Desktop disabled)." : "注册表 fDenyTSConnections = 1，本机远程桌面未开启。",
                en ? "Enable Remote Desktop in Windows Settings or use Repair to set fDenyTSConnections = 0." : "可在 Windows 设置中开启远程桌面，或点击「尝试修复」改为 0 并重启远程桌面服务。",
                CanFix: true);
        }

        return new ChildSessionCheckIssue(
            ChildSessionCheckId.RdpHostDisabled,
            ChildSessionIssueSeverity.Pass,
            en ? "Remote Desktop Host Setting" : "远程桌面主机开关",
            en ? $"fDenyTSConnections = {localDeny?.ToString() ?? "0"}" : $"fDenyTSConnections = {localDeny?.ToString() ?? "0"}",
            en ? "Checks whether fDenyTSConnections disables local RDP connections." : "检查注册表 fDenyTSConnections 是否关闭了远程桌面。",
            CanFix: false);
    }

    internal static ChildSessionCheckIssue EvaluateServiceDllHijack(ServiceDllEntry entry, bool en)
    {
        if (entry.Unreadable || !entry.Exists || string.IsNullOrWhiteSpace(entry.Value))
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceDllHijacked,
                ChildSessionIssueSeverity.Pass,
                en ? "Third-party RDP Patch Check" : "第三方 RDP 补丁检查",
                en ? "ServiceDll is missing or unreadable (see corruption check)." : "ServiceDll 缺失或无法读取（见损坏检查项）。",
                en ? "Checks whether TermService ServiceDll points to native termsrv.dll." : "检查 ServiceDll 是否指向原生 termsrv.dll。",
                CanFix: false);
        }

        if (IsServiceDllHijacked(entry.Value))
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceDllHijacked,
                ChildSessionIssueSeverity.Error,
                en ? "TermService Hijacked by Third-Party DLL" : "远程桌面服务被第三方补丁接管",
                en ? $"Current ServiceDll: {entry.Value}" : $"当前 ServiceDll 指向：{entry.Value}",
                en
                    ? "Tools like RDP Wrapper or SuperRDP replace ServiceDll and frequently break Windows Child Sessions. Repair backs up the current value and restores native termsrv.dll."
                    : "RDP Wrapper、SuperRDP 等工具会替换 ServiceDll 并导致桌面分身失败。一键修复会先备份当前值再恢复为原生 termsrv.dll。",
                CanFix: true);
        }

        return new ChildSessionCheckIssue(
            ChildSessionCheckId.ServiceDllHijacked,
            ChildSessionIssueSeverity.Pass,
            en ? "Third-party RDP Patch Check" : "第三方 RDP 补丁检查",
            en ? $"ServiceDll: {entry.Value}" : $"ServiceDll：{entry.Value}",
            en ? "Checks whether ServiceDll points to native termsrv.dll." : "检查 ServiceDll 是否指向原生 termsrv.dll。",
            CanFix: false);
    }

    internal static ChildSessionCheckIssue EvaluateServiceDllCorruption(ServiceDllEntry entry, bool en)
    {
        if (entry.Unreadable)
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceDllCorrupted,
                ChildSessionIssueSeverity.Warning,
                en ? "ServiceDll Unreadable" : "无法读取 ServiceDll",
                en ? "Insufficient permissions or I/O error reading TermService\\Parameters\\ServiceDll." : "读取 TermService\\Parameters\\ServiceDll 失败（可能权限不足）。",
                en ? "Run BetterBTD as administrator to inspect and repair ServiceDll." : "请以管理员身份运行 BetterBTD 以检查或修复 ServiceDll。",
                CanFix: false);
        }

        if (!entry.Exists || entry.Kind != RegistryValueKind.ExpandString || string.IsNullOrWhiteSpace(entry.Value))
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.ServiceDllCorrupted,
                ChildSessionIssueSeverity.Error,
                en ? "ServiceDll Value Corrupted" : "ServiceDll 的值已损坏",
                en
                    ? $"Exists: {entry.Exists}, Kind: {entry.Kind}"
                    : $"存在：{entry.Exists}，类型：{entry.Kind}",
                en
                    ? "ServiceDll must exist with type REG_EXPAND_SZ pointing to %SystemRoot%\\System32\\termsrv.dll."
                    : "ServiceDll 必须存在且类型为 REG_EXPAND_SZ，指向 %SystemRoot%\\System32\\termsrv.dll。支持一键修复。",
                CanFix: true);
        }

        return new ChildSessionCheckIssue(
            ChildSessionCheckId.ServiceDllCorrupted,
            ChildSessionIssueSeverity.Pass,
            en ? "ServiceDll Integrity" : "ServiceDll 值类型检查",
            en ? $"Kind: {entry.Kind}" : $"值类型：{entry.Kind}",
            en ? "Checks whether ServiceDll exists and has type REG_EXPAND_SZ." : "检查 ServiceDll 是否存在且类型为 REG_EXPAND_SZ。",
            CanFix: false);
    }

    internal static bool IsServiceDllHijacked(string? serviceDll)
    {
        if (string.IsNullOrWhiteSpace(serviceDll))
        {
            return false;
        }

        var trimmed = serviceDll.Trim().Trim('"');
        var expanded = Environment.ExpandEnvironmentVariables(trimmed);
        var expectedExpanded = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "termsrv.dll");

        if (string.Equals(trimmed, DefaultServiceDll, StringComparison.OrdinalIgnoreCase)
            || string.Equals(expanded, expectedExpanded, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    internal static IReadOnlyList<ServiceKeyDeviation> FindServiceKeyDeviations(
        string? imagePath,
        string? objectName,
        IReadOnlyList<string>? dependencies)
    {
        var deviations = new List<ServiceKeyDeviation>();
        if (string.IsNullOrWhiteSpace(imagePath)
            || !imagePath.Contains("svchost.exe", StringComparison.OrdinalIgnoreCase)
            || !imagePath.Contains("NetworkService", StringComparison.OrdinalIgnoreCase))
        {
            deviations.Add(new ServiceKeyDeviation(
                "ImagePath",
                imagePath ?? "(missing)",
                @"%SystemRoot%\System32\svchost.exe -k NetworkService"));
        }

        if (string.IsNullOrWhiteSpace(objectName)
            || !objectName.Contains("NetworkService", StringComparison.OrdinalIgnoreCase))
        {
            deviations.Add(new ServiceKeyDeviation(
                "ObjectName",
                objectName ?? "(missing)",
                @"NT Authority\NetworkService"));
        }

        var deps = dependencies ?? [];
        if (!deps.Any(d => string.Equals(d, "RPCSS", StringComparison.OrdinalIgnoreCase)))
        {
            deviations.Add(new ServiceKeyDeviation(
                "DependOnService",
                deps.Count == 0 ? "(empty)" : string.Join(", ", deps),
                "RPCSS"));
        }

        return deviations;
    }

    internal static bool ContainsCrackToolKeyword(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        foreach (var keyword in CrackToolKeywords)
        {
            if (text.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string BuildSummary(IReadOnlyList<ChildSessionCheckIssue> issues)
    {
        var sb = new StringBuilder();
        foreach (var issue in issues)
        {
            sb.Append('[')
                .Append(issue.Severity)
                .Append("] ")
                .Append(issue.Title)
                .Append(": ")
                .AppendLine(issue.Summary);
        }

        return sb.ToString().TrimEnd();
    }

    internal static ServiceDllEntry ReadServiceDllEntry()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(TermServiceParametersRegistryPath, writable: false);
            if (key is null)
            {
                return new ServiceDllEntry(false, RegistryValueKind.Unknown, null, Unreadable: false);
            }

            if (!key.GetValueNames().Any(n => string.Equals(n, "ServiceDll", StringComparison.OrdinalIgnoreCase)))
            {
                return new ServiceDllEntry(false, RegistryValueKind.Unknown, null, Unreadable: false);
            }

            var kind = key.GetValueKind("ServiceDll");
            var rawValue = key.GetValue("ServiceDll", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            return new ServiceDllEntry(true, kind, rawValue, Unreadable: false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return new ServiceDllEntry(false, RegistryValueKind.Unknown, null, Unreadable: true);
        }
    }

    internal static IReadOnlyList<ServiceKeyDeviation> ReadServiceKeyDeviations()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(TermServiceKeyPath, writable: false);
            if (key is null)
            {
                return [];
            }

            var imagePath = key.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            var objectName = key.GetValue("ObjectName") as string;
            var dependencies = key.GetValue("DependOnService") as string[];
            return FindServiceKeyDeviations(imagePath, objectName, dependencies);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<CrackToolPersistenceItem> FindCrackToolPersistence()
    {
        var items = new List<CrackToolPersistenceItem>();

        // 1. Registry Run keys (HKLM & HKCU)
        foreach (var (hive, hiveName) in new[] { (Registry.LocalMachine, "HKLM"), (Registry.CurrentUser, "HKCU") })
        {
            foreach (var subPath in RunKeyPaths)
            {
                try
                {
                    using var key = hive.OpenSubKey(subPath, writable: false);
                    if (key is null)
                    {
                        continue;
                    }

                    foreach (var valueName in key.GetValueNames())
                    {
                        var value = key.GetValue(valueName)?.ToString();
                        if (ContainsCrackToolKeyword(valueName) || ContainsCrackToolKeyword(value))
                        {
                            items.Add(new CrackToolPersistenceItem(
                                "run",
                                $"{hiveName}\\{subPath} -> {valueName}",
                                value ?? string.Empty));
                        }
                    }
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                }
            }
        }

        // 2. Scheduled tasks via schtasks /query /fo CSV /v
        var (output, exitCode) = RunProcess("schtasks.exe", "/query /fo CSV /v /nh", TimeSpan.FromSeconds(5));
        if (exitCode == 0 && !string.IsNullOrWhiteSpace(output))
        {
            var seenTasks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var reader = new StringReader(output);
            while (reader.ReadLine() is { } line)
            {
                if (!ContainsCrackToolKeyword(line))
                {
                    continue;
                }

                var taskName = ExtractFirstCsvColumn(line);
                if (!string.IsNullOrWhiteSpace(taskName) && seenTasks.Add(taskName))
                {
                    items.Add(new CrackToolPersistenceItem("task", taskName, "Matched RDP patch keyword"));
                }
            }
        }

        return items;
    }

    internal static TermServiceSnapshot QueryTermService()
    {
        var (qcOutput, qcCode) = RunProcess("sc.exe", "qc TermService", TimeSpan.FromSeconds(3));
        var (queryOutput, queryCode) = RunProcess("sc.exe", "query TermService", TimeSpan.FromSeconds(3));
        if (qcCode != 0 && queryCode != 0)
        {
            return new TermServiceSnapshot(false, "Unknown", false, "Unknown", false, qcOutput ?? queryOutput);
        }

        var isDisabled = qcOutput?.Contains("DISABLED", StringComparison.OrdinalIgnoreCase) == true;
        var startType = isDisabled
            ? "DISABLED"
            : qcOutput?.Contains("DEMAND_START", StringComparison.OrdinalIgnoreCase) == true
                ? "DEMAND_START"
                : qcOutput?.Contains("AUTO_START", StringComparison.OrdinalIgnoreCase) == true
                    ? "AUTO_START"
                    : "UNKNOWN";

        var isRunning = queryOutput?.Contains("RUNNING", StringComparison.OrdinalIgnoreCase) == true;
        var state = isRunning
            ? "RUNNING"
            : queryOutput?.Contains("STOPPED", StringComparison.OrdinalIgnoreCase) == true
                ? "STOPPED"
                : "UNKNOWN";

        return new TermServiceSnapshot(true, startType, isDisabled, state, isRunning, null);
    }

    private static ChildSessionCheckIssue CheckTermsrvIntegrity(bool includeSlowCheck, bool en)
    {
        var termsrvPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            "termsrv.dll");

        if (!File.Exists(termsrvPath))
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.TermsrvIntegrity,
                ChildSessionIssueSeverity.Error,
                en ? "termsrv.dll Missing" : "termsrv.dll 缺失",
                en ? $"{termsrvPath} does not exist." : $"未找到 {termsrvPath}。",
                en ? "Run 'sfc /scannow' from an elevated command prompt to restore system files." : "请以管理员身份运行 sfc /scannow 修复系统文件。",
                CanFix: false);
        }

        if (!includeSlowCheck)
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.TermsrvIntegrity,
                ChildSessionIssueSeverity.Pass,
                en ? "termsrv.dll File Check" : "termsrv.dll 文件检查",
                en ? "File exists (deep sfc check skipped)." : "文件存在（已跳过 sfc 深度校验）。",
                en ? "Checks whether System32\\termsrv.dll matches Windows component store." : "检查 System32\\termsrv.dll 与系统组件库是否一致。",
                CanFix: false);
        }

        var (output, exitCode) = RunProcess("sfc.exe", $"/verifyfile=\"{termsrvPath}\"", TimeSpan.FromSeconds(15));
        if (exitCode == 0)
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.TermsrvIntegrity,
                ChildSessionIssueSeverity.Pass,
                en ? "termsrv.dll System Integrity" : "termsrv.dll 系统完整性",
                en ? "sfc /verifyfile passed." : "sfc /verifyfile 校验通过。",
                en ? "Checks whether termsrv.dll matches Windows component store." : "检查 termsrv.dll 与系统组件库是否一致。",
                CanFix: false);
        }

        var normalized = output?.Trim() ?? string.Empty;
        if (normalized.Contains("administrator", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("管理员", StringComparison.OrdinalIgnoreCase))
        {
            return new ChildSessionCheckIssue(
                ChildSessionCheckId.TermsrvIntegrity,
                ChildSessionIssueSeverity.Pass,
                en ? "termsrv.dll System Integrity" : "termsrv.dll 系统完整性",
                en ? "Requires administrator privileges to run sfc /verifyfile." : "需要管理员权限才能运行 sfc /verifyfile（已跳过）。",
                en ? "Run BetterBTD as administrator if you suspect termsrv.dll was patched in place." : "如怀疑 termsrv.dll 被直接打过补丁，可以管理员身份运行后重检。",
                CanFix: false);
        }

        return new ChildSessionCheckIssue(
            ChildSessionCheckId.TermsrvIntegrity,
            ChildSessionIssueSeverity.Warning,
            en ? "termsrv.dll Integrity Mismatch" : "termsrv.dll 与系统组件库不一致",
            en ? "sfc /verifyfile reported an integrity issue or could not verify." : "sfc /verifyfile 检测到不一致或校验未通过。",
            string.IsNullOrWhiteSpace(normalized)
                ? (en ? "Run 'sfc /scannow' from an elevated terminal to repair termsrv.dll." : "请以管理员身份运行 sfc /scannow 修复 termsrv.dll。")
                : normalized,
            CanFix: false);
    }

    private static int? TryReadDword(RegistryKey root, string subPath, string valueName)
    {
        try
        {
            using var key = root.OpenSubKey(subPath, writable: false);
            return key?.GetValue(valueName) is int value ? value : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal static (string? Output, int ExitCode) RunProcess(string fileName, string arguments, TimeSpan timeout)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = fileName,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                },
            };

            if (!process.Start())
            {
                return (null, -1);
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                }

                return (null, -1);
            }

            var output = outputTask.GetAwaiter().GetResult();
            var error = errorTask.GetAwaiter().GetResult();
            return (string.IsNullOrWhiteSpace(output) ? error : output, process.ExitCode);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return (ex.Message, -1);
        }
    }

    private static string? ExtractFirstCsvColumn(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        if (line[0] == '"')
        {
            var end = line.IndexOf('"', 1);
            if (end > 1)
            {
                return line[1..end];
            }
        }

        var comma = line.IndexOf(',');
        return comma > 0 ? line[..comma].Trim('"') : line.Trim('"');
    }

    private static bool IsEnglish()
    {
        return string.Equals(
            LocalizationService.Instance.LanguageCode,
            "en-US",
            StringComparison.OrdinalIgnoreCase);
    }
}
