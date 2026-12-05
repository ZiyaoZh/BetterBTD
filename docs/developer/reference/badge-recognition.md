# 地图徽章识别

AutoVision 在 `maps` 页面定位重复的 `map` 控件。每张卡片通过英文地图名 `InstanceId` 区分，`Bounds` 指向该卡片在当前帧中的范围。`Value` 包含地图分组 `tier`、边框 `border` 和已获得奖章 `medals`。锁定卡片的可点击性由控件自身描述。[地图卡识别](../../../Btd6.AutoVision/src/Recognition/MapSelection.cs)

黑框任务按 `VisionGameElements` 将目标地图、难度和玩法与卡片奖章对应。标准玩法分别检查 Easy、Medium 和 Hard。CHIMPS 的重试通关与无重试通关是两枚不同的识别结果，黑框只接受无重试通关。完整金边或黑边还可用于推断其中已包含的基础奖章。[身份与奖章映射](../../../BetterBTD/Models/GameElements/VisionGameElements.cs)

新增或调整识别时，保留可复现的真实选图截图，在上游验证边框类型、缺少中间奖章的卡片、两种 CHIMPS 奖章、锁定卡及搜索状态下的卡片位置。更新 BetterBTD 版本后，再验证任务挑选缺失奖章的地图和玩法。[新增地图工作流](../map-update-workflow.md)
