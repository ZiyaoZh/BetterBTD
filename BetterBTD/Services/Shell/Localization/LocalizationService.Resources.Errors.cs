using System;
using System.Collections.Generic;

namespace BetterBTD.Services.Shell.Localization;

public sealed partial class LocalizationService
{
    private static Dictionary<string, string> BuildZhCnErrorResources() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dialog.Ok"] = "确定",
        ["Dialog.Cancel"] = "取消",
        ["Dialog.Close"] = "关闭",
        ["Dialog.Yes"] = "是",
        ["Dialog.No"] = "否",
        ["Dialog.Guidance.Title"] = "建议操作",
        ["Dialog.TechnicalDetails.Title"] = "技术详情",
        ["Dialog.TechnicalDetails.Copy"] = "复制详情",
        ["Dialog.TechnicalDetails.Copied"] = "已复制",

        ["Dialog.Action.OpenSettings"] = "打开设置",
        ["Dialog.Action.OpenStartPage"] = "前往开始页",
        ["Dialog.Action.PickWindow"] = "手动选择窗口",
        ["Dialog.Action.OpenScriptConfig"] = "打开脚本配置",
        ["Dialog.Action.OpenDiagnostics"] = "查看诊断信息",

        // Start & Capture
        ["Start.Dialog.LaunchGameFailed.Title"] = "启动游戏失败",
        ["Start.Dialog.StartCaptureFailed.Title"] = "启动截图器失败",
        ["Start.Dialog.RestartCaptureFailed.Title"] = "重启截图器失败",
        ["Start.Dialog.CaptureTestFailed.Title"] = "测试图像捕获失败",
        ["Start.Dialog.TargetWindowNotFound.Title"] = "未找到目标窗口",
        ["Start.Dialog.TargetWindowNotFound.Message"] = "未找到目标游戏窗口，无法启动截图器。",
        ["Start.Dialog.TargetWindowNotFoundNamed.Message"] = "未找到目标窗口“{0}”，无法启动截图器。",
        ["Start.Dialog.TargetWindowNotFound.Guidance"] = "1. 请确认《气球塔防 6》已启动且未最小化。\n2. 如果窗口标题不同，请点击下方“手动选择窗口”直接指定游戏窗口。",
        ["Start.Dialog.LaunchGameFailed.Guidance"] = "1. 请在“开始”页检查游戏安装目录是否正确（应包含 BloonsTD6.exe 或 BloonsTD6-Epic.exe）。\n2. 也可以先手动启动游戏，再启动截图器。",

        // Hotkey
        ["Runtime.Dialog.HotkeyFailed.Title"] = "全局停止热键注册失败",
        ["Runtime.Dialog.HotkeyFailed.Message"] = "未能注册 F10 全局停止热键，运行期间可能无法通过按 F10 紧急停止。",
        ["Runtime.Dialog.HotkeyFailed.Guidance"] = "1. F10 可能已被录屏软件、显卡浮层或其他全局热键工具占用。\n2. 你可以关闭冲突软件后重新打开运行窗口，或在运行期间直接点击窗口上的“停止”按钮。",

        // Failure artifact folder
        ["Runtime.Dialog.OpenFailureDirFailed.Title"] = "打开失败现场目录失败",
        ["Runtime.Dialog.OpenFailureDirFailed.Message"] = "无法打开失败现场目录，文件夹可能已被移动或删除。",
        ["Runtime.Dialog.OpenFailureDirFailed.Guidance"] = "请检查目标目录是否仍存在，或在设置页的运行日志管理中查看日志目录。",

        // Editor run preflight
        ["Editor.Dialog.AlreadyRunning.Message"] = "已有脚本或自动任务正在运行，当前不能启动新的执行。",
        ["Editor.Dialog.AlreadyRunning.Guidance"] = "请先停止正在运行的任务，等待其完全结束后再试。",
        ["Editor.Dialog.EmptyScript.Message"] = "当前脚本还没有任何指令，无法开始执行。",
        ["Editor.Dialog.EmptyScript.Guidance"] = "请先在编辑器中添加至少一条指令，或打开一个已有脚本后再运行。",

