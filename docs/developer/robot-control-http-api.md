# 机器人控制 HTTP 消息协议

在被控电脑打开 BTD6，在 BetterBTD 的“自动任务”中启动“机器人控制”。启动时会检查游戏捕获，监听期间独占游戏控制权。停止卡片会取消正在执行的动作，等待清理并关闭监听。只中断某次操作请使用下方 cancel 接口。

## 本机和局域网

默认监听地址为 `http://127.0.0.1:18766/`。每次启动 BetterBTD 时，“机器人控制”任务展开项会自动预填一个随机访问口令（如 `BTBTD-XXXXXX`），仅本次运行有效，也可直接修改为自定义的至少 8 位不含空格的可见 ASCII 字符。

1. 展开“机器人控制”卡片，确认或修改访问口令。跨设备访问时，可直接点击“局域网监听”自动填入本机局域网 IPv4 地址（如 `http://192.168.1.23:18766/`），或手动填写本机 IPv4 地址 / `http://0.0.0.0:18766/`（内部自动映射为 HTTP.sys 通配符 `http://+:18766/`；只支持 HTTP 根地址）。点击“本机监听”可切回 `http://127.0.0.1:18766/`。
2. 局域网监听需要以管理员身份运行 BetterBTD，或在 Windows HTTP.sys 中为该 URL 和运行账号配置 URL 保留权限（`netsh http add urlacl`）。仅允许控制电脑的 IP 通过专用网络防火墙访问此端口。程序不会自动修改系统权限或防火墙。
3. 将卡片中的口令提供给控制端。所有请求（包括本机请求）都要带 `Authorization: Bearer <token>`，缺失或错误返回 401。接口面向非浏览器客户端，拒绝带 Origin 的请求。

> [!WARNING]
> HTTP 不加密。仅在隔离且可信的测试网络或加密隧道内使用，禁止公网暴露。令牌持有者可以操作游戏，包括触发消耗游戏货币的动作。请勿将令牌写进 URL、仓库或共享日志。

## 外部控制流程

以下路径均相对于 `/api/robot-task/`。动作参数放入 JSON 的 `parameters` 对象。先用 `GET actions` 查看元数据，只调用 `isImplemented: true` 的动作。旧的创建房间、加入房间等专用动作仍是占位项。

| 请求 | 行为 |
| --- | --- |
| `GET game` | 读取最新观测，返回页面、弹窗和当前活动区域的 `controls`。未知画面返回空列表。 |
| `GET screenshot` | 读取游戏客户区 PNG 和同一帧的单帧识别结果。使用相同的 Bearer 鉴权，禁止缓存。 |
| `POST actions/click_control/execute` | 参数为 `controlId`，重名时附上 `instanceId`。可指定 `pageId` 和 `popupId` 防止误点，空字符串表示无弹窗。只点击 `canClick` 为真的控件。 |
| `POST actions/input_text/execute` | 必填 `pageId`、`controlId`、`text`。替换已识别的房间代码或地图搜索文本，不提交。 |
| `GET tasks` | 返回 `tasks` 键列表。可读取卡片配置或本次直接传参。 |
| `POST actions/run_auto_task/start` | 参数 `taskKey` 可取 `goldballoon`、`blackborder`、`loopstage`、`monkeyxp`、`race`，超时 24 小时。竞速需要显式授权付费重试。 |
| `GET scripts` | 返回本机托管脚本库的 `scripts`，含 ID、名称、地图、难度、模式和英雄。 |
| `POST actions/run_script/start` | 参数 `scriptId` 来自上述列表，不接受文件路径。仅允许在无弹窗的 InLevel 对局中启动，超时 6 小时。调用方应检查脚本与对局匹配。 |
| `GET operations/{operationId}` | 查询运行快照或终态结果。内存保留最近 32 个已结束操作，监听重启后清空，查不到返回 404。 |
| `POST operations/{operationId}/cancel` | 请求取消该操作，返回 202。ID 过期或不匹配返回 409。 |

点击会先重新核对目标，发送一次点击并等待更新的帧。Completed 只表示已取得点击后的观测。检查响应的 `state` 或再次查询 `game` 确认效果，超时也可能已经点击，避免盲目重试。控件包含 `id`、`instanceId`、`availability`、`canClick`、`bounds`（1920 × 1080 基准）和 `value`。

### 观测时间与截图

`GET game` 保留原字段和控件，使用 AutoVision 的连续帧稳定结果。帧号 `sourceFrameSequence` 在捕获会话内使用，时间为带时区的 ISO 8601。仅在 `isFresh=true` 且未到 `validUntil` 时使用观测。有效期从 `capturedAt` 起按捕获周期的五倍计算，限制在 1.5 至 5 秒。无帧时帧号和截止时间为 `null`，`isFresh=false`，忽略占位时间。历史操作中的状态可能已经过期。新鲜度只说明捕获时间，识别是否成功请看 `visionStatus`。

`GET screenshot` 返回 JSON，含 `capturedAt`、`validUntil`、`sourceFrameSequence`、`width`、`height`、`gameArea`、`referenceWidth=1920`、`referenceHeight=1080`、`mimeType=image/png`、`imageBase64` 和 `game`。解码 Base64 即可读图。无有效帧或编码完成时已过期返回 HTTP 503 和 `{"code":"NoFreshFrame"}`。截图可能含玩家信息，避免写入公共日志。

