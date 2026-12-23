# 自动任务架构

本文描述当前自动任务运行时的职责边界。用户配置方法见 [自动任务指南](../../user/auto-tasks.md)。

## 设计目标

- 将画面识别、通用导航、任务策略和脚本执行分开。
- 所有点击都在执行后重新识别状态，不假设页面一定跳转成功。
- 自动任务与单脚本执行共享捕获和输入资源，并保持全局互斥。
- 任务运行支持停止、暂停检查点、阶段状态和当前动作状态。
- 地图、难度、模式与脚本槽位使用稳定 ID，不依赖本地化文字。

## 组件

| 层 | 主要类型 | 职责 |
| --- | --- | --- |
| 协调 | `AutoTaskCoordinator` | 拒绝并发任务，管理当前运行实例 |
| 生命周期 | `AutoTaskRunner`、`AutoTaskExecutionSession` | 驱动主循环、阶段、暂停、取消和进度 |
| 策略 | `IAutoTaskStrategy`、`AutoTaskStrategyRegistry` | 根据任务类型和当前快照决定等待、导航、执行脚本、完成或失败 |
| 识别 | `CaptureVisionSession`、`GameUiStateService` | 读取捕获会话的观察并生成 `GameUiSnapshot` |
| 动作 | `GameUiActionExecutor` | 根据任务目标和活动控件执行下一步输入 |
| 脚本 | `IAutoTaskScriptResolver`、`IAutoTaskScriptExecutor` | 解析脚本槽位并复用脚本执行器 |

## 主循环

```text
捕获当前 UI
      ↓
检测界面是否持续无进展，必要时恢复或失败
      ↓
策略生成 AutoTaskDecision
      ↓
Wait / Navigate / StartScript / Complete / Fail
      ↓
动作后等待并重新捕获
```

`AutoTaskPhase` 表达任务进度：

```text
PreparingStage
→ NavigatingToStage
→ WaitingForLevelLoad
→ ExecutingScript
→ SettlingResult
→ AdvancingObjective
→ Completed / Failed
```

阶段用于表达粗粒度任务进度，不替代实时 UI 识别。`AutoTaskActivityKind` 由 Runner 发布，表达捕获、等待、导航、解析脚本、执行脚本和处理结算等当前动作；界面不得解析内部检查点或消息来推断动作。程序恢复循环时始终以最新画面为依据。

## UI 快照与导航

`GameUiSnapshot` 包含：

- `State`：规范化 UI 状态，例如主菜单、难度选择、关卡内、胜利或奖励页。
- Robot HTTP 摘要的 `confidence` 为兼容字段，未知状态取 0，已分类状态取 1。
- `StageState`：关卡内金币、回合、升级面板等状态。
- `Summary`：运行窗口和日志使用的摘要。

导航快照的 `Vision` 包含 AutoVision 页面、弹窗和活动控件。`SourceFrameSequence` 与 `CapturedAt` 标识源帧。动作完成后依赖更新的观察判断是否继续。[页面与控件观测](ui-state-rules.md)

运行窗口复用后台导航观察绘制识别值和当前页面的控件树。执行器选定控件后，在发送输入前通过任务进度发布来源快照和 `NavigationTarget`。窗口据此区分同一页面上的多个地图卡等控件实例。

## 任务覆盖

- 循环刷关按脚本目标选择地图、难度和玩法，通过战场与结算页面推进下一轮。
- 黑框按地图卡的身份、可点击状态和奖章选择下一关。标准奖章还要区分难度。[地图徽章识别](badge-recognition.md)
- 刷收集通过 [CollectionAutoTaskStrategy](../../../BetterBTD/Core/AutoTasks/Strategies/CollectionAutoTaskStrategy.cs) 选择唯一可点击的专家加成图，按方案和地图加载槽位。脚本地图必须匹配，难度、模式和英雄取自脚本。结算后重新选图，领奖与翻卡不计通关。主菜单入口为 `collection`，`collection_event` 按可点击的 `collect` 区分可领取状态，`back` 和 `play` 独立出现。`collection_cards` 按原始 `cardCount` 区分双卡和三卡，`card` 只列待翻位置，出现可点击的 `continue` 才归为开箱完成。单卡展示沿用 `reward`。地图搜索的 `collectionFilter` 与其他活动独立，需用新帧中地图的 `collectionBonus` 和 `tier` 复核加成与难度。
- 猴子小队的搜索按钮为 `monkeyTeamsFilter`，与金气球筛选独立。进图后的 `monkey_teams_intro` 归为 `StageHint`，通过当帧的 `dismiss` 关闭并重新识别。
- 金气球在搜索画面定位可点击的 `goldenBloonFilter` 并记录点击前的卡片排列。确认结果要求更新的帧序号与时间、已变化的排列，以及唯一可点击的新手地图候选。任一可点击卡片无法解析时继续等待。[筛选结果确认](../../../BetterBTD/Services/Tasks/AutoTasks/GoldBalloonFilterAttempt.cs)
- [刷竞速](../../../BetterBTD/Core/AutoTasks/Strategies/RaceAutoTaskStrategy.cs)使用一个托管脚本。任务从主页的 `race` 进入 `event_race`，点击 `start` 后处理可选的 `race_intro`。战场归属与输入交接见[导航与脚本协同](navigation-script-coordination.md)。