        // Common system exception fallbacks
        ["Error.Unexpected.Message"] = "操作未能完成，发生了未预期的错误。",
        ["Error.Unexpected.Guidance"] = "请稍后重试；如果问题反复出现，可展开下方“技术详情”复制信息并反馈。",
        ["Error.FileNotFound.Message"] = "找不到所需的文件或目录。",
        ["Error.FileNotFound.Guidance"] = "1. 请确认文件或目录未被移动、重命名或删除。\n2. 如果是脚本库中的条目，请尝试先刷新列表后重试。",
        ["Error.AccessDenied.Message"] = "没有足够的权限访问目标文件或系统资源。",
        ["Error.AccessDenied.Guidance"] = "1. 请确认目标文件未被设为只读或被安全软件拦截。\n2. 如有需要，请尝试以管理员身份重新启动 BetterBTD。",
        ["Error.IoFailure.Message"] = "读写文件失败，目标文件可能正被其他程序占用。",
        ["Error.IoFailure.Guidance"] = "1. 请关闭可能正在打开该文件的其他程序（如文本编辑器或压缩工具）。\n2. 确认磁盘空间充足后重试。",
        ["Error.InvalidFormat.Message"] = "文件格式无效或内容已损坏，无法正确解析。",
        ["Error.InvalidFormat.Guidance"] = "1. 请确认选择了正确的文件类型（脚本 JSON、订阅包或压缩包）。\n2. 如果文件经过手动修改，请检查语法或重新导出。",
        ["Error.NetworkFailure.Message"] = "网络请求失败或连接超时。",
        ["Error.NetworkFailure.Guidance"] = "1. 请检查网络连接以及代理/VPN 设置。\n2. 稍后重试，或直接前往发布页面手动下载。",
        ["Error.Win32Failure.Message"] = "调用 Windows 系统功能失败。",
        ["Error.Win32Failure.Guidance"] = "请确认目标程序与系统组件正常，必要时尝试以管理员权限重试。",

        // Domain errors: Capture & Input
        ["Error.Capture.NotRunning.Message"] = "截图器未运行或当前没有可用画面。",
        ["Error.Capture.NotRunning.Guidance"] = "1. 请先在“开始”页启动截图器，并确保游戏窗口未被最小化。\n2. 若仍黑屏或无画面，请尝试在“开始”页切换捕获模式（如 WindowsGraphicsCapture / BitBlt）。",
        ["Error.Capture.TargetHandleInvalid.Message"] = "目标游戏窗口已关闭或句柄已失效。",
        ["Error.Capture.TargetHandleInvalid.Guidance"] = "请确认游戏仍在运行，然后重新启动截图器或手动重新选择游戏窗口。",
        ["Error.Capture.StartFailed.Message"] = "截图器未能成功初始化并开始捕获画面。",
        ["Error.Capture.StartFailed.Guidance"] = "1. 请确认目标窗口未最小化且未以独占全屏运行。\n2. 尝试在“开始”页切换其他捕获模式，或开启 Win11 BitBlt 自动修复后重试。",
        ["Error.Input.InterceptionUnavailable.Message"] = "Interception 硬件输入驱动当前不可用。",
        ["Error.Input.InterceptionUnavailable.Guidance"] = "1. 如果你希望使用硬件输入，请前往“选项设置”安装 Interception 驱动并重启电脑。\n2. 或者在“选项设置”中将输入模式切换为软件模拟输入。",

