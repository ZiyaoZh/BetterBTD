# Btd6.AutoVision.Core

此目录包含 [BTD6-AutoVision](https://github.com/ZiyaoZh/BTD6-AutoVision) 的进程内识别库，固定于上游提交 `c42901f0435c34a9cb731e81e76a9c00050a96f4`。模型配置、二进制特征、地图图鉴和英雄名称栏数据与源码属于同一版本。

本地保留对局教学弹窗、英雄识别以及收集活动精选 Insta 识别（`src/Recognition/FeaturedInstas.cs` 与 `data/featured-instas.json`）和英文界面 `COLLECT` / `CONTINUE` 按钮适配差异。同步时比对前一固定版本，合并这些差异。多人界面还需要同版本的 `data/coop.json`，包括队友入口、现金面板、金额符号和断线移除特征。

更新时在上游提交完成并运行 `dotnet run -c Release --project tests/NavigationChecks.csproj` 后，用 `git archive <上游提交> core src/Pages src/Recognition src/Navigation data` 导出至空目录。将导出目录下 `core/` 的文件放在本目录根部，按原路径同步 `src/` 和 `data/`，移除上游已删除的文件，并更新上述提交号。

每个窗口捕获会话创建一个 `VisionReader`，同一会话的真实连续帧按时间顺序传入 `Observe(bitmap, monotonicMilliseconds)`。断开或更换窗口时调用 `Reset()`。单张图片使用 `Read(bitmap)`。弹窗出现时 `Controls` 仅包含弹窗控件，`Bounds` 使用 1920 × 1080 基准。支持的游戏窗口应为 16:9。调用方持有输入租约，若使用 `VisionNavigator`，只在发送对应输入后调用 `Applied()`，随后用新帧继续规划。
