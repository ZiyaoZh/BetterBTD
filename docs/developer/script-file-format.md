# 脚本文件格式

当前脚本文件使用 JSON 文档结构，顶层固定为 5 个部分：

- `schema`
  - 固定值 `better-btd/script`
  - 用于识别 BetterBTD 脚本文件
- `formatVersion`
  - 当前格式版本为 `1`
- `metadata`
  - 脚本基础元数据
- `monkeyObjects`
  - 编辑器维护的猴子对象快照
- `instructions`
  - 指令序列

## Metadata

`metadata` 当前字段如下：

- `scriptVersion`
  - 脚本自身版本，默认 `1.0.0`
- `description`
  - 脚本说明
- `map`
  - 地图枚举名，例如 `MonkeyMeadow`
- `difficulty`
  - 难度枚举名，例如 `Medium`
- `mode`
  - 模式枚举名，例如 `Standard`
- `hero`
  - 英雄枚举名，例如 `Quincy`
- `tags`
  - 标签列表，既支持内建标签，也支持用户自定义标签

说明：

- `category` 和 `name` 已废弃，不再属于脚本文件格式。
- 脚本在“我的脚本”页中的显示名、导入来源、任务槽位绑定，属于脚本库管理信息，不写回单个脚本文件。
- 当前实现按最新格式工作，不再为旧字段增加兼容逻辑。

## Monkey Objects

`monkeyObjects` 是编辑器内部对象图的持久化快照。每个对象包含：

- `bindingId`
  - 编辑器内部稳定引用 ID
- `objectId`
  - 展示和追踪使用的对象键，例如 `DartMonkey:1`、`Hero:Quincy:1`
- `selectionCode`
  - 放置指令对应的选择值，例如 `Tower:DartMonkey`
- `placementOrder`
  - 放置顺序

这一层的目的是让脚本在回读后仍能稳定恢复对象引用关系。

普通猴塔和英雄的每次放置均拥有独立的 `bindingId` 和对象编号。出售后再次放置同一种英雄会生成新的对象，例如 `Hero:Quincy:2`，不会复用第一次放置的身份；重排指令保留已有编号和引用。英雄的 `selectionCode` 仍为 `Hero:Quincy`，不包含实例编号。旧脚本中的未编号英雄键（例如 `Hero:Quincy`）仍可读取，编辑器重建对象时会分配编号并保留绑定引用。

部署计划沿用以上绑定。协作模式、教程开关、让出记录和计划摘要仅属于本次请求或执行，均不写回脚本。参见[机器人控制协议](robot-control-http-api.md#部署教程和协作执行-v1)。

## Instructions

`instructions` 采用统一指令 DTO 设计：

- 每条指令都包含 `commandType`
- 其余字段为参数超集，未使用字段保持默认值
- 目标猴子类指令通过 `targetMonkeyBindingId` 关联 `monkeyObjects`
- 放置指令通过 `monkeyBindingId` 和 `monkeyObjectId` 维护对象身份

放置指令 `PlaceMonkey` 可选用 `additionalCoordinates`，元素为 `{"x":320,"y":450}`。原有 `positionX` 和 `positionY` 表示余数 0，数组依次表示余数 1 到 N−1，循环周期 N 为数组长度加一（1 至 256）。按地图回合 % N 取点，无起始回合。右下角为单三角时，地图回合为显示回合减一；普通或加速双箭头时，地图回合等于显示回合。空数组或省略字段均表示固定坐标。旧版程序忽略新增字段，只使用余数 0 的坐标，重新保存会丢失其他点位。

当前会持久化的关键字段包括：

- 猴子相关：`selectedMonkeyTower`、`monkeyBindingId`、`monkeyObjectId`、`targetMonkeyBindingId`、`targetMonkeyObjectId`
- 行为参数：`upgradePath`、`upgradeCount`、`switchDirection`、`switchCount`、`selectedAbility`、`clickCount`
- 资源和技能：`selectedInventoryItem`、`selectedActivatedAbility`
- 节奏控制：`nextRoundAction`、`nextRoundSendCount`、`waitMode`、`clickIntervalMilliseconds`
- 等待参数：`waitTimeMilliseconds`、`waitGoldAmount`、`waitRoundCount`
- 障碍物拆除参数：`obstaclePrice`（与 `positionX`、`positionY` 配合；旧脚本缺失时默认为 `0`）
- 坐标参数：`positionX`、`positionY`、`abilityCoordinateX`、`abilityCoordinateY`
- 颜色等待：`waitColorCoordinateX`、`waitColorCoordinateY`、`waitColorHex`、`waitColorTolerance`
- 附加信息：`commentContent`、`intervalToNextInstructionMs`、`notes`

## Example

```json
{
  "schema": "better-btd/script",
  "formatVersion": 1,
  "metadata": {
    "scriptVersion": "1.0.0",
    "description": "Early game farm route",
    "map": "MonkeyMeadow",
    "difficulty": "Medium",
    "mode": "Standard",
    "hero": "Quincy",
    "tags": [
      "collection",
      "custom-route"
    ]
  },
  "monkeyObjects": [
    {
      "bindingId": "f35513d719f04bb0a17ccfd8f4c57077",
      "objectId": "DartMonkey:1",
      "selectionCode": "Tower:DartMonkey",
      "placementOrder": 1
    }
  ],
  "instructions": [
    {
      "commandType": "PlaceMonkey",
      "selectedMonkeyTower": "Tower:DartMonkey",
      "monkeyBindingId": "f35513d719f04bb0a17ccfd8f4c57077",
      "monkeyObjectId": "DartMonkey:1",
      "positionX": 412.5,
      "positionY": 276.0,
      "intervalToNextInstructionMs": 100
    },
    {
      "commandType": "UpgradeMonkey",
      "targetMonkeyBindingId": "f35513d719f04bb0a17ccfd8f4c57077",
      "upgradePath": "Top",
      "upgradeCount": 2,
      "intervalToNextInstructionMs": 100
    }
  ]
}
```

## Implementation Notes

- 持久化模型位于 `BetterBTD/Models/ScriptEditor/ScriptDocumentModels.cs`
- JSON 读写位于 `BetterBTD/Services/MyScripts/ScriptDocumentService.cs`
- 编辑器状态和脚本文档互转位于 `BetterBTD/ViewModels/ScriptEditorPageViewModel.cs`
- “我的脚本”受管资源库默认位于应用安装目录下的 `User/MyScripts`；安装目录不可写时使用 `%LocalAppData%/BetterBTD/User/MyScripts`

返回 [开发者文档](README.md) · [脚本库设计](reference/script-library-design.md)