        // Domain errors: AutoTask coordination & strategies
        ["Error.AutoTask.Generic.Message"] = "自动任务执行失败。",
        ["Error.AutoTask.Generic.Guidance"] = "请确认游戏处于支持的界面、窗口分辨率比例正常，并可打开失败现场目录或展开技术详情排查原因。",
        ["Error.AutoTask.StartFailed.Message"] = "自动任务未能启动。",
        ["Error.AutoTask.StartFailed.Guidance"] = "请检查截图器状态、输入模式以及任务脚本配置后重试。",
        ["Error.AutoTask.AlreadyRunning.Message"] = "已有另一个自动任务或脚本正在运行，无法同时控制游戏。",
        ["Error.AutoTask.AlreadyRunning.Guidance"] = "请先停止当前正在运行的任务，等待其释放游戏控制权后再启动新任务。",
        ["Error.AutoTask.ObservationEnded.Message"] = "游戏画面监测意外中断，任务已停止。",
        ["Error.AutoTask.ObservationEnded.Guidance"] = "请检查游戏窗口是否被关闭或最小化，并在“开始”页确认截图器仍在正常运行。",
        ["Error.AutoTask.StrategyNotRegistered.Message"] = "当前选择的自动任务类型尚未注册可执行策略。",
        ["Error.AutoTask.StrategyNotRegistered.Guidance"] = "请尝试重启软件；如果问题持续，请反馈此错误详情。",
        ["Error.AutoTask.UnsupportedObjective.Message"] = "该自动任务的目标推进逻辑尚未实现。",
        ["Error.AutoTask.UnsupportedObjective.Guidance"] = "当前版本暂不支持此自动任务流程，请选择其他已支持的任务模式。",
        ["Error.AutoTask.LoopStage.ScriptNotConfigured.Message"] = "尚未为“循环关卡”任务选择要执行的脚本。",
        ["Error.AutoTask.LoopStage.ScriptNotConfigured.Guidance"] = "请先在自动任务页面或下方“打开脚本配置”中指定目标脚本后再启动。",
        ["Error.AutoTask.LoopStage.InvalidTargetRound.Message"] = "自由游戏循环模式需要设置大于 0 的目标回合数。",
        ["Error.AutoTask.LoopStage.InvalidTargetRound.Guidance"] = "请在任务配置中填写有效的正整数目标回合后再重新启动。",
        ["Error.AutoTask.LoopStage.MissingFreeplayBoundary.Message"] = "自由游戏循环模式要求脚本中包含一条“自由游戏分界”指令。",
        ["Error.AutoTask.LoopStage.MissingFreeplayBoundary.Guidance"] = "请在脚本编辑器中打开该脚本，在普通关卡结束与自由游戏开始之间添加一条“自由游戏分界”指令并保存。",
        ["Error.AutoTask.LoopStage.DuplicateFreeplayBoundary.Message"] = "脚本中包含多条“自由游戏分界”指令，自由游戏循环模式只支持一条。",
        ["Error.AutoTask.LoopStage.DuplicateFreeplayBoundary.Guidance"] = "请在脚本编辑器中删除多余的“自由游戏分界”指令，仅保留一条后重试。",
        ["Error.AutoTask.LoopStage.FreeplayExitedEarly.Message"] = "在确认到达目标回合前，自由游戏已提前退出。",
        ["Error.AutoTask.LoopStage.FreeplayExitedEarly.Guidance"] = "请检查脚本是否出现漏球失败、是否意外点击了退出按钮，或确认目标回合设置是否正确。",
        ["Error.AutoTask.LoopStage.MetadataMissing.Message"] = "进入关卡前未能加载循环关卡脚本信息。",
        ["Error.AutoTask.LoopStage.MetadataMissing.Guidance"] = "请确认绑定的脚本文件仍然存在且格式有效，然后重新启动任务。",
        ["Error.AutoTask.GoldBalloon.ScriptNotBound.Message"] = "当前地图（{0}）尚未绑定金气球脚本。",
        ["Error.AutoTask.GoldBalloon.ScriptNotBound.Guidance"] = "请点击下方“打开脚本配置”，为该地图绑定对应脚本后再重新启动任务。",
        ["Error.AutoTask.GoldBalloon.MetadataMissing.Message"] = "进入关卡前未能加载金气球脚本信息。",
        ["Error.AutoTask.GoldBalloon.MetadataMissing.Guidance"] = "请检查金气球脚本绑定是否完整，确认对应脚本文件存在后重试。",
        ["Error.AutoTask.Odyssey.MustStartInsideOdyssey.Message"] = "奥德赛自动任务需要从奥德赛界面内启动，暂不支持从主菜单自动进入。",
        ["Error.AutoTask.Odyssey.MustStartInsideOdyssey.Guidance"] = "请先手动在游戏内进入奥德赛页面（或已进入奥德赛关卡），再启动该自动任务。",
        ["Error.AutoTask.Odyssey.InsufficientScripts.Message"] = "当前已进入奥德赛第 {0} 关，但仅配置了 {1} 个脚本。",
        ["Error.AutoTask.Odyssey.InsufficientScripts.Guidance"] = "请补充配置对应数量的奥德赛关卡脚本后重新启动任务。",
        ["Error.AutoTask.Race.ScriptNotConfigured.Message"] = "尚未为“刷竞速”任务配置脚本。",
        ["Error.AutoTask.Race.ScriptNotConfigured.Guidance"] = "请在刷竞速任务卡片中填写托管脚本库中的竞速脚本 ID。",
        ["Error.AutoTask.Race.UnrecognizedUi.Message"] = "刷竞速任务无法识别当前游戏界面。",
        ["Error.AutoTask.Race.UnrecognizedUi.Guidance"] = "请确认截图正常且游戏画面无遮挡，再从主菜单或竞速活动页启动。",
        ["Error.AutoTask.Race.UnsupportedUi.Message"] = "刷竞速任务无法从当前界面（{0}）继续运行。",
        ["Error.AutoTask.Race.UnsupportedUi.Guidance"] = "请返回主菜单或竞速活动页，再重新启动任务。",
        ["Error.AutoTask.Race.InsufficientFunds.Message"] = "猴币不足，刷竞速任务已停止。",
        ["Error.AutoTask.Race.InsufficientFunds.Guidance"] = "请检查猴币余额或等到可以免费入场后再启动。",
        ["Error.AutoTask.Race.EventUnavailable.Message"] = "主菜单中未找到可用的竞速活动入口。",
        ["Error.AutoTask.Race.EventUnavailable.Guidance"] = "请确认竞速活动正在开放，游戏已联网且活动入口可见。",
        ["Error.AutoTask.Race.ScriptFailures.Message"] = "竞速脚本连续三次执行出错，任务已停止。",
        ["Error.AutoTask.Race.ScriptFailures.Guidance"] = "请检查脚本是否适用于本期竞速，并查看运行日志中的失败步骤。",
        ["Error.AutoTask.Race.UnknownDialog.Message"] = "竞速过程中出现无法处理的弹窗。",
        ["Error.AutoTask.Race.UnknownDialog.Guidance"] = "请手动处理弹窗，再从主菜单或竞速活动页启动。",
        ["Error.AutoTask.BlackBorder.Incomplete.Message"] = "黑框扫描未能找到可继续推进的地图或所有已配置脚本均已完成。",
        ["Error.AutoTask.BlackBorder.Incomplete.Guidance"] = "请检查黑框脚本绑定是否覆盖当前难度分类下的未黑框地图，以及游戏是否处于地图选择界面。",

