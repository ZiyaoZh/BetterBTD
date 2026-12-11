using System.Collections.Generic;

namespace BetterBTD.Services.Shell.Localization;

public sealed partial class LocalizationService
{
    private static void AddChildSessionResources(
        Dictionary<string, Dictionary<string, string>> resources)
    {
        var zh = resources["zh-CN"];
        zh["ChildSession.Title"] = "BetterBTD 桌面分身";
        zh["ChildSession.Status.NotConnected"] = "桌面分身未连接。";
        zh["ChildSession.Status.Connected"] = "桌面分身已连接。";
        zh["ChildSession.Status.Starting"] = "正在启动桌面分身...";
        zh["ChildSession.Status.Reconnecting"] = "正在重新连接现有桌面分身...";
        zh["ChildSession.Status.ReconnectingSettings"] = "正在重新连接以应用桌面分身设置...";
        zh["ChildSession.Status.ConnectionTimeout"] = "桌面分身未能在 60 秒内完成 RDP 登录。";
        zh["ChildSession.Status.PrimaryUnavailable"] = "无法通过 Child Session 管道连接主 BetterBTD。";
        zh["ChildSession.Status.Hidden"] = "桌面分身已隐藏；RDP 连接仍保持。";
        zh["ChildSession.Status.AudioMuted"] = "桌面分身音频已静音。";
        zh["ChildSession.Status.AudioEnabled"] = "桌面分身音频已启用。";
        zh["ChildSession.Status.WatchModeOn"] = "观看模式已开启；已屏蔽本机键鼠输入。";
        zh["ChildSession.Status.WatchModeOff"] = "观看模式已关闭；已恢复键鼠输入。";
        zh["ChildSession.Status.ShortcutsRemote"] = "系统组合键将发送到桌面分身。";
        zh["ChildSession.Status.ShortcutsLocal"] = "系统组合键将保留在主桌面。";
        zh["ChildSession.Status.CredentialSaved"] = "已保存桌面分身自动登录凭据。";
        zh["ChildSession.Status.CredentialCleared"] = "已清除已保存的桌面分身登录凭据。";
        zh["ChildSession.Status.CredentialRejected"] = "已保存的桌面分身登录凭据被拒绝，已自动清除，请重新登录或重新保存。";
        zh["ChildSession.Status.NoActiveSession"] = "没有活动的桌面分身会话。";
        zh["ChildSession.Status.LoggedOff"] = "桌面分身会话 {0} 已注销。";
        zh["ChildSession.Status.Summary"] = "{0} | RDP：{1} | 会话：{2} | 已启用：{3}";
        zh["ChildSession.Status.None"] = "无";
        zh["ChildSession.Status.Yes"] = "是";
        zh["ChildSession.Status.No"] = "否";
        zh["ChildSession.Status.LoginCompleted"] = "桌面分身登录完成。";
        zh["ChildSession.Status.ChildLaunched"] = "已在会话 {0} 启动 BetterBTD 分身。";
        zh["ChildSession.Status.ChildLaunchFailed"] = "启动 BetterBTD 分身失败：{0}";
        zh["ChildSession.Status.PrimaryBlocked"] = "BetterBTD 分身已就绪；主实例控制已禁用。";
        zh["ChildSession.Status.ChildExited"] = "BetterBTD 分身已退出。";
        zh["ChildSession.Status.ChildDisconnected"] = "BetterBTD 分身已断开；桌面分身仍可用。";
        zh["ChildSession.Status.Btd6LaunchFailed"] = "BTD6 启动失败：{0}";
        zh["ChildSession.Status.CaptureUnavailable"] = "BTD6 正在运行，但找不到可捕获的游戏窗口。";
        zh["ChildSession.Status.ChildReady"] = "BetterBTD 分身已就绪；BTD6 正在运行。";
        zh["ChildSession.Status.StartupFailed"] = "分身实例启动失败：{0}";

        zh["ChildSession.Action.WatchMode"] = "观看模式";
        zh["ChildSession.Action.WatchModeOn"] = "观看中";
        zh["ChildSession.Action.SmallWindow"] = "小窗";
        zh["ChildSession.Action.NormalWindow"] = "大窗";
        zh["ChildSession.Action.Topmost"] = "置顶";
        zh["ChildSession.Action.SmartSizing"] = "自适应";
        zh["ChildSession.Action.OneToOne"] = "1:1";
        zh["ChildSession.Action.KeepAspectRatio"] = "16:9";
        zh["ChildSession.Action.ShortcutsRemote"] = "组合键:分身";
        zh["ChildSession.Action.ShortcutsLocal"] = "组合键:本机";
        zh["ChildSession.Action.SaveCredential"] = "自动登录";
        zh["ChildSession.Action.ClearCredential"] = "清除密码";
        zh["ChildSession.Action.Diagnostics"] = "环境诊断";
        zh["ChildSession.Action.More"] = "更多";
        zh["ChildSession.Action.ShowDesktop"] = "显示桌面 (Win+D)";
        zh["ChildSession.Action.TaskView"] = "任务视图 (Win+Tab)";

        zh["ChildSession.Credential.PromptCaption"] = "BetterBTD 桌面分身";
        zh["ChildSession.Credential.PromptMessage"] =
            "请输入当前 Windows 账户的用户名和密码（不是 PIN）。\n微软账户的用户名可填写 MicrosoftAccount\\你的邮箱。\n密码仅保存在本机 Windows 凭据管理器中，用于连接桌面分身时自动登录。";
        zh["ChildSession.Credential.SaveFailed"] = "保存桌面分身登录凭据失败：{0}";
        zh["ChildSession.Credential.ClearFailed"] = "清除桌面分身登录凭据失败：{0}";

        zh["ChildSession.Diagnostics.Title"] = "桌面分身环境诊断与修复";
        zh["ChildSession.Diagnostics.Header"] = "桌面分身环境检查（10 项）";
        zh["ChildSession.Diagnostics.Subtitle"] = "桌面分身依赖 Windows 原生远程桌面与 Child Session 能力。下方展示各项系统环境检查结果，部分项支持备份后一键修复。";
        zh["ChildSession.Diagnostics.Recheck"] = "重新检查";
        zh["ChildSession.Diagnostics.ShowAll"] = "显示全部 10 项";
        zh["ChildSession.Diagnostics.CopySummary"] = "复制诊断摘要";
        zh["ChildSession.Diagnostics.Copied"] = "诊断摘要已复制到剪贴板。";
        zh["ChildSession.Diagnostics.Fix"] = "尝试修复";
        zh["ChildSession.Diagnostics.Close"] = "关闭";
        zh["ChildSession.Diagnostics.Checking"] = "正在检查系统环境，请稍候...";
        zh["ChildSession.Diagnostics.NoIssues"] = "未发现阻塞桌面分身的环境问题。";
        zh["ChildSession.Diagnostics.IssuesFound"] = "发现 {0} 项阻塞问题、{1} 项警告。";
        zh["ChildSession.Diagnostics.Severity.Error"] = "阻塞";
        zh["ChildSession.Diagnostics.Severity.Warning"] = "警告";
        zh["ChildSession.Diagnostics.Severity.Pass"] = "正常";
        zh["ChildSession.Diagnostics.FailureBanner"] = "桌面分身连接失败：{0}";
        zh["ChildSession.Diagnostics.OpenPrompt"] = "连接失败，是否打开环境诊断与修复面板排查原因？";

        var en = resources["en-US"];
        en["ChildSession.Title"] = "BetterBTD Desktop Clone";
        en["ChildSession.Status.NotConnected"] = "Desktop clone is not connected.";
        en["ChildSession.Status.Connected"] = "Desktop clone is connected.";
        en["ChildSession.Status.Starting"] = "Starting desktop clone...";
        en["ChildSession.Status.Reconnecting"] = "Reconnecting to the existing desktop clone...";
        en["ChildSession.Status.ReconnectingSettings"] = "Reconnecting to apply desktop clone settings...";
        en["ChildSession.Status.ConnectionTimeout"] = "The desktop clone did not complete RDP login within 60 seconds.";
        en["ChildSession.Status.PrimaryUnavailable"] = "Primary BetterBTD was not reachable through the Child Session pipe.";
        en["ChildSession.Status.Hidden"] = "Desktop clone hidden; RDP connection remains active.";
        en["ChildSession.Status.AudioMuted"] = "Desktop clone audio muted.";
        en["ChildSession.Status.AudioEnabled"] = "Desktop clone audio enabled.";
        en["ChildSession.Status.WatchModeOn"] = "Watch mode enabled; local mouse and keyboard input is blocked.";
        en["ChildSession.Status.WatchModeOff"] = "Watch mode disabled; input restored.";
        en["ChildSession.Status.ShortcutsRemote"] = "System shortcuts will be sent to the desktop clone.";
        en["ChildSession.Status.ShortcutsLocal"] = "System shortcuts will stay on the primary desktop.";
        en["ChildSession.Status.CredentialSaved"] = "Saved desktop clone auto-login credential.";
        en["ChildSession.Status.CredentialCleared"] = "Cleared saved desktop clone credential.";
        en["ChildSession.Status.CredentialRejected"] = "Saved desktop clone credential was rejected and cleared. Please sign in or save again.";
        en["ChildSession.Status.NoActiveSession"] = "No active desktop clone session.";
        en["ChildSession.Status.LoggedOff"] = "Desktop clone session {0} logged off.";
        en["ChildSession.Status.Summary"] = "{0} | RDP: {1} | Session: {2} | Enabled: {3}";
        en["ChildSession.Status.None"] = "none";
        en["ChildSession.Status.Yes"] = "yes";
        en["ChildSession.Status.No"] = "no";
        en["ChildSession.Status.LoginCompleted"] = "Desktop clone login completed.";
        en["ChildSession.Status.ChildLaunched"] = "BetterBTD child instance launched in session {0}.";
        en["ChildSession.Status.ChildLaunchFailed"] = "Child BetterBTD launch failed: {0}";
        en["ChildSession.Status.PrimaryBlocked"] = "Child BetterBTD is ready; primary controls are disabled.";
        en["ChildSession.Status.ChildExited"] = "Child BetterBTD exited.";
        en["ChildSession.Status.ChildDisconnected"] = "Child BetterBTD disconnected; the desktop clone remains available.";
        en["ChildSession.Status.Btd6LaunchFailed"] = "BTD6 launch failed: {0}";
        en["ChildSession.Status.CaptureUnavailable"] = "BTD6 is running, but its window was not available for capture.";
        en["ChildSession.Status.ChildReady"] = "Child instance is ready; BTD6 is running.";
        en["ChildSession.Status.StartupFailed"] = "Child instance startup failed: {0}";

        en["ChildSession.Action.WatchMode"] = "Watch";
        en["ChildSession.Action.WatchModeOn"] = "Watching";
        en["ChildSession.Action.SmallWindow"] = "Small";
        en["ChildSession.Action.NormalWindow"] = "Normal";
        en["ChildSession.Action.Topmost"] = "Pin";
        en["ChildSession.Action.SmartSizing"] = "Fit";
        en["ChildSession.Action.OneToOne"] = "1:1";
        en["ChildSession.Action.KeepAspectRatio"] = "16:9";
        en["ChildSession.Action.ShortcutsRemote"] = "Keys:Clone";
        en["ChildSession.Action.ShortcutsLocal"] = "Keys:Local";
        en["ChildSession.Action.SaveCredential"] = "Auto-Login";
        en["ChildSession.Action.ClearCredential"] = "Clear Cred";
        en["ChildSession.Action.Diagnostics"] = "Diagnostics";
        en["ChildSession.Action.More"] = "More";
        en["ChildSession.Action.ShowDesktop"] = "Show Desktop (Win+D)";
        en["ChildSession.Action.TaskView"] = "Task View (Win+Tab)";

        en["ChildSession.Credential.PromptCaption"] = "BetterBTD Desktop Clone";
        en["ChildSession.Credential.PromptMessage"] =
            "Enter the username and password (not PIN) for your current Windows account.\nFor a Microsoft account, you can use MicrosoftAccount\\your-email.\nThe password is stored only in Windows Credential Manager for automatic desktop clone sign-in.";
        en["ChildSession.Credential.SaveFailed"] = "Failed to save desktop clone credential: {0}";
        en["ChildSession.Credential.ClearFailed"] = "Failed to clear desktop clone credential: {0}";

        en["ChildSession.Diagnostics.Title"] = "Desktop Clone Diagnostics & Repair";
        en["ChildSession.Diagnostics.Header"] = "Desktop Clone Environment Check (10 items)";
        en["ChildSession.Diagnostics.Subtitle"] = "Desktop Clone relies on Windows Remote Desktop and Child Sessions. Review the check results below; supported issues can be repaired with automatic backup.";
        en["ChildSession.Diagnostics.Recheck"] = "Recheck";
        en["ChildSession.Diagnostics.ShowAll"] = "Show all 10 checks";
        en["ChildSession.Diagnostics.CopySummary"] = "Copy Summary";
        en["ChildSession.Diagnostics.Copied"] = "Diagnostics summary copied to clipboard.";
        en["ChildSession.Diagnostics.Fix"] = "Repair";
        en["ChildSession.Diagnostics.Close"] = "Close";
        en["ChildSession.Diagnostics.Checking"] = "Checking Windows environment...";
        en["ChildSession.Diagnostics.NoIssues"] = "No blocking environment issues were found.";
        en["ChildSession.Diagnostics.IssuesFound"] = "Found {0} blocking issue(s) and {1} warning(s).";
        en["ChildSession.Diagnostics.Severity.Error"] = "Error";
        en["ChildSession.Diagnostics.Severity.Warning"] = "Warning";
        en["ChildSession.Diagnostics.Severity.Pass"] = "OK";
        en["ChildSession.Diagnostics.FailureBanner"] = "Desktop clone connection failed: {0}";
        en["ChildSession.Diagnostics.OpenPrompt"] = "Connection failed. Open the Environment Diagnostics & Repair panel to investigate?";
    }
}