- 捕获层已裁到游戏客户区，`gameArea` 为整张图的像素矩形，原点在左上。基准点 (x, y) 映射到像素 (gameArea.x + x × gameArea.width / 1920, gameArea.y + y × gameArea.height / 1080)，四舍六入五取偶后限制在图内。识别支持 16:9 窗口。
- 截图内的 `game` 与图片共用一份像素，使用独立单帧识别，不推进稳定状态。单帧可能抖动，尤其是回合与金币。单独轮询的 `GET game` 可能已是下一帧，稳定器也可能短暂保留已确认的 HUD 数值。需要逐像素核对时使用截图内的 `game`。执行动作前重新确认稳定状态。

### 对局与多人大厅

- `gold`、`round`、`isPlacingMonkey` 来自本次战场快照，零金币有效。暂停菜单 `isPaused=true`，无弹窗战场为 false，回合间等待可查 `roundControl.value`。`isCoop` 在多人大厅、多人选图、合作提示、合作退局确认或看到队友控件时为 true。缺少证据时返回 `null`，例如升级面板遮住队友入口时。所有未知数值或开关均用 `null`。
- 多人选图页 `coop_maps` 打开搜索后可出现 `collectionFilter`。筛选后重新读取地图卡片，每张 `map` 的 `value` 包含 `tier` 和布尔值 `collectionBonus`。筛选结果可以跨级别。仅将可点击、级别匹配且加成为 true 的卡片作为候选。使用 `click_control` 时可附带 `collectionTier`（例如 `Expert`），必须同时传入地图 `instanceId`。服务在点击前再次核对多人选图页、无弹窗、卡片级别和加成，缺少证据时拒绝。省略参数保留普通选图行为。
- 识别到无弹窗的 `coop_lobby` 时返回 `lobby`，其他页面为 `null`。字段有 `map`（如 Hedge）、`difficulty`、`mode`、`partition`、`slots`（slot1 至 slot4）、`joined`、`capacity`、`readyAvailable`、`loading` 和 `hostEvidence`。四栏状态齐全时统计 occupied 为已加入，occupied 加 waiting 为容量，closed 不计。空控件表示加载，人数和容量未知。部分栏位缺失时加载状态和两项统计均未知。
- `hostEvidence` 列出可点击的更换地图、公开和栏位管理控件 ID，空数组无法判定身份。公开后准备按钮居中，按最新的 `ready` 控件判断可用性。发车前连续确认人数和准备状态，不要用单帧推断玩家持续在线。脚本运行时只读观测。
机器人以 `executionMode=cooperative` 运行脚本时，在指令开始和等待检查点串行处理猴子小队、金气球、教学、英雄解锁、玩家升级和猴子解锁提示。仅处理连续新帧上相同且唯一可点击的对应按钮，点击后复查。进入处理后若 8 秒仍未恢复战场则中断脚本。客户端不得在脚本运行时另发并行点击。普通脚本执行模式不启用此行为。

多人房间加载地图时仍返回 `coop_lobby`，占位画面没有可操作控件。开局合作说明返回 `battle` 和 `coop_intro`，点击 `dismiss` 后重新观测，部分模式还会显示规则提示。重连倒计时返回 `battle` 和 `coop_reconnecting`，仅有只读的 `message`，此时 `isCoop=true`，金币、回合未知，请等待新帧。重连失败后蓝色双按钮提示返回 `coop_rejoin_confirm`，可用 `confirm` 请求重新加入或用 `cancel` 打开放弃重连二次确认 `coop_abandon_confirm`。二次确认的 `confirm` 退出，`cancel` 返回。两层均需明确操作，先停止正在执行的脚本，再按新帧确认结果。多人暂停沿用 `pause`，底部为 `store`、`home`、`resume`。点击 `home` 后的 `coop_exit_confirm` 提供 `cancel`（返回暂停）和 `confirm`（离开对局）。导航不会自动确认退局。

网络不可用提示 `network_error` 是独立共享弹窗，页面 ID 始终为 `null`，即使刚刚识别到背景页面也不会继承。只提供只读的 `message` 区域和可点击的 `dismiss`，关闭后应重新读帧。支持共享弹窗处理的自动任务可关闭该提示，关闭不代表网络已经恢复。无标题的中文“无法连接。请检查网络连接。”也使用该 ID，可用 pageId 空字符串、popupId 为 network_error 和 controlId 为 dismiss 校验操作。

多人对局仍使用 `battle`。点击回合下方的 `coopPanel` 后重新观测，两人、三人和四人局分别最多显示 1、2、3 个打钱按钮，识别到“请求给钱”后停止扫描队友行。打钱控件根据玩家徽章、绿色按钮和金额符号 $ 识别，不依赖余额旁的金币图标。现金面板提供 `closeCoopPanel`。打钱时用 `giveCash` 和队友的 `instanceId`（如 `P3`）指定收款人。面板跳过自己，行号不能用作玩家编号。每次金额会随余额变化，点击后应核对余额。

协作 `run_script` 成功完成时，`data.supportsGuardedGiveCash=true` 表示服务端支持打钱点击前复核。Live Agent 仅在收到本局自有操作的该标志后自动打钱。每次 `click_control` 先移到目标并停稳，再读取此后的新帧，要求帧龄小于 150 毫秒、窗口仍在前台、光标仍在目标处、队友编号及按钮位置不变、面板可见且没有弹窗和该队友的断线或移除标记。核对通过后原地点击，再观测新帧。识别与游戏接收输入之间仍存在时间差。

中文界面用 `playerDisconnected` 按玩家编号报告“已断开连接”。文字居中时该行没有操作，文字下方出现“移除”时额外返回只读的 `removePlayer`（`canClick=false`）。两种状态均不返回该玩家的 `giveCash`。无法确认金额或连接状态时可能两个控件都不返回。请等待新帧，勿沿用旧坐标或自动改给其他人。

