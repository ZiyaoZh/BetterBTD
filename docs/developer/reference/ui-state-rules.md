# 页面与控件观测

BetterBTD 从选定游戏窗口获取客户区画面，`AutoVisionFrames` 将 OpenCV 的 Mat 交给进程内 AutoVision 识别。导航观察按源帧序号去重并调用 `VisionReader.Observe`，诊断或脚本按需读取单帧。读不到新的捕获帧时，导航会清空稳定状态。识别器按 16:9 游戏画面布局工作，控件范围统一用 1920 × 1080 基准描述。

| 视觉输出 | 用途 |
| --- | --- |
| `Status` | `recognized` 表示已识别。切换、加载及未知画面分别标记为 `transitioning`、`loading`、`unknown`。 |
| `PageId`、`PopupId` | 弹窗优先。共享弹窗的宿主无法确定时，页面 ID 可以为空。 |
| `Controls` | 当前活动页面或弹窗的已观察控件。用 `Id` 和重复控件的 `InstanceId` 定位对象。 |
| `Bounds`、`CanClick`、`Value` | 分别给出基准边界、当前可点击性和类型化值的 JSON 表示。缺失控件或空值表示此次未能确认。 |

`GameUiStateService` 把页面与控件投影成自动任务状态。例如，`maps` 观察到 `closeSearch` 或 `searchQuery` 时表示地图搜索。战场统一使用 `battle`，从 `roundControl` 读取等待开始、普通速度或快速。游戏语言由模型自动处理。BetterBTD 的界面显示语言独立设置。

动作处理器从当前观察选择可点击控件，并从更新的帧判断下一步。扩展页面、弹窗和控件时，先在上游维护页面定义、样本和回放，再更新固定版本及业务映射。[视觉类库](../../../Btd6.AutoVision/README.md) · [自动任务架构](auto-task-architecture.md)
