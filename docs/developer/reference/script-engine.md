# 脚本执行引擎

脚本执行引擎将持久化的 `ScriptDocument` 转换为顺序任务流，并通过可替换的运行时服务操作真实游戏或测试替身。

## 执行链路

```text
ScriptDocumentService
        ↓
ScriptTaskFlowService
        ↓
ScriptTaskFlowExecutor
        ↓
ScriptInstructionHandlerRegistry
        ↓
具体指令处理器
        ↓
Capture / StageState / Input / Delay / Log
```

`ScriptTaskFlowExecutor` 保证单实例运行，校验截图器和目标窗口，遍历步骤并生成 `ScriptExecutionResult`。失败信息包含步骤索引、指令类型、检查点、尝试次数和消息。

脚本失败的用户提示由 `LocalizationService.FormatScriptFailure` / `FormatScriptError` 按当前软件语言生成。已知指令错误携带稳定的 `MessageKey` 和 `MessageArguments`；必须保留原始 `Message` 供日志及 Test API 诊断使用。需要保持原异常类型的启动、构建和快捷键错误通过 `ScriptExecutionException.WithLocalization` 在 `Exception.Data` 中附加同样的信息。新增错误时应同步添加中英文资源，不能将英文异常消息直接用作用户提示。

本地化元数据和自动任务保留的底层 `ScriptFailure` 仅供进程内 UI 使用，带有 `JsonIgnore`，不更改 Test API 的失败消息与响应结构。未知异常显示本地化兜底提示，原始异常仍写入运行日志。当前提示文案见[中英对照审核表](script-error-messages-review.md)。

## 运行时服务

`ScriptExecutionRuntimeServices` 封装：

- 游戏窗口和截图状态
- 关卡状态探测
- 鼠标与键盘输入
- 延时与取消
- 运行日志

处理器依赖接口而不是直接访问 WPF 页面，因此测试可以提供 Fake Capture、Fake Input 和预设状态快照。

## 会话与检查点

`ScriptExecutionSession` 保存：

- `Running`、`PauseRequested`、`Paused`、`Completed`、`Cancelled`、`Failed` 状态
- 当前步骤、指令、检查点和重试次数
- 已完成步骤数和最后完成索引
- 内存日志与日志文件路径

暂停在 `ReachCheckpointAsync` 等安全边界生效。处理器不应在一次鼠标按下与释放之间等待暂停，也不应绕过会话直接长时间阻塞。

### 运行日志与失败现场