所有动作都支持 `/start` 和原有的 `/execute`。前者通过预检后立即返回 202 和运行快照，后者等待最终结果。运行时轮询操作 ID，查看 `status`、`progressPercent`、`message` 和 `data`。自动任务上报阶段、活动、界面和完成关数，脚本上报步骤、指令和检查点。取消后 `cancellationRequested` 置为 true，底层执行器协作退出，清理期间仍拒绝其他动作。最终状态可为 Completed、Failed、TimedOut 或 Cancelled。客户端断开不会中断已启动的操作。

### 输入房间代码与地图名称

先通过 `GET game` 确认当前页面无弹窗且目标可点击。例如在加入比赛页向 `POST actions/input_text/execute` 发送

```json
{"parameters":{"pageId":"coop_join","controlId":"code","text":"ABCDEF"}}
```

- `coop_join/code` 只接受 ASCII 字母和数字，自动转为大写。动作不检查房间是否存在。要加入比赛，确认输入后另行调用 `click_control` 点击同页的 `start`。
- 单人和多人选图页先打开搜索，再用 `maps/searchQuery` 或 `coop_maps/searchQuery` 输入地图名称，支持中文。
- `text` 必须是非空白单行字符串，最多 64 个 UTF-16 代码单元。控制字符和换行符会被拒绝。

动作点击文本框并重新观测，确认目标窗口在前台后按 Ctrl+A 全选，再检查页面和窗口，通过 Windows Unicode 输入替换文本。即使启用硬件模拟，文本本身也使用软件输入，不读写剪贴板。返回 `Completed` 表示输入后新帧中的控件值为 `已输入`，无法核对具体字符或排除已有内容。失败或超时后先检查画面，避免盲目重试。旧版本请先通过 `GET actions` 确认能力。

### 脚本检索与详情

`GET scripts` 不带查询参数时仍返回全量 `{ "scripts": [...] }`。带任一查询参数时返回 `total`（过滤后、分页前的数量）、`page`、`pageSize` 和 `scripts`。按脚本更新时间倒序、名称排序。检索读取托管库索引，忽略文件缺失、元数据无效或 ID 不安全的记录。请通过脚本库导入和更新脚本。

| 查询字段 | 规则 |
|---|---|
| `q` | 名称或 ID 子串，不区分大小写。中文等字符使用 URL 编码 |
| `map`、`difficulty`、`mode`、`hero` | 按枚举名精确匹配，不区分大小写。各条件同时生效 |
| `taskKey` | 筛选候选任务，见下文的 `taskKeys` |
| `page`、`pageSize` | 页码从 1 开始，默认每页 50 条，最多 200 条。超出结果范围返回空数组 |

未知字段、重复字段、非法分页返回 400。无匹配返回 200。示例请求如下。

```http
GET /api/robot-task/scripts?taskKey=loopstage&map=MonkeyMeadow&difficulty=Easy&mode=Standard&page=1&pageSize=10
```

- `GET scripts/filters` 返回当前脚本库具有的 `maps`、`difficulties`、`modes`、`heroes`，各项包含 `value`、`zh`、`en`。请求中使用 `value`。
- 列表项包含 `scriptId`、`name`、`map`、`difficulty`、`mode`、`hero`、`available`、`taskKeys`。候选任务按元数据推断。循环刷关可选全部托管脚本，竞速检索只列出带 `race` 标签的脚本，金气球按初级地图、黑框按难度模式、猴子经验按地图及简单标准昆西筛选。候选结果不能保证通关或符合当期竞速。启动竞速时可明确指定未贴标签的脚本。
- `GET scripts/{scriptId}` 返回单个列表项及 `description`、`tags`、`scriptVersion`、`formatVersion`、`stepCount`。未知或不可用的 ID 返回 404。接口不接受文件路径。

### 部署教程和协作执行 v1

以下路由共用机器人鉴权。先从 `GET actions` 找到 `run_script`，确认 `isImplemented` 为真且 `parameters` 中 `executionMode.allowedValues` 含 `cooperative`。然后获取计划并检查 `schemaVersion == 1`、`cooperativeCompatible`、地图和各项警告。任何一项不满足时停止协作启动。旧服务器可能忽略新增参数，不能只检查动作名。

| 请求 | 效果 |
|---|---|
| `GET scripts/{scriptId}/deployment-plan` | 只读托管脚本。无需战场或游戏输入，未知 ID 返回 404 |
| `POST scripts/{scriptId}/deployment-preview` | 无请求体，开启或替换本机攻略遮罩。返回 `enabled` 和 `planRevision`。有运行任务时返回 409。只在识别到无弹窗的战场后绘制 |
| `DELETE deployment-preview` | 关闭预览，不取消脚本，也不清空其他遮罩 |
| `POST actions/run_script/start` | 传 `parameters.scriptId`。默认 `executionMode=normal`。两种模式省略 `overlay` 都跟随本机 `ScriptOverlayEnabled`（初始关闭）。显式布尔值只覆盖当次运行，执行结束自动清理。启动脚本会替换已有预览 |
| `GET operations/{operationId}` | 轮询运行中和终态的 `data.deployment`。刚受理或尚未进入执行器时可能没有该字段 |

