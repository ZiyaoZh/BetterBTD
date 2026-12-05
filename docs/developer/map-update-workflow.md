# 新增地图维护工作流

地图识别、脚本元数据和托管任务槽位通过同一张地图关联。AutoVision 在选图页返回英文地图名，BetterBTD 将它解析成脚本和绑定中的 `GameMapType`。

1. 在上游 BTD6-AutoVision 的地图目录加入新地图的英文名、难度分组与卡片特征。用真实选图画面检查普通列表及搜索结果中的 `map` 控件，记录 `instanceId`、`value.tier`、锁定状态和卡片范围。运行上游回放后，按固定提交同步类库和模型。[类库同步说明](../../Btd6.AutoVision/README.md)
2. 在 `BetterBTD/Models/GameElements/MapDefinitions.cs` 追加 `GameMapType`，在同目录的 `GameElementCatalog.cs` 对应分组加入地图。脚本选择、黑框任务范围和托管槽位从这里取可选地图。
3. 检查 `VisionGameElements.TryGetMap` 能否将实际 `instanceId` 解析为新成员，以及 `MapName` 能否返回目录中的原始名称。解析会忽略大小写并去除空格和标点。命名仍不一致时，在集中映射中添加明确别名。
4. 在 `LocalizationService.Resources.GameElements.cs` 的中英文资源中分别添加显示名称。脚本持久化继续使用枚举名。若还需要从旧版 `.btd6` 的数字地图编号导入该地图，先核实旧格式 ID，再维护显式映射。
5. 核对身份映射测试、地图分组和新增地图对应的托管槽位。涉及新卡面、锁定遮罩或奖章布局时，保留可复现截图并验证任务能选中正确卡片。

```powershell
dotnet test BetterBTD.slnx -c Release /p:Platform=x64
```

返回 [开发者文档](README.md) · [开发指南](development.md)