脚本启动时读取设置中的运行日志开关（默认开启）。开启时会写入 `User\Logs\ScriptExecution\` 文本运行日志，同时每条指令仅保留最近一次参与识别的源帧并在指令完成后释放；识别抛错时归档该输入帧，等待超时时归档最后一次参与判断的帧，首次观察前失败时只写错误上下文。关闭运行日志时不写入磁盘日志文件也不生成失败目录（内存运行日志仍供窗口实时显示）。取消和正常完成的脚本不创建失败目录。

失败现场位于本次脚本运行日志旁的 `Error_*` 子目录。`script.log` 记录源脚本、指令、检查点、尝试次数、失败消息及完整运行日志路径；有源帧时还记录帧序号和捕获时间，并生成 `observation.png`。自动任务调用的脚本拥有独立的观察帧，任务归档会向同一现场目录补充 `task.log`。

## 指令处理器

每个 `ScriptCommandType` 对应一个 `IScriptInstructionHandler`。当前处理器覆盖：

- 放置、升级、卖出、切换目标和能力设置
- 英雄物品与主动技能
- 鼠标点击
- 下一回合与快进动作
- 时间、金钱、回合和颜色等待
- 拆除地图障碍物并识别局内确认窗口
- 修改猴子坐标
- 注释

处理器应采用“检查前置状态 → 执行动作 → 验证结果 → 有界重试”的结构。不能仅以“输入调用没有抛异常”作为游戏动作成功的证据。

## 对象状态

`ScriptExecutionState` 按 `bindingId` 维护每只猴子的运行时状态：

- 对象 ID 和选择代码
- 放置顺序
- 最后已知坐标
- 预期升级等级

放置处理器建立坐标，升级、卖出和目标类处理器复用该状态。处理器更新状态时应以已验证的游戏结果为依据。

## 坐标

`CoordinateTransformService` 使用 `1920 × 1080` 参考系，在脚本坐标、窗口客户区坐标和屏幕坐标之间换算。非 16:9 客户区只进行独立缩放，因此调用方必须保留比例检查和用户警告。

## 间隔策略

- `InstructionCustom`：使用每条指令自己的 `intervalToNextInstructionMs`。
- `CommonOperationInterval`：用运行选项中的统一间隔覆盖常规步骤。

自动任务启动脚本时使用统一操作间隔，以便由任务卡片控制整体节奏。

## 脚本经验学习

“设置 → 游戏设置 → 脚本经验学习”是独立于拟人档位的全局设置。配置项 `ScriptExperienceModeName` 可取 `Off`（默认）、`Collect`、`Apply`。手动运行和自动任务均在启动时读取全局配置，运行窗口保存间隔或拟人档位时不会覆盖它。关闭时跳过缓存和调度，仅记录时复用原有快照。测试 API 默认关闭。

- `ScriptExperienceStore` 对地图、难度、模式、英雄、猴子对象和完整步骤序列计算 SHA-256，按指纹在 `%LOCALAPPDATA%\BetterBTD\ScriptExperience` 下保存本地 JSON。脚本文件格式不变。60 天未更新或损坏的缓存会被忽略。只有执行正常完成且允许写入共享数据时才用临时文件替换缓存。
- 普通塔同时启用放置检测和失败微调时，按步骤记录最近确认成功的基准坐标偏移。只把原搜索序列内的候选点提到首位，后续操作沿用本次确认的实际坐标。英雄和无检测路径不参与。
- 检测升级时，以步骤、路线、升级前等级区分样本。只有按键后等级增加一级且金币减少才采信成功前的读数。未升级时的金币仅作参考。每级保留最多 20 个区间，最近 5 个中至少 3 个下界接近最低成功金币才按下界中位数的 95% 提前恢复正常按键。低价成功会淘汰矛盾历史。
- 应用时，远低于预测值的基础观测间隔为 400 ms，接近时为 200 ms，保留更长的用户间隔和拟人采样。连续最多两次只观察，之后保底尝试。金币缺失、停滞或已接近目标时回到原流程。无预测时，连续三次金币不变才短暂退避。面板丢失后该指令停用学习，按原逻辑重选。始终使用原有检查点、取消机制及等级验证。

## 新增指令检查清单

1. 在脚本文档模型和枚举中增加持久化字段。
2. 更新编辑器指令模板、选项、属性面板和序列摘要。
3. 实现处理器并注册到 `ScriptInstructionHandlerRegistry`。
4. 补充成功、重试、取消和失败详情测试。
5. 更新 [脚本文件格式](../script-file-format.md) 和用户脚本指南。
6. 验证旧脚本缺少新字段时仍使用安全默认值。

返回 [开发者文档](../README.md) · [项目架构](../architecture.md)

## 战场画面观测

脚本从共享捕获会话读取游戏帧，由 AutoVision 提供当前页、弹窗和控件。现金来自 `cash`，回合读取 `round.current`。塔面板以当帧出售、塔信息或升级控件的位置区分左右，三路等级来自 `topPath`、`middlePath` 和 `bottomPath`。未确认的读数维持为空，脚本按自己的超时和取消条件等待。

放置英雄时发送英雄快捷键，等待读到 `battle.cancelPlacement` 后点击指定位置，再以普通暂停按钮重新出现确认退出摆放。用户脚本指定的坐标颜色等待继续按 1920 × 1080 坐标采样当前帧。
