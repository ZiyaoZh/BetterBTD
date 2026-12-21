# 托管脚本库设计

“我的脚本”不是任意目录浏览器，而是由应用维护的脚本资产库。它为脚本导入、检索、自动任务绑定和订阅包提供稳定数据源。

## 存储结构

默认根目录为 `<安装目录>\User\MyScripts\`：

```text
MyScripts\
├─ library.json
├─ Assets\
└─ Bindings\
   ├─ collection.json
   ├─ goldballoon.json
   ├─ monkeyxp.json
   └─ blackborder.json
```

- `library.json` 保存脚本资产记录和通用绑定。
- `Assets` 保存受管脚本文件。
- `Bindings` 保存需要独立编辑和订阅导入导出的任务绑定。

所有路径由 `UserDataPathHelper` 和 `ManagedScriptLibraryService` 创建。安装目录不可写时，用户数据根目录统一回退到 `%LocalAppData%\BetterBTD\User\`；首次回退会复制原有数据，已有备用目录不会被覆盖。代码不应自行拼接安装目录或 `%LocalAppData%` 来定位脚本库。

## 数据边界

脚本文件只保存可移植内容：

- schema 与格式版本
- 地图、难度、模式、英雄、说明和标签
- 猴子对象快照
- 指令序列

脚本库记录额外保存：

- `ScriptId`
- `DisplayName`
- 来源和受管文件名
- 文件指纹
- 元数据缓存
- 导入与更新时间
- 槽位绑定

显示名、来源和任务绑定不写回脚本文件，以免同一脚本在不同脚本库中失去可移植性。

## 导入

导入流程负责：

1. 读取并验证当前或旧版脚本。
2. 计算文件指纹和稳定的脚本记录。
3. 将文件复制到 `Assets`。
4. 更新 `library.json` 中的元数据缓存。
5. 对旧版包批量转换并报告进度。

重复导入时应优先更新已有记录，避免相同脚本产生重复键或孤立资产。

## 槽位与绑定

`ManagedScriptSlotCatalogService` 根据任务类型生成稳定槽位。典型槽位由以下维度组成：

- 任务类型
- 地图
- 难度
- 模式
- 收集变体或其他任务限定值

绑定保存 `SlotId → ScriptId`，因此一个脚本可被多个槽位复用。删除脚本时需要同步清理或标记失效绑定。

收集、金气球、刷猴子经验和黑框使用专用绑定文件；循环刷关、竞速和奥德赛在任务请求中携带一个或多个脚本 ID。专用文件属于内部持久化格式：收集、金气球、刷猴子经验和黑框分别由对应的绑定窗口 ViewModel 读取脚本库快照，并通过 `ManagedScriptLibraryService.SetTaskBindings` 整批校验和保存，界面不直接编辑 JSON。其中金气球与黑框首次打开采用 `GetTaskBindingSnapshot(..., refreshMetadata: false)` 读取缓存元数据以降低加载压力，黑框窗口进一步按地图难度分类与单图分页懒加载当前页槽位，并支持手动刷新重扫脚本元数据。

刷猴子经验使用 `monkeyxp/<MonkeyTowerType 枚举名>` 作为槽位键，例如 `monkeyxp/MonkeySub`。未绑定时按需生成 `User\MonkeyXp\BuiltIn\<枚举名>.btd`。桌面分身会改用会话临时目录，避免写入共享数据。这些文件会重新生成，自定义脚本请导入脚本库并绑定。海盗猴和潜水艇猴使用水疗温泉，其余使用猴子草甸，均为简单标准、昆西。任务在每次选定目标后检查该脚本的快捷键。

## 订阅包

订阅包同时携带脚本资产和槽位绑定。导入时必须：

- 校验包路径，防止目录穿越。
- 处理脚本 ID 冲突和重复资源。
- 将外部绑定映射到当前脚本库中的实际脚本 ID。
- 在部分失败时给出可定位的错误信息。

## 页面职责

`MyScriptsPageViewModel` 负责筛选、选择和命令状态，收集、金气球与黑框绑定窗口负责暂存用户选择，`ManagedScriptLibraryService` 负责持久化。页面不直接扫描或修改文件结构。

脚本编辑器新建脚本首次保存（以及旧版 `.btd6` 脚本保存）时，只需在应用内输入脚本名称即可直接写入 `Assets` 并登记到 `library.json`，随后原地更新；从脚本库打开文件后保存时，同样原地保存并刷新库中的元数据缓存。另存为外部路径仅导出外部 `.btd` 副本，不会自动成为新的托管脚本，也不改变当前编辑目标；外部脚本仍需显式导入。

## 关键文件

- `BetterBTD/Models/MyScripts/ManagedScriptLibraryModels.cs`
- `BetterBTD/Services/MyScripts/ManagedScriptLibraryService.cs`
- `BetterBTD/Services/MyScripts/ManagedScriptSlotCatalogService.cs`
- `BetterBTD/ViewModels/MyScriptsPageViewModel.cs`
- `BetterBTD/ViewModels/CollectionScriptBindingWindowViewModel.cs`
- `BetterBTD/ViewModels/GoldBalloonScriptBindingWindowViewModel.cs`
- `BetterBTD/ViewModels/BlackBorderScriptBindingWindowViewModel.cs`
- `BetterBTD/ViewModels/TaskScriptBindingSupport.cs`
- `BetterBTD/Views/Pages/MyScriptsPageView.xaml`
- `BetterBTD/Views/Windows/CollectionScriptBindingWindow.xaml`
- `BetterBTD/Views/Windows/GoldBalloonScriptBindingWindow.xaml`
- `BetterBTD/Views/Windows/BlackBorderScriptBindingWindow.xaml`

返回 [开发者文档](../README.md) · [脚本文件格式](../script-file-format.md)

## 经验分享格式

`ScriptExperiencePackageService` 在 ZIP 中使用版本 1 的 `experience/manifest.json`。每个 Entries 项记录同一执行指纹的 ScriptIds、Fingerprint 和 UpdatedUtc，载荷是 `experience/<Fingerprint>.json`，沿用本地 ScriptExperienceData。指纹由 ScriptExperienceStore 根据实际执行流计算，与脚本库的文档去重指纹不同。ID 只用于优先查找和区分跳过原因。仅将本地重新计算的指纹用于定位缓存，写入时保留 UTC 时间。

- 独立 `.btdexp` 只包含经验，匹配整个托管库。没有可用经验时不写文件。
- `.btdpack` 的 `scripts/manifest.json` 保存 Version 和 Scripts 数组，记录 ScriptId 与 DisplayName。脚本按零基序号存为 `scripts/<序号>.btd`。导入前核对清单和文档 ID，按 ID 更新脚本，不携带槽位绑定。
- 三种 `.btdsub` 沿用原清单及绑定格式。联合包和订阅包允许省略经验目录，只对本次导入的脚本匹配经验。无效经验不阻止脚本和绑定导入。
- 经验与联合包脚本各限制 10000 项、单项 8 MiB、每类载荷合计 256 MiB。经验冲突默认保留有效本地缓存，允许整条替换，不合并。共享数据不可写时禁止导入。