        // Domain errors: Library, Subscriptions & Bindings
        ["Error.Library.ScriptNotFound.Message"] = "找不到对应的脚本文件或托管脚本条目。",
        ["Error.Library.ScriptNotFound.Guidance"] = "该脚本可能已被删除或移动，请刷新脚本库列表后重试。",
        ["Error.Library.SlotNotFound.Message"] = "找不到对应的任务绑定槽位。",
        ["Error.Library.SlotNotFound.Guidance"] = "请关闭并重新打开脚本绑定配置窗口后重试。",
        ["Error.Library.NoBindingsToExport.Message"] = "当前没有可导出的脚本绑定。",
        ["Error.Library.NoBindingsToExport.Guidance"] = "请先在脚本绑定配置中为至少一个槽位指定脚本，然后再执行导出。",
        ["Error.Library.BlackBorderMapRequired.Message"] = "导出单图黑框订阅前，必须先选择目标地图。",
        ["Error.Library.BlackBorderMapRequired.Guidance"] = "请先选择要导出的地图，再点击导出。",
        ["Error.Library.ImportFailed.Message"] = "导入脚本或订阅包失败。",
        ["Error.Library.ImportFailed.Guidance"] = "请确认文件未损坏且为支持的 BetterBTD 脚本或订阅包格式后重试。",
        ["Error.Library.ExportFailed.Message"] = "导出脚本或订阅包失败。",
        ["Error.Library.ExportFailed.Guidance"] = "请确认导出目录可写、磁盘空间充足，且目标文件未被其他程序占用。",

        // Domain errors: Desktop Clone
        ["Error.ChildSession.OperationFailed.Message"] = "桌面分身操作未能完成。",
        ["Error.ChildSession.OperationFailed.Guidance"] = "请查看桌面分身诊断信息，确认当前 Windows 账户密码、远程桌面策略及子会话状态正常。",

