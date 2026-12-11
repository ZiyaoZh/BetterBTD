using System.IO;
using System.Security.Principal;
using BetterBTD.Services.Shell.Localization;
using Microsoft.Win32;

namespace BetterBTD.Services.ChildSession;

internal sealed record ChildSessionFixResult(bool Success, string Message);

internal static class ChildSessionEnvironmentFixer
{
    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static ChildSessionFixResult Fix(ChildSessionCheckId checkId)
    {
        var en = IsEnglish();
        if (!IsAdministrator())
        {
            return new ChildSessionFixResult(
                false,
                en
                    ? "Administrator privileges are required to modify Windows services or system registry keys. Please restart BetterBTD as Administrator."
                    : "修改 Windows 服务或系统注册表需要管理员权限，请以管理员身份重新启动 BetterBTD 后再尝试修复。");
        }

        return checkId switch
        {
            ChildSessionCheckId.TermServiceDisabled => FixTermServiceDisabled(en),
            ChildSessionCheckId.TermServiceNotRunning => FixTermServiceNotRunning(en),
            ChildSessionCheckId.RdpHostDisabled => FixRdpHostDisabled(en),
            ChildSessionCheckId.ServiceDllHijacked or ChildSessionCheckId.ServiceDllCorrupted => FixServiceDll(en),
            ChildSessionCheckId.ServiceKeyDeviated => FixServiceKeyDeviations(en),
            ChildSessionCheckId.CrackToolPersistence => FixCrackToolPersistence(en),
            _ => new ChildSessionFixResult(
                false,
                en ? "This item does not support automatic repair." : "此检查项暂不支持自动修复。"),
        };
    }

    private static ChildSessionFixResult FixTermServiceDisabled(bool en)
    {
        var (output, exitCode) = ChildSessionEnvironmentCheck.RunProcess(
            "sc.exe",
            "config TermService start= demand",
            TimeSpan.FromSeconds(10));
        if (exitCode != 0)
        {
            return new ChildSessionFixResult(
                false,
                en
                    ? $"Failed to set TermService startup type to Manual: {output}"
                    : $"将 TermService 启动类型改为手动失败：{output}");
        }

        return FixTermServiceNotRunning(en);
    }

    private static ChildSessionFixResult FixTermServiceNotRunning(bool en)
    {
        var (output, exitCode) = ChildSessionEnvironmentCheck.RunProcess(
            "sc.exe",
            "start TermService",
            TimeSpan.FromSeconds(15));

        if (exitCode == 0 || output?.Contains("1056", StringComparison.OrdinalIgnoreCase) == true)
        {
            return new ChildSessionFixResult(
                true,
                en ? "Remote Desktop Service (TermService) is running." : "远程桌面服务（TermService）已启动。");
        }

        return new ChildSessionFixResult(
            false,
            en
                ? $"Failed to start TermService: {output}"
                : $"启动 TermService 失败：{output}");
    }

    private static ChildSessionFixResult FixRdpHostDisabled(bool en)
    {
        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(
                ChildSessionEnvironmentCheck.TerminalServerRegistryPath,
                writable: true);
            if (key is null)
            {
                return new ChildSessionFixResult(
                    false,
                    en ? "Unable to open Terminal Server registry key." : "无法打开 Terminal Server 注册表项。");
            }

            key.SetValue("fDenyTSConnections", 0, RegistryValueKind.DWord);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return new ChildSessionFixResult(false, ex.Message);
        }

