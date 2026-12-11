# 页面与控件观测

窗口客户区 → `GameCaptureService` 发布帧 → `CaptureVisionSession` 读取或稳定识别 → 任务与脚本使用各自的状态。

| 入口 | 消费者 | 语义 |
| --- | --- | --- |
| `ObserveLatest` | 导航、运行窗口、Robot 状态 | 针对同一会话的不同帧调用 `VisionReader.Observe`。重复读取复用结果。换窗、断帧或任务重置后，重新累积稳定状态。 |
| `ReadLatest` | 脚本 HUD | 单帧读取当下可见的现金、回合与面板状态。 |
| `ReadLatestPixel` | 脚本颜色等待 | 在指定坐标读取当帧 RGB。 |
| `AutoVisionFrames.Read` | 截图测试窗口 | 分析预览窗口自己的帧，可独立测试候选窗口和后端。 |

帧序号是 BetterBTD 发布有效画面时分配的递增序号，跨捕获会话保持递增。`CapturedAt` 对应产生该帧的时间，WGC 使用系统帧时间，DWM 和 BitBlt 使用开始采样的时间。`PublishedAt` 表示画面进入应用缓存的时间。动作确认同时要求序号前进、采集时间晚于发送输入。开启运行日志（默认开启）时保留本次识别对应的画面、序号和时间。

支持的游戏窗口比例为 16:9，控件范围统一使用 1920 × 1080 基准。

| 视觉输出 | 用途 |
| --- | --- |
| `Status` | `recognized` 表示已识别。切换、加载及未知画面分别标记为 `transitioning`、`loading`、`unknown`。 |
| `PageId`、`PopupId` | 弹窗优先。共享弹窗的宿主无法确定时，页面 ID 可以为空。 |
| `Controls` | 当前活动页面或弹窗的已观察控件。用 `Id` 和重复控件的 `InstanceId` 定位对象。 |
| `Bounds`、`CanClick`、`Value` | 分别给出基准边界、当前可点击性和类型化值的 JSON 表示。缺失控件或空值表示此次未能确认。 |

脚本的坐标颜色等待通过进程内 `VisionReader.ReadPixel` 独立采样。坐标按 1920 × 1080 缩放到实际帧，取最近整数（中点取偶）并限制到帧边界。连续查询同一有效帧的同一坐标会复用 RGB，脚本用各通道的容差判断是否继续等待。

`GameUiStateService` 把页面与控件投影成自动任务状态。例如，`maps` 观察到 `closeSearch` 或 `searchQuery` 时表示地图搜索。战场统一使用 `battle`，从 `roundControl` 读取等待开始、普通速度或快速。游戏语言由模型自动处理。BetterBTD 的界面显示语言独立设置。

动作处理器从当前观察选择可点击控件，并从更新的帧判断下一步。扩展页面、弹窗和控件时，先在上游维护页面定义、样本和回放，再更新固定版本及业务映射。[视觉类库](../../../Btd6.AutoVision/README.md) · [自动任务架构](auto-task-architecture.md)