        // Domain errors: Robot Control
        ["Error.RobotControl.ListenAccessDenied.Message"] = "局域网 HTTP 监听权限不足，Windows 拒绝绑定该监听地址。",
        ["Error.RobotControl.ListenAccessDenied.Guidance"] = "1. 最简单的方式：关闭 BetterBTD 后，右键以“管理员身份运行”再启动机器人控制。\n2. 如果仅在本机调用，可点击“本机监听”切换回 http://127.0.0.1:18766/（无需管理员权限）。\n3. 如不想每次以管理员身份运行，可展开下方“技术详情”查看并执行 netsh URL 保留命令。"
    };

    private static Dictionary<string, string> BuildEnUsErrorResources() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Dialog.Ok"] = "OK",
        ["Dialog.Cancel"] = "Cancel",
        ["Dialog.Close"] = "Close",
        ["Dialog.Yes"] = "Yes",
        ["Dialog.No"] = "No",
        ["Dialog.Guidance.Title"] = "Suggested actions",
        ["Dialog.TechnicalDetails.Title"] = "Technical details",
        ["Dialog.TechnicalDetails.Copy"] = "Copy details",
        ["Dialog.TechnicalDetails.Copied"] = "Copied",

        ["Dialog.Action.OpenSettings"] = "Open Settings",
        ["Dialog.Action.OpenStartPage"] = "Go to Start",
        ["Dialog.Action.PickWindow"] = "Pick Window",
        ["Dialog.Action.OpenScriptConfig"] = "Configure Scripts",
        ["Dialog.Action.OpenDiagnostics"] = "View Diagnostics",

        // Start & Capture
        ["Start.Dialog.LaunchGameFailed.Title"] = "Failed to Launch Game",
        ["Start.Dialog.StartCaptureFailed.Title"] = "Failed to Start Capturer",
        ["Start.Dialog.RestartCaptureFailed.Title"] = "Failed to Restart Capturer",
        ["Start.Dialog.CaptureTestFailed.Title"] = "Capture Test Failed",
        ["Start.Dialog.TargetWindowNotFound.Title"] = "Target Window Not Found",
        ["Start.Dialog.TargetWindowNotFound.Message"] = "The target game window could not be found, so the capturer cannot start.",
        ["Start.Dialog.TargetWindowNotFoundNamed.Message"] = "Target window \"{0}\" could not be found, so the capturer cannot start.",
        ["Start.Dialog.TargetWindowNotFound.Guidance"] = "1. Make sure Bloons TD 6 is running and not minimized.\n2. If the window title differs, click \"Pick Window\" below to select the game window manually.",
        ["Start.Dialog.LaunchGameFailed.Guidance"] = "1. Verify the game install folder on the Start page (it should contain BloonsTD6.exe or BloonsTD6-Epic.exe).\n2. You can also launch the game manually first, then start the capturer.",

        // Hotkey
        ["Runtime.Dialog.HotkeyFailed.Title"] = "Global Stop Hotkey Registration Failed",
        ["Runtime.Dialog.HotkeyFailed.Message"] = "Failed to register the F10 global stop hotkey. Pressing F10 may not stop execution while running.",
        ["Runtime.Dialog.HotkeyFailed.Guidance"] = "1. F10 may already be used by a screen recorder, GPU overlay, or another hotkey utility.\n2. Close the conflicting app and reopen the runtime window, or use the on-screen Stop button directly.",

        // Failure artifact folder
        ["Runtime.Dialog.OpenFailureDirFailed.Title"] = "Failed to Open Failure Folder",
        ["Runtime.Dialog.OpenFailureDirFailed.Message"] = "Could not open the failure artifact folder. It may have been moved or deleted.",
        ["Runtime.Dialog.OpenFailureDirFailed.Guidance"] = "Verify that the folder still exists, or open the runtime log directory from Settings.",

        // Editor run preflight
        ["Editor.Dialog.AlreadyRunning.Message"] = "Another script or auto task is already running, so a new run cannot start right now.",
        ["Editor.Dialog.AlreadyRunning.Guidance"] = "Stop the currently running task and wait until it finishes before trying again.",
        ["Editor.Dialog.EmptyScript.Message"] = "The current script has no instructions to run.",
        ["Editor.Dialog.EmptyScript.Guidance"] = "Add at least one instruction in the editor or open an existing script before running.",

        // Common system exception fallbacks
        ["Error.Unexpected.Message"] = "The operation could not be completed due to an unexpected error.",
        ["Error.Unexpected.Guidance"] = "Please try again. If the issue persists, expand \"Technical details\" below to copy the diagnostic information.",
        ["Error.FileNotFound.Message"] = "The required file or folder could not be found.",
        ["Error.FileNotFound.Guidance"] = "1. Verify that the file or folder has not been moved, renamed, or deleted.\n2. If this came from the script library, refresh the list and try again.",
        ["Error.AccessDenied.Message"] = "Access was denied to the target file or system resource.",
        ["Error.AccessDenied.Guidance"] = "1. Check whether the file is read-only or blocked by security software.\n2. If needed, restart BetterBTD as administrator and try again.",
        ["Error.IoFailure.Message"] = "Failed to read or write the file. It may be in use by another program.",
        ["Error.IoFailure.Guidance"] = "1. Close other programs that may have this file open (such as text editors or archive tools).\n2. Verify available disk space and try again.",
        ["Error.InvalidFormat.Message"] = "The file format is invalid or the file is corrupted.",
        ["Error.InvalidFormat.Guidance"] = "1. Make sure you selected a valid script JSON, subscription package, or archive.\n2. If the file was edited manually, check its syntax or export it again.",
        ["Error.NetworkFailure.Message"] = "The network request failed or timed out.",
        ["Error.NetworkFailure.Guidance"] = "1. Check your internet connection and proxy/VPN settings.\n2. Try again later, or download the release manually.",
        ["Error.Win32Failure.Message"] = "A Windows system call failed.",
        ["Error.Win32Failure.Guidance"] = "Verify that the target application and system components are available, or retry with administrator privileges.",

        // Domain errors: Capture & Input
        ["Error.Capture.NotRunning.Message"] = "The capturer is not running or no game frame is currently available.",
        ["Error.Capture.NotRunning.Guidance"] = "1. Start the capturer on the Start page and ensure the game window is not minimized.\n2. If capture remains blank, try switching the capture mode (e.g., WindowsGraphicsCapture / BitBlt).",
        ["Error.Capture.TargetHandleInvalid.Message"] = "The target game window was closed or its window handle is no longer valid.",
        ["Error.Capture.TargetHandleInvalid.Guidance"] = "Make sure the game is still running, then restart the capturer or pick the game window again.",
        ["Error.Capture.StartFailed.Message"] = "The capturer failed to initialize and capture frames.",
        ["Error.Capture.StartFailed.Guidance"] = "1. Ensure the game window is not minimized or in exclusive fullscreen.\n2. Try another capture mode on the Start page, or enable the Win11 BitBlt auto-fix option.",
        ["Error.Input.InterceptionUnavailable.Message"] = "The Interception hardware input driver is not available.",
        ["Error.Input.InterceptionUnavailable.Guidance"] = "1. To use hardware input, open Settings to install the Interception driver and restart Windows.\n2. Alternatively, switch the input mode to software simulation in Settings.",

        // Domain errors: AutoTask coordination & strategies
        ["Error.AutoTask.Generic.Message"] = "Auto task execution failed.",
        ["Error.AutoTask.Generic.Guidance"] = "Ensure the game is on a supported screen with a standard aspect ratio, and check the failure artifact folder or technical details below.",
        ["Error.AutoTask.StartFailed.Message"] = "The auto task could not be started.",
        ["Error.AutoTask.StartFailed.Guidance"] = "Check the capturer status, input mode, and task script configuration, then try again.",
        ["Error.AutoTask.AlreadyRunning.Message"] = "Another auto task or script is already running and controls the game.",
        ["Error.AutoTask.AlreadyRunning.Guidance"] = "Stop the currently running task and wait for it to release game control before starting a new one.",
        ["Error.AutoTask.ObservationEnded.Message"] = "Game screen monitoring stopped unexpectedly, so the task was aborted.",
        ["Error.AutoTask.ObservationEnded.Guidance"] = "Check whether the game window was closed or minimized, and verify that the capturer is still running on the Start page.",
        ["Error.AutoTask.StrategyNotRegistered.Message"] = "No executable strategy is registered for the selected auto task.",
        ["Error.AutoTask.StrategyNotRegistered.Guidance"] = "Restart the application and try again. If this persists, share the technical details below.",
        ["Error.AutoTask.UnsupportedObjective.Message"] = "Objective advancement for this auto task is not implemented yet.",
        ["Error.AutoTask.UnsupportedObjective.Guidance"] = "This task mode is not supported in the current version. Please choose another supported task mode.",
        ["Error.AutoTask.LoopStage.ScriptNotConfigured.Message"] = "No script is configured for the Loop Stage auto task.",
        ["Error.AutoTask.LoopStage.ScriptNotConfigured.Guidance"] = "Select a target script on the Auto Tasks page or click \"Configure Scripts\" below before starting.",
        ["Error.AutoTask.LoopStage.InvalidTargetRound.Message"] = "Freeplay loop mode requires a target round greater than 0.",
        ["Error.AutoTask.LoopStage.InvalidTargetRound.Guidance"] = "Enter a valid positive target round in the task configuration and start again.",
        ["Error.AutoTask.LoopStage.MissingFreeplayBoundary.Message"] = "Freeplay loop mode requires a FreeplayBoundary instruction in the script.",
        ["Error.AutoTask.LoopStage.MissingFreeplayBoundary.Guidance"] = "Open the script in Script Editor, insert one FreeplayBoundary instruction between normal play and freeplay, save, and retry.",
        ["Error.AutoTask.LoopStage.DuplicateFreeplayBoundary.Message"] = "The script contains multiple FreeplayBoundary instructions, but only one is supported.",
        ["Error.AutoTask.LoopStage.DuplicateFreeplayBoundary.Guidance"] = "Open the script in Script Editor and remove the extra FreeplayBoundary instructions so only one remains.",
        ["Error.AutoTask.LoopStage.FreeplayExitedEarly.Message"] = "Freeplay exited before the configured target round was confirmed.",
        ["Error.AutoTask.LoopStage.FreeplayExitedEarly.Guidance"] = "Check whether the script leaked/defeated early, clicked Exit unexpectedly, or has an incorrect target round.",
        ["Error.AutoTask.LoopStage.MetadataMissing.Message"] = "Loop-stage script metadata was not loaded before entering the stage.",
        ["Error.AutoTask.LoopStage.MetadataMissing.Guidance"] = "Verify that the configured script file still exists and is valid, then restart the task.",
        ["Error.AutoTask.GoldBalloon.ScriptNotBound.Message"] = "No Gold Balloon script is bound for map \"{0}\".",
        ["Error.AutoTask.GoldBalloon.ScriptNotBound.Guidance"] = "Click \"Configure Scripts\" below to bind a script for this map, then start the task again.",
        ["Error.AutoTask.GoldBalloon.MetadataMissing.Message"] = "Gold Balloon script metadata was not loaded before entering the stage.",
        ["Error.AutoTask.GoldBalloon.MetadataMissing.Guidance"] = "Check your Gold Balloon script bindings and make sure the bound script file exists.",
        ["Error.AutoTask.Odyssey.MustStartInsideOdyssey.Message"] = "The Odyssey auto task must be started from inside the Odyssey flow; main-menu entry is not supported yet.",
        ["Error.AutoTask.Odyssey.MustStartInsideOdyssey.Guidance"] = "Enter the Odyssey screen (or an Odyssey stage) manually in-game first, then start the task.",
        ["Error.AutoTask.Odyssey.InsufficientScripts.Message"] = "Entered Odyssey stage {0}, but only {1} script(s) are configured.",
        ["Error.AutoTask.Odyssey.InsufficientScripts.Guidance"] = "Add enough Odyssey stage scripts in the task configuration and try again.",
        ["Error.AutoTask.Race.ScriptNotConfigured.Message"] = "No script is configured for Race Farming.",
        ["Error.AutoTask.Race.ScriptNotConfigured.Guidance"] = "Enter the ID of a managed race script in the Race Farming task card.",
        ["Error.AutoTask.Race.UnrecognizedUi.Message"] = "Race Farming could not recognize the current game screen.",
        ["Error.AutoTask.Race.UnrecognizedUi.Guidance"] = "Check capture and visibility, then start again from the main menu or the race event page.",
        ["Error.AutoTask.Race.UnsupportedUi.Message"] = "Race Farming cannot continue from the current screen ({0}).",
        ["Error.AutoTask.Race.UnsupportedUi.Guidance"] = "Return to the main menu or the race event page and start again.",
        ["Error.AutoTask.Race.InsufficientFunds.Message"] = "Race Farming stopped because there is not enough Monkey Money.",
        ["Error.AutoTask.Race.InsufficientFunds.Guidance"] = "Check your balance or wait for a free entry before starting again.",
        ["Error.AutoTask.Race.EventUnavailable.Message"] = "No race event was available on the main menu.",
        ["Error.AutoTask.Race.EventUnavailable.Guidance"] = "Check that the event is active, the game is online, and the race icon is visible.",
        ["Error.AutoTask.Race.ScriptFailures.Message"] = "Race Farming stopped after three consecutive script errors.",
        ["Error.AutoTask.Race.ScriptFailures.Guidance"] = "Check that the script matches the current race and review the failed steps in the run log.",
        ["Error.AutoTask.Race.UnknownDialog.Message"] = "Race Farming encountered an unsupported dialog.",
        ["Error.AutoTask.Race.UnknownDialog.Guidance"] = "Handle the dialog manually, then restart from the main menu or the race event page.",
        ["Error.AutoTask.BlackBorder.Incomplete.Message"] = "Black Border scan found no remaining runnable maps or all configured scripts have already finished.",
        ["Error.AutoTask.BlackBorder.Incomplete.Guidance"] = "Check that Black Border script bindings cover the remaining maps in the selected category and that the game is on the map selection screen.",

        // Domain errors: Library, Subscriptions & Bindings
        ["Error.Library.ScriptNotFound.Message"] = "The requested script file or managed script entry could not be found.",
        ["Error.Library.ScriptNotFound.Guidance"] = "The script may have been moved or deleted. Refresh the script library and try again.",
        ["Error.Library.SlotNotFound.Message"] = "The target task binding slot could not be found.",
        ["Error.Library.SlotNotFound.Guidance"] = "Close and reopen the script binding window, then try again.",
        ["Error.Library.NoBindingsToExport.Message"] = "There are no script bindings to export.",
        ["Error.Library.NoBindingsToExport.Guidance"] = "Bind at least one script in the binding configuration before exporting.",
        ["Error.Library.BlackBorderMapRequired.Message"] = "A target map must be selected before exporting a single-map Black Border subscription.",
        ["Error.Library.BlackBorderMapRequired.Guidance"] = "Select the map you want to export and try again.",
        ["Error.Library.ImportFailed.Message"] = "Failed to import the script or subscription package.",
        ["Error.Library.ImportFailed.Guidance"] = "Check that the file is not corrupted and uses a supported BetterBTD script or subscription format.",
        ["Error.Library.ExportFailed.Message"] = "Failed to export the script or subscription package.",
        ["Error.Library.ExportFailed.Guidance"] = "Make sure the destination folder is writable, disk space is sufficient, and the file is not open in another app.",

        // Domain errors: Desktop Clone
        ["Error.ChildSession.OperationFailed.Message"] = "The Desktop Clone operation could not be completed.",
        ["Error.ChildSession.OperationFailed.Guidance"] = "Open Desktop Clone diagnostics to verify your Windows account password, Remote Desktop policy, and child session state.",

        // Domain errors: Robot Control
        ["Error.RobotControl.ListenAccessDenied.Message"] = "Insufficient permissions for LAN HTTP listening; Windows denied binding this listen URL.",
        ["Error.RobotControl.ListenAccessDenied.Guidance"] = "1. Easiest fix: close BetterBTD, right-click it, and choose \"Run as administrator\" before starting Robot Control.\n2. If you only need local access on this PC, click \"Local\" to switch back to http://127.0.0.1:18766/ (no administrator privileges required).\n3. To avoid running as administrator every time, expand \"Technical details\" below and run the netsh URL reservation command."
    };
}