        return RestartTermServiceIfSafe(
            en,
            en ? "Enabled local Remote Desktop (fDenyTSConnections = 0)." : "已开启本机远程桌面（fDenyTSConnections = 0）。");
    }

    private static ChildSessionFixResult FixServiceDll(bool en)
    {
        var current = ChildSessionEnvironmentCheck.ReadServiceDllEntry();
        WriteBackupText(
            "ServiceDll_backup.txt",
            $"Exists={current.Exists}\nKind={current.Kind}\nValue={current.Value ?? "(null)"}\n");

        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(
                ChildSessionEnvironmentCheck.TermServiceParametersRegistryPath,
                writable: true);
            if (key is null)
            {
                return new ChildSessionFixResult(
                    false,
                    en ? "Unable to open TermService\\Parameters registry key." : "无法打开 TermService\\Parameters 注册表项。");
            }

            key.SetValue(
                "ServiceDll",
                ChildSessionEnvironmentCheck.DefaultServiceDll,
                RegistryValueKind.ExpandString);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return new ChildSessionFixResult(false, ex.Message);
        }

        return RestartTermServiceIfSafe(
            en,
            en ? "Restored ServiceDll to native termsrv.dll (backup saved)." : "已备份并恢复 ServiceDll 为原生 termsrv.dll。");
    }

    private static ChildSessionFixResult FixServiceKeyDeviations(bool en)
    {
        var deviations = ChildSessionEnvironmentCheck.ReadServiceKeyDeviations();
        if (deviations.Count == 0)
        {
            return new ChildSessionFixResult(
                true,
                en ? "TermService registry keys already match defaults." : "TermService 注册表项已正常。");
        }

        WriteBackupText(
            "TermServiceKey_backup.txt",
            string.Join(Environment.NewLine, deviations.Select(d => $"{d.Field}={d.Current}")));

        try
        {
            using var key = Registry.LocalMachine.CreateSubKey(
                ChildSessionEnvironmentCheck.TermServiceKeyPath,
                writable: true);
            if (key is null)
            {
                return new ChildSessionFixResult(
                    false,
                    en ? "Unable to open TermService registry key." : "无法打开 TermService 注册表项。");
            }

            foreach (var deviation in deviations)
            {
                switch (deviation.Field)
                {
                    case "ImagePath":
                        key.SetValue(
                            "ImagePath",
                            @"%SystemRoot%\System32\svchost.exe -k NetworkService",
                            RegistryValueKind.ExpandString);
                        break;
                    case "ObjectName":
                        key.SetValue("ObjectName", @"NT Authority\NetworkService", RegistryValueKind.String);
                        break;
                    case "DependOnService":
                        var existing = (key.GetValue("DependOnService") as string[] ?? []).ToList();
                        if (!existing.Any(d => string.Equals(d, "RPCSS", StringComparison.OrdinalIgnoreCase)))
                        {
                            existing.Insert(0, "RPCSS");
                        }

                        key.SetValue("DependOnService", existing.ToArray(), RegistryValueKind.MultiString);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return new ChildSessionFixResult(false, ex.Message);
        }

        return RestartTermServiceIfSafe(
            en,
            en ? "Restored TermService registry keys (backup saved)." : "已备份并恢复 TermService 服务注册表项。");
    }

    private static ChildSessionFixResult FixCrackToolPersistence(bool en)
    {
        var items = ChildSessionEnvironmentCheck.FindCrackToolPersistence();
        if (items.Count == 0)
        {
            return new ChildSessionFixResult(
                true,
                en ? "No RDP patch startup items found." : "未发现需要清理的自启残留项。");
        }

        var backupDir = CreateBackupDirectory();
        var removedCount = 0;
        var failedCount = 0;

        foreach (var item in items)
        {
            if (string.Equals(item.Kind, "task", StringComparison.OrdinalIgnoreCase))
            {
                var (xml, queryCode) = ChildSessionEnvironmentCheck.RunProcess(
                    "schtasks.exe",
                    $"/query /tn \"{item.Target}\" /xml",
                    TimeSpan.FromSeconds(5));
                if (queryCode != 0 || string.IsNullOrWhiteSpace(xml))
                {
                    failedCount++;
                    continue;
                }

                File.WriteAllText(
                    Path.Combine(backupDir, MakeSafeFileName(item.Target) + ".xml"),
                    xml);

                var (_, delCode) = ChildSessionEnvironmentCheck.RunProcess(
                    "schtasks.exe",
                    $"/delete /tn \"{item.Target}\" /f",
                    TimeSpan.FromSeconds(5));
                if (delCode == 0)
                {
                    removedCount++;
                }
                else
                {
                    failedCount++;
                }
            }
            else if (string.Equals(item.Kind, "run", StringComparison.OrdinalIgnoreCase))
            {
                if (TryRemoveRunEntry(item, backupDir))
                {
                    removedCount++;
                }
                else
                {
                    failedCount++;
                }
            }
        }

        return failedCount == 0
            ? new ChildSessionFixResult(
                true,
                en
                    ? $"Backed up and removed {removedCount} persistence item(s)."
                    : $"已备份并清理 {removedCount} 处持久化残留项。")
            : new ChildSessionFixResult(
                removedCount > 0,
                en
                    ? $"Removed {removedCount} item(s), {failedCount} failed. Backups: {backupDir}"
                    : $"已清理 {removedCount} 项，失败 {failedCount} 项。备份目录：{backupDir}");
    }

    private static bool TryRemoveRunEntry(CrackToolPersistenceItem item, string backupDir)
    {
        var parts = item.Target.Split(" -> ", 2, StringSplitOptions.None);
        if (parts.Length != 2)
        {
            return false;
        }

        var fullKeyPath = parts[0];
        var valueName = parts[1];
        RegistryKey? root;
        string subPath;
        if (fullKeyPath.StartsWith(@"HKLM\", StringComparison.OrdinalIgnoreCase))
        {
            root = Registry.LocalMachine;
            subPath = fullKeyPath[5..];
        }
        else if (fullKeyPath.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase))
        {
            root = Registry.CurrentUser;
            subPath = fullKeyPath[5..];
        }
        else
        {
            return false;
        }

        try
        {
            File.WriteAllText(
                Path.Combine(backupDir, MakeSafeFileName(item.Target) + ".txt"),
                $"{item.Target}\n{item.Detail}\n");

            using var key = root.OpenSubKey(subPath, writable: true);
            if (key is null)
            {
                return false;
            }

            key.DeleteValue(valueName, throwOnMissingValue: false);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static ChildSessionFixResult RestartTermServiceIfSafe(bool en, string prefixMessage)
    {
        if (ChildSessionNativeMethods.TryGetChildSessionId() is not null)
        {
            return new ChildSessionFixResult(
                true,
                en
                    ? $"{prefixMessage} Active Child Session detected; please log off the clone and restart TermService (or reboot) to take effect."
                    : $"{prefixMessage} 检测到活动分身会话，已跳过重启远程桌面服务；请注销分身或重启电脑后生效。");
        }

        _ = ChildSessionEnvironmentCheck.RunProcess("net.exe", "stop TermService /y", TimeSpan.FromSeconds(15));
        var (startOut, startCode) = ChildSessionEnvironmentCheck.RunProcess(
            "net.exe",
            "start TermService",
            TimeSpan.FromSeconds(15));

        if (startCode == 0)
        {
            return new ChildSessionFixResult(
                true,
                en
                    ? $"{prefixMessage} Remote Desktop Service restarted."
                    : $"{prefixMessage} 远程桌面服务已重启。");
        }

        return new ChildSessionFixResult(
            true,
            en
                ? $"{prefixMessage} TermService restart returned: {startOut}"
                : $"{prefixMessage} 但重启远程桌面服务未成功，建议重启电脑生效：{startOut}");
    }

    private static void WriteBackupText(string fileName, string content)
    {
        try
        {
            var dir = CreateBackupDirectory();
            File.WriteAllText(Path.Combine(dir, fileName), content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string CreateBackupDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BetterBTD",
            "Diagnostics",
            "ChildSessionBackups",
            DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    internal static string MakeSafeFileName(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var chars = text.Select(c => invalid.Contains(c) ? '_' : c).ToArray();
        var safe = new string(chars);
        var hash = ComputeFnv1a(text).ToString("X8");
        var maxPrefix = Math.Min(safe.Length, 48);
        return $"{safe[..maxPrefix]}_{hash}";
    }

    private static uint ComputeFnv1a(string text)
    {
        const uint offsetBasis = 2166136261;
        const uint prime = 16777619;
        var hash = offsetBasis;
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= prime;
        }

        return hash;
    }

    private static bool IsEnglish()
    {
        return string.Equals(
            LocalizationService.Instance.LanguageCode,
            "en-US",
            StringComparison.OrdinalIgnoreCase);
    }
}