计划的 `scriptId`、`planRevision`（规范化文档摘要）和运行响应外层的 `operationId` 分别标识脚本、内容和本次运行。普通模式也可提供版本锁。预检和执行前都会拒绝不匹配的版本。协作模式必须提供计划版本。客户端不计算或传入塔价。此前的 `minimumGold` 参数已移除，旧客户端仍发送该参数时请求会被拒绝，请同步更新客户端和服务端。放置检测和微调遵循脚本设置，详见[脚本引擎](reference/script-engine.md)。

协作部署计划支持 `MouseClick`、`RemoveObstacle`、`PlaceHeroInventory` 和 `FreeplayBoundary`。这些步骤不绑定猴塔。前两种指令以及需要指定目标的英雄道具在步骤中提供 `x`、`y`，越出 1920 × 1080 画布时仍会产生阻断警告 `OutsideCanvas`。旧版服务端可能返回 `UnsafeCommand`，请以当前服务端生成的计划为准。

以下 PowerShell 示例沿用本页的 `$base` 和 `$headers`，仅用于已确认每只普通飞镖猴 170 金币足够的脚本。根据实际战场调整价格。单独预览可只执行前两次脚本请求和 DELETE。

```powershell
$action = (Invoke-RestMethod "$base/actions" -Headers $headers).actions | Where-Object key -eq run_script
$mode = $action.parameters | Where-Object key -eq executionMode
if (!$action.isImplemented -or 'cooperative' -notin $mode.allowedValues) { throw '需要支持协作的服务端' }
$id = '替换成托管脚本ID'
$plan = Invoke-RestMethod "$base/scripts/$id/deployment-plan" -Headers $headers
Invoke-RestMethod "$base/scripts/$id/deployment-preview" -Method Post -Headers $headers
Invoke-RestMethod "$base/deployment-preview" -Method Delete -Headers $headers
if ($plan.schemaVersion -ne 1 -or !$plan.cooperativeCompatible) { throw '检查计划警告' }
$body = @{ parameters = @{ scriptId = $id; executionMode = 'cooperative'; overlay = $true
    planRevision = $plan.planRevision } } | ConvertTo-Json -Depth 5
$op = Invoke-RestMethod "$base/actions/run_script/start" -Method Post -Headers $headers -ContentType application/json -Body $body
$state = Invoke-RestMethod "$base/operations/$($op.operationId)" -Headers $headers
$state.data.deployment
```

计划的 `referenceWidth=1920`、`referenceHeight=1080`，坐标与上文 screenshot 的 `gameArea` 映射一致。与游戏源一起裁剪、缩放。截图和识别帧不合成教程。本机按 `iconKey` 加载离线 BTD6 图标，未知类型使用通用猴子图标。见[素材来源与权属](../../BetterBTD/Assets/Images/Deployment/NOTICE.txt)。

- `towers[]` 按放置顺序给出 `bindingId, order, iconKey, placeIndex, x, y, sellIndex, finalLevels`。编号从 1 开始，步骤从 0 开始。没有出售时 sellIndex 为空。英雄和无法确定的路线不显示最终等级。
- `steps[]` 保留步骤索引 `index`、`command`、绑定和放置或改坐标的 x/y。升级含 `path, before, after`，等级对象为 `{top,middle,bottom}`。独立等待含 `waitMode, waitTarget`（毫秒、金币或回合，颜色等待目标为空）。全局技能含 `ability`。未关联的步骤 bindingId 为空。`warnings[]` 给出 `index, code, blocking`。未知指令、无效引用、自由点击等需要人工处理。独立等待、全局技能、依赖出售收入等提示需结合实际策略审查。
- 运行中保留原进度字段，并附加 `stepIndex` 和 `placementPhase`。以下是 `data.deployment` 的字段节选。运行期间按绑定合并 `objects` 和计划，已放置点用运行坐标替代计划坐标，`current` 为首个未完成步骤，`next` 为紧随其后的脚本步骤，均与计划的步骤结构一致。完成后两者为空。两种模式下未检测的普通塔放置记为 `Unverified`。

```json
{
  "schemaVersion": 1, "executionMode": "cooperative",
  "objects": [
    {"bindingId":"A","status":"Yielded","reason":"PositionUnavailable","observedLevels":null},
    {"bindingId":"B","status":"Placed","x":954,"y":450,
     "expectedLevels":{"top":1,"middle":0,"bottom":0},"observedLevels":{"top":1,"middle":0,"bottom":0}}
  ],
  "successfulCount":2, "yieldedCount":1, "skippedCount":2,
  "skippedIndices":[2,4], "skipReason":"BindingYielded"
}
```