策略注册表还包含自定义脚本任务。收集与奥德赛的专属活动页尚待适配。

### 竞速循环

`RaceTargetWins` 默认为 0，表示持续挑战。只有本次任务接管的竞速对局获胜才推进目标。启动时已经显示的结算、共享活动成绩弹窗 `race_results` 和奖励不计入胜利。运行窗口从 `RaceStats` 读取挑战、胜负、用时与入场、重试状态。成绩读取失败不阻塞导航。

竞速直接进入 `victory` 或 `defeat`。未达到目标时优先点击 `retryRace`，兼容直接进入新局和出现 `race_retry_confirm` 的路径。免费、付费以及按钮可用但费用状态未知时都可重试。专属支付确认发出后等待新画面，不能用普通确认框代替。任务不限制猴币用量，也不点击购买通行证或猴币的按钮。缺少重试控件时尝试经主页重新进入活动。

游戏内失败允许连续重试。脚本步骤执行异常时重新观察，仍在对局则经暂停菜单重开，连续三次脚本执行异常后停止。脚本解析和启动预检失败不进入重试循环。

## 脚本解析

自动任务通过 `AutoTaskScriptQuery` 请求脚本。解析顺序由任务和请求决定，可能包括：

- 显式文件路径
- 多关卡脚本路径列表
- 托管脚本槽位 ID
- 地图、难度、模式和变体组成的绑定

脚本 ID 与绑定由 `ManagedScriptLibraryService` 管理。标签只提供说明和筛选，不应作为唯一绑定键。

用户从任务运行窗口启动任务时，运行时会先枚举本次任务范围内所有已绑定或显式配置的脚本，并逐一完成任务级依赖预检。当前预检只检查脚本使用的快捷键是否已配置；任一脚本存在缺失快捷键时，任务不会启动捕获、获取游戏控制权或执行任何脚本。未绑定槽位仍由原有运行时脚本解析流程处理。

## 暂停、取消与结算

- `RequestPause` 同时转发给自动任务会话和正在运行的脚本执行器。
- 暂停发生在检查点，避免把流程冻结在半次点击或按键之间。
- 取消通过 `CancellationToken` 传播到捕获、延时、导航和脚本执行。
- Runner 持续观察游戏状态。当前尝试的脚本 Worker 释放输入后，导航接管非关卡页面。[导航与脚本协同](navigation-script-coordination.md)

## 界面无进展

卡死跟踪结合当前 UI 状态、任务阶段和已完成关数判断进度。关卡内清除计时，以允许脚本长时间运行。在 AutoVision 会话中，到达无进展阈值时报告最后页面并结束任务。

## 失败边界

- 开启「设置 → 软件设置 → 运行日志」（默认开启）时，Runner 返回 `Failed` 前会通过 `IAutoTaskFailureArtifactWriter` 归档一次失败现场，在 `User\Logs\AutoTasks\Errors\<session>\<yyyyMMdd>\<timestamp_task>\` 中写入 `task.log` 和（有有效观察时的）`observation.png`，执行窗口可打开现场目录，设置页展开运行日志也可浏览最近日志、打开所在文件夹或清理日志。关闭运行日志后，不写入失败归档与文本日志。
- 查看 `observation.png` 和日志中的源帧序号、时间、识别结果。后台导航把图像随观察交给执行步骤。步骤没有有效观察时仅记录观察状态。嵌套脚本产生失败归档时，`task.log` 与 `script.log` 共用该脚本现场目录。
- 失败日志记录本地/UTC 时间、任务和脚本上下文、阶段、动作、检查点、界面状态、重试计数、错误消息与异常堆栈。截图不可用时仍写日志；归档异常不得覆盖原任务错误。
- `Cancelled` 表示用户或上层取消，不属于错误退出，不生成失败归档。
- 连续导航失败达到阈值后终止任务并保留最后快照。
- 未解析到脚本时立即失败，不在未知关卡中继续点击。
- 任务级依赖预检失败时不进入运行状态，也不占用捕获和输入资源。
- 未识别画面保留诊断并等待新观察。
- 新增 UI 状态必须同步检查优先级，结算、弹窗和奖励页通常应高于普通菜单页。

## 测试重点

- Fake 识别与 Fake 输入下的导航序列。
- 每种策略对关键 UI 状态的决策。
- 绑定缺失、脚本删除和重复脚本 ID。
- 多脚本任务应覆盖全部脚本的依赖预检、重复文件去重和后续脚本缺失快捷键的阻断行为。
- 暂停、恢复、取消和脚本结算中断。
- 达到连续导航失败阈值后的结果与日志。
- 失败归档的时间目录、截图和日志内容，以及截图/写盘失败不改变原失败结果。
- 未知、加载和关卡内画面的等待、超时与输入边界。
- 真实 `1920 × 1080` 中英文截图的规则回归。

返回 [开发者文档](../README.md) · [项目架构](../architecture.md)