协作模式下，`Yielded` 的 `reason` 包括放置位置不可用 `PositionUnavailable`、连续选塔未打开面板 `UpgradePanelUnavailable`、升级按键连续无效 `UpgradeStalled` 和反复误选英雄 `RepeatedHeroSelection`。升级阶段让出会终止当前升级，后续关联指令计入 `skippedIndices`，不会补放。详见[协作升级停滞与让出](reference/script-engine.md#协作升级停滞与让出)。

`completedStepCount` 和终态 `executedStepCount` 沿用流程计数，包含让出和跳过。实测值是最近一次完整读取的面板等级，空值表示未知。让出只代表机器人放弃该绑定，保留原计划建议，不能推断队友已建塔。已出售显示为 `Sold`。只在局次和版本一致时消费快照，终态、停止、切图或失联应撤下标记。参见[执行与实测说明](reference/script-engine.md#多人协作与教程遮罩)。

### 同局协作故障续跑

仅适用于执行器报告失败的协作脚本。先检查 `GET actions` 中 `run_script.parameters` 包含 `resumeTicket`，并通过原操作 ID 确认终态为 Failed。旧服务不支持时保持观测，禁止当作普通启动发送。

- `GET operations/{operationId}/recovery?image=1` 读取最近一次故障，沿用机器人鉴权。响应含 operationId、scriptId、planRevision、index（零基）、kind、expires、ticket 和 screenshot。图片结构同 GET screenshot，来自执行器报错时最近有效帧，可能已经过期。缺图或省略 image 时为 null。仅内存保留 90 秒，过期或不存在返回 404。图片可能包含玩家信息，票据与图片不得写入公开日志。
- 只有 ticket 非空才能提交。BeforeInstruction 表示处理器未进入，Wait 重做等待，VerifyUpgrade 重新选择已放置普通塔并核对三路等级，仅补齐未达标的升级。结果未知的放置、出售等没有恢复候选。不能提交任意 startStepIndex。
- `POST actions/run_script/start` 使用原 scriptId、executionMode=cooperative 和 planRevision，在 parameters 内增加 resumeTicket，顶层附唯一 requestId。仍走原预检与独占操作。服务端验证版本、捕获会话、协作战场、新鲜帧、回合和执行游标，一次消费凭据，复用原运行状态。观察到结算、离开、回合倒退等情况时失效。此判断依赖连续观测，不能代替游戏提供的局次标识。
- 202 返回新操作，后续监控、取消使用新 ID。响应丢失时查询原 recovery 路由，凭据消费后返回 operationId、successor、requestId，只有请求编号相符才能接管。不得重发。进度和终态步数含恢复起点之前的前缀，终态另有 startStepIndex。取消、超时和重启不支持续跑。

### 参数化自动任务

先请求 `GET tasks/{taskKey}` 确认服务器支持所需参数。旧版可能忽略 `options`，尤其不能依赖旧版执行 `maxRuns` 限制。当前开放下表五种任务，收集活动支持桌面启动，收集活动和奥德赛尚未开放 HTTP 启动。所有写入与启动都需要监听口令。

| 路由 | 请求和响应 |
|---|---|
| `GET tasks/{taskKey}` | 返回 `fields`（类型、范围、可选值、是否必需、是否仅限单次运行）、`warnings` 和黑框的 `mapsByCategory` |
| `GET tasks/{taskKey}/config` | 返回 `taskKey` 和当前卡片的 `options` |
| `PUT tasks/{taskKey}/config` | 请求体直接传要更新的选项，例如 `{"scriptId":"替换为脚本ID","operationIntervalMs":200}`。合并后更新卡片并保存到应用配置 `RobotTaskDefaults`，重启后加载。空字符串可清除脚本 ID |
| `GET tasks/{taskKey}/bindings` | 返回 `slots`，每项含 `slotId`、`stageTarget`、`qualifiers`、`scriptId`、`available`（托管脚本有效）、`builtIn`（使用内置脚本） |
| `PUT tasks/{taskKey}/bindings` | 请求体直接传槽位到 ID 的映射，只更新指定槽位。传 `null` 清除绑定。整批校验通过后写入原有绑定文件 |
| `POST tasks/{taskKey}/validate` | 请求体直接传选项或 `{}`。检查合并后的参数、脚本、绑定和按键，不操作游戏。成功返回 `valid: true`、`taskKey`、`warnings` 和 `missingSlots` |
| `POST actions/run_auto_task/start` | 请求体为 `{"parameters":{"taskKey":"loopstage","options":{"scriptId":"替换为脚本ID","maxRuns":3}}}`。执行同一套预检后返回 202。同步 `/execute` 使用相同的请求体 |

所有任务都支持 `operationIntervalMs`（20–60000 毫秒）。选项名区分大小写，枚举值不区分大小写。省略字段沿用卡片值，启动和预检不会写入卡片或绑定文件。标为 `runOnly` 的字段不能用 `PUT config` 保存。

| taskKey | 其他选项 |
|---|---|
| `loopstage` | 必须有 `scriptId`。`runMode` 取 `Standard` 或 `FreeplayUntilRound`。后者需要脚本恰有一个自由游戏分界，`exitAfterRound` 至少为 1。`maxRuns` 仅本次有效，省略或 0 表示不限制次数，正整数按成功关数累计，回到主菜单后结束 |
| `race` | 必须有 `scriptId`。`targetWins` 为非负整数，0 表示持续挑战。**竞速可能消耗猴币**，每次预检、启动都必须在选项中传 `"allowPaidRetry":true`。旧的仅传任务名的竞速请求将返回 400 |
| `blackborder` | `category` 为地图分组，`map` 为同组地图或 `__all__`。改变分组但未传地图时重置为该组全部地图。支持临时 `bindings` |
| `goldballoon` | 支持初级地图的临时 `bindings` |
| `monkeyxp` | 支持临时 `bindings`，限对应地图的简单、标准、昆西脚本，未覆盖的空槽使用内置脚本 |

例如，将 `{"goldballoon/MonkeyMeadow":"替换为脚本ID"}` 发送到 `PUT tasks/goldballoon/bindings` 会持久保存。仅本次覆盖时，在 `options` 中传 `{"bindings":{"goldballoon/MonkeyMeadow":"替换为脚本ID"}}`。请从槽位列表获取键。黑框和金气球按地图检查绑定。黑框允许同图跨模式复用，调用方应核对难度和模式。所选范围完全没有可用绑定会拒绝启动，部分空槽在预检的 `missingSlots` 中列出。黑框会跳过空槽，金气球遇到缺失地图可能中止。

`OverwriteSave` 提醒可能覆盖已有对局存档，`PaidRetry` 提醒可能付费重试。参数、脚本或按键校验失败会返回 400 和错误信息。任务运行中写入配置或绑定返回 409，等待操作结束再提交。配置和绑定是两次独立写入。启动时重新预检并使用本次解析的脚本和绑定，运行时仍需保持脚本文件可用。

断线重连可查询 `GET operations/current` 和 `GET operations/last`，无对应操作时返回 JSON `null`。运行中的进度在 `data` 内，除阶段、活动、界面、成功关数外，还可读取 `scriptId`、`scriptName`、`map`、`maxRuns`、`elapsedSeconds`、`currentRound`。地图来自指定脚本元数据，回合数来自观测，无数据时可能为空。刚接受的请求可能尚未上报进度。终态以 `status` 为准。

### 控制端 PowerShell 示例

将 `$token` 和 `$base` 替换为卡片中显示的口令与监听地址：

```powershell
$base = 'http://192.168.1.23:18766/api/robot-task'
$token = 'BTBTD-XXXXXX'
$headers = @{ Authorization = "Bearer $token" }
$game = Invoke-RestMethod "$base/game" -Headers $headers
$game | Select-Object pageId, popupId, uiState
$game.controls | Where-Object canClick | Format-Table id, instanceId, availability
(Invoke-RestMethod "$base/scripts" -Headers $headers).scripts
(Invoke-RestMethod "$base/tasks" -Headers $headers).tasks

function Start-RobotAction($action, $parameters) {
    $body = @{ parameters = $parameters } | ConvertTo-Json -Depth 8
    Invoke-RestMethod "$base/actions/$action/start" -Headers $headers -Method Post -ContentType 'application/json' -Body $body
}
# 选择一项，将占位值替换为上面查询到的 ID。
# $op = Start-RobotAction click_control @{controlId='控件ID'; pageId=$game.pageId; popupId=[string]$game.popupId}
# $op = Start-RobotAction run_script @{scriptId='脚本ID'}
# 检查服务端能力，再选定要跑的托管脚本。示例只跑一次。
$schema = Invoke-RestMethod "$base/tasks/loopstage" -Headers $headers -ErrorAction Stop
if (-not $schema.fields.maxRuns) { throw '请升级被控端' }
$found = Invoke-RestMethod "$base/scripts?map=MonkeyMeadow&difficulty=Easy&taskKey=loopstage" -Headers $headers
$found.scripts | Format-Table scriptId, name, mode, hero
$id = Read-Host '输入上表中的脚本 ID'
if ($id -notin $found.scripts.scriptId) { throw '脚本 ID 不在当前页' }
$options = @{scriptId=$id; runMode='Standard'; maxRuns=1}
$check = Invoke-RestMethod "$base/tasks/loopstage/validate" -Headers $headers -Method Post -ContentType 'application/json' -Body ($options | ConvertTo-Json) -ErrorAction Stop
$check.warnings
if (-not $check.valid -or (Read-Host '可能覆盖存档，输入 YES 启动') -ne 'YES') { return }
$op = Start-RobotAction run_auto_task @{taskKey='loopstage'; options=$options}
$url = "$base/operations/$($op.operationId)"
Invoke-RestMethod $url -Headers $headers
# 需要中断时执行以下命令，然后轮询 $url 确认终态。
# Invoke-RestMethod "$url/cancel" -Headers $headers -Method Post
```

### 双金收集单轮队列

在运行 BetterBTD 的本机用 PowerShell 7.2 或更高版本执行。启用本机机器人监听和脚本经验学习，保持游戏在主页或单人结算页。每轮使用新的输出目录。以下命令只预检并生成 `queue.csv`。

```powershell
$queue = @{
    Library = '.\BetterBTD\bin\Debug\net10.0-windows10.0.22621.0\win-x64\User\MyScripts'
    OutputDirectory = Join-Path $env:LOCALAPPDATA ('BetterBTD\Queues\' + (Get-Date -Format yyyyMMdd-HHmmss))
    Token = Read-Host '本机机器人口令' -AsSecureString
}
.\tools\run-double-cash.ps1 @queue
```

核对清单并确认允许覆盖地图存档后，执行 `.\tools\run-double-cash.ps1 @queue -Run`。工具只读取 `collection/double-cash/` 下的 13 个绑定，逐个运行循环刷关。每图目标一胜，检测到败局或超出 40 分钟就请求取消。确认操作已结束并回到主页后才继续。无法确认主页、监听中断或手动取消时停止队列。可在输出目录创建 `STOP` 文件请求停止。

`events.jsonl` 记录运行过程，`results.csv` 记录每图的结果、最近观测回合、操作 ID 和消息。经验由执行器按现有学习设置保存。定时运行可在同一 Windows 账号下使用 `$queue.Token | ConvertFrom-SecureString | Set-Content (Join-Path $queue.OutputDirectory 'robot.dpapi') -NoNewline`，用 `-UseSavedToken` 替代 `-Token`。正式运行读取后即移除该文件，重启监听后需要重新准备口令。

## 基本规则

- 默认监听地址：`http://127.0.0.1:18766/`
- 支持本机调用和显式配置的局域网调用。
- 请求和响应均使用 JSON。
- HTTP 层只校验访问令牌，不处理群聊 ID、用户 ID 等机器人侧权限。
- 动作请求不排队。
- 当前正在执行任意动作时，新动作会立即返回 `Busy`。
- 当前 UI 有高优先级自动处理规则需要执行时，机器人派发动作会立即返回 `UiAutomationRequired`。
- 当前游戏状态不满足动作要求时，动作会立即返回 `InvalidGameState`。
- 具体动作完成后，接口返回统一的结果 envelope。

## 路由

### 查询当前状态

```http
GET /api/robot-task/status
```

返回机器人任务运行状态、监听地址、当前操作、最后一次操作结果和最近一次游戏 UI 状态摘要。

游戏状态摘要的 `sourceFrameSequence` 和 `capturedAt` 标识源帧。`visionStatus`、`pageId`、`popupId` 分别表示 AutoVision 识别状态、背景页和当前弹窗；弹窗覆盖战场时也会同时返回背景页 ID。没有观测时这四个新增字段为空。`uiState` 表示 BetterBTD 对当前观测的导航分类。`confidence` 保留原数值语义，未知状态为 0，已分类状态为 1。`sourceFrameSequence` 是应用的帧发布序号，`capturedAt` 为对应画面的采集时间。

### 查询动作列表

```http
GET /api/robot-task/actions
```

返回当前已注册动作的元数据，包括动作 key、显示名、参数定义、允许状态和超时时间。

### 执行动作

```http
POST /api/robot-task/actions/{actionKey}/execute
Content-Type: application/json
```

`actionKey` 必须是已注册动作 key。动作请求不会排队；如果当前不能执行，会立即返回拒绝结果。

### 查询当前操作

```http
GET /api/robot-task/operations/current
```

如果当前没有执行中的操作，返回 `null`。

### 查询最后一次操作

```http
GET /api/robot-task/operations/last
```

如果尚未执行过操作，返回 `null`。

## 兼容保留的占位动作

### 创建多人房间

```text
actionKey: create_multiplayer_room
```

输入参数：

```json
{
  "map": "MonkeyMeadow",
  "difficulty": "Easy",
  "mode": "Standard"
}
```

预期成功结果：

```json
{
  "roomCode": "ABCDXY"
}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 加入多人房间

```text
actionKey: join_multiplayer_room
```

输入参数：

```json
{
  "roomCode": "ABCDXY"
}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 选择英雄

```text
actionKey: select_hero
```

输入参数：

```json
{
  "hero": "Quincy"
}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 开始挑战

```text
actionKey: start_challenge
```

输入参数：

```json
{}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 打钱

```text
actionKey: send_money
```

输入参数：

```json
{
  "player": "p2"
}
```

`player` 可取值：

```text
p1
p2
p3
p4
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 关闭自动开始

```text
actionKey: disable_auto_start
```

输入参数：

```json
{}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

### 开始下一回合

```text
actionKey: start_next_round
```

输入参数：

```json
{}
```

当前执行逻辑尚未实现，会返回 `NotImplemented`。

## 执行动作请求格式

```json
{
  "requestId": "msg-001",
  "parameters": {
    "map": "MonkeyMeadow",
    "difficulty": "Easy",
    "mode": "Standard"
  }
}
```

字段说明：

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `requestId` | string | 否 | 调用方自定义请求 ID。服务端会原样带回，便于机器人侧关联消息。 |
| `parameters` | object | 否 | 动作参数。无参数动作可传 `{}` 或省略。 |

## 统一响应格式

所有动作执行接口返回同一类 envelope：

```json
{
  "requestId": "msg-001",
  "operationId": "robot-20260607123456-000001",
  "action": "create_multiplayer_room",
  "accepted": true,
  "status": "Failed",
  "code": "NotImplemented",
  "message": "Action 'create_multiplayer_room' is registered but its execution logic is not implemented yet.",
  "data": {},
  "state": {
    "capturedAt": "2026-06-07T08:00:00Z",
    "uiState": "Unknown",
    "confidence": 0,
    "summary": "No game UI state has been captured yet."
  }
}
```

字段说明：

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `requestId` | string | 请求中的 `requestId`，如果请求未提供则为空字符串。 |
| `operationId` | string | 服务端生成的操作 ID。拒绝请求也会生成。 |
| `action` | string | 动作 key。 |
| `accepted` | bool | 是否通过派发前检查并进入动作执行阶段。 |
| `status` | string | 操作状态。 |
| `code` | string | 结果码或错误码。 |
| `message` | string | 面向调用方的结果说明。 |
| `data` | object | 动作自定义结果数据，例如创建房间返回 `roomCode`。 |
| `state` | object | 当前或最近一次游戏 UI 状态摘要。 |

## 状态值

### `status`

```text
Rejected
Running
Completed
Failed
Cancelled
TimedOut
```

### `code`

```text
Ok
Busy
InvalidAction
InvalidParameter
InvalidGameState
UiAutomationRequired
NotImplemented
TaskNotRunning
Failed
Cancelled
TimedOut
```

含义：

| code | 含义 |
| --- | --- |
| `Ok` | 成功。 |
| `Busy` | 当前已有动作执行中，动作不排队，直接拒绝。 |
| `InvalidAction` | 未注册的动作 key。 |
| `InvalidParameter` | 参数缺失、为空或枚举值不合法。 |
| `InvalidGameState` | 当前游戏 UI 状态不满足动作要求。 |
| `UiAutomationRequired` | 当前 UI 命中了高优先级自动处理规则，机器人动作被拒绝。 |
| `NotImplemented` | 动作已注册，但具体执行逻辑尚未实现。 |
| `TaskNotRunning` | 机器人控制任务尚未启动。 |
| `Failed` | 动作执行失败。 |
| `Cancelled` | 动作被取消。 |
| `TimedOut` | 动作执行超时。 |

## HTTP 状态码

| 场景 | HTTP 状态码 |
| --- | --- |
| 动作被接受并完成处理 | `200 OK` |
| 参数错误 | `400 Bad Request` |
| 动作不存在 | `404 Not Found` |
| busy、状态不匹配、UI 自动动作抢占 | `409 Conflict` |
| 机器人任务未运行 | `503 Service Unavailable` |
| 未处理异常 | `500 Internal Server Error` |

注意：动作通过派发检查后，即使具体执行结果是 `Failed` 或 `NotImplemented`，HTTP 状态码仍可能是 `200 OK`。业务结果应以响应体中的 `accepted`、`status`、`code` 为准。

## 示例

### 查询动作列表

```http
GET http://127.0.0.1:18766/api/robot-task/actions
```

示例响应：

```json
{
  "actions": [
    {
      "key": "create_multiplayer_room",
      "displayName": "Create multiplayer room",
      "description": "Create a multiplayer room and return the room code.",
      "parameters": [
        {
          "key": "map",
          "displayName": "Map",
          "type": "Enum",
          "isRequired": true,
          "allowedValues": ["MonkeyMeadow", "TreeStump"]
        }
      ],
      "allowedUiStates": [],
      "timeoutMs": 30000
    }
  ]
}
```

`allowedValues` 会根据项目内枚举输出，实际返回列表会比示例更完整。

### 创建多人房间

```http
POST http://127.0.0.1:18766/api/robot-task/actions/create_multiplayer_room/execute
Content-Type: application/json
```

```json
{
  "requestId": "msg-create-room-001",
  "parameters": {
    "map": "MonkeyMeadow",
    "difficulty": "Easy",
    "mode": "Standard"
  }
}
```

当前占位响应：

```json
{
  "requestId": "msg-create-room-001",
  "operationId": "robot-20260607123456-000001",
  "action": "create_multiplayer_room",
  "accepted": true,
  "status": "Failed",
  "code": "NotImplemented",
  "message": "Action 'create_multiplayer_room' is registered but its execution logic is not implemented yet.",
  "data": {},
  "state": {
    "uiState": "Unknown",
    "confidence": 0,
    "summary": "No game UI state has been captured yet."
  }
}
```

后续实现完成后，成功响应中的 `data` 应包含：

```json
{
  "roomCode": "ABCDXY"
}
```

### busy 拒绝

```json
{
  "requestId": "msg-002",
  "operationId": "robot-20260607123457-000002",
  "action": "send_money",
  "accepted": false,
  "status": "Rejected",
  "code": "Busy",
  "message": "Robot task is busy and does not queue action requests.",
  "data": {},
  "state": {
    "uiState": "InLevel",
    "confidence": 1,
    "summary": "Test state."
  }
}
```

### 参数错误

```json
{
  "requestId": "msg-003",
  "operationId": "robot-20260607123458-000003",
  "action": "send_money",
  "accepted": false,
  "status": "Rejected",
  "code": "InvalidParameter",
  "message": "Required parameter 'player' is missing or empty.",
  "data": {},
  "state": {
    "uiState": "InLevel",
    "confidence": 1,
    "summary": "..."
  }
}
```

## 状态查询响应

```json
{
  "isRunning": true,
  "runState": "Listening",
  "listeningUrl": "http://127.0.0.1:18766/",
  "currentOperation": null,
  "lastResult": {
    "operationId": "robot-20260607123456-000001",
    "action": "create_multiplayer_room",
    "accepted": true,
    "status": "Failed",
    "code": "NotImplemented",
    "message": "Action 'create_multiplayer_room' is registered but its execution logic is not implemented yet.",
    "data": {}
  },
  "gameState": {
    "uiState": "Unknown",
    "confidence": 0,
    "summary": "No game UI state has been captured yet."
  },
  "lastUpdatedAt": "2026-06-07T08:00:00Z"
}
```

`runState` 可取值：

```text
Stopped
Starting
Listening
BusyWithUiAutomation
BusyWithRobotAction
Stopping
```

## 后续扩展点

### 实现具体机器人动作

为对应 action 实现 `IRobotGameAction`：

- `CheckAsync`：检查参数和当前 UI 状态。
- `ExecuteAsync`：执行具体游戏操作。
- 返回 `RobotActionResult.Completed(...)` 或 `RobotActionResult.Failed(...)`。

### 实现高优先级 UI 自动动作

实现 `IRobotUiAutomationRule`：

- `CanHandle(GameUiSnapshot snapshot)` 判断当前 UI 是否需要优先处理。
- `ExecuteAsync(...)` 执行具体点击或输入。
- 规则按 `Priority` 从高到低匹配。

当某个规则匹配当前 UI 时，普通机器人动作会被拒绝，不会排队等待。

返回 [开发者文档](README.md) · [自动任务架构](reference/auto-task-architecture.md)

### 本机异常推送

GET /api/robot-task/events 沿用 Bearer 校验和 Origin 限制，仅接受本机请求。响应 text/event-stream，连接时检查最近结果和当前状态，之后由 StatusChanged 推送。每 5 秒空闲发送注释心跳。示例 `data: {"kind":"Failed","at":1797733142378}`，at 是发出时的 Unix 毫秒，kind 为 Failed、TimedOut（包括脚本）、capture（无新鲜帧）、reconnect（重连或重新加入）。同一操作或连续异常状态仅报一次。每连接保留最近 16 条待发送消息，断线不回放，重连可能收到相同状态。客户端应重新读取 status、game 和自己的操作，继续轮询核实，不得据推送重放动作。
