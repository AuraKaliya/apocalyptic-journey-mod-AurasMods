# 原生同角色多形态共享皮肤：调研与方案草案

日期：2026-09-22。状态：方案已获准实施。本文保留调研时的源码证据；当前实现合同见 [AuraSkinShared README](../../AuraSkinShared/README.md)。

目标是让同一角色的不同常规 CareerId 共享可选外观：每个形态能穿用其它常规形态的原生外观，也能选用组内适用的 MOD 皮肤。角色归组采用明确的硬编码表。显示外观的选择必须保持实际职业 ID、技能、数值和变身规则的身份独立。

**已确认的行为**

用户确认：“各形态独立记住皮肤”；“对奈奈、厄米娅这样的战斗变身，变身后的皮肤不做处理”。

- 角色组只决定候选皮肤的共享范围。当前选择仍按实际 CareerId 独立保存，不设置组级默认，不自动同步整组，也不把“应用到全部形态”列为本轮必需功能。
- 战斗临时变身沿用宿主原生外观，不继承变身前所选皮肤，不新增变身后的皮肤配置。本轮将 `career_4` 灾厄化身、`career_13` 混沌天使变身态排除在新增共享候选及配置目标之外。
- 变身时释放原形态的实例外观绑定，由原生变身加载接管；变回后重新应用原 CareerId 已保存的选择。两个过程都不改写该持久选择。
- 不能只在 UI 隐藏变身态。显示解析、实例缓存、联机接收及资源加载都应尊重这个边界，避免共用头像路径或遗留重定向让皮肤效果渗入变身态。

**证据范围**

- 仓库当前源码、皮肤包清单和共享程序集消费者清单。
- v1.1.25405741 反编译快照。已核对仓库 `Managed/Witch.dll`、`Witch.Core.dll`、`AllScripts.dll` 的 SHA-256，均与该版本的 `managed.manifest.json` 一致。
- `D:/MNRS/Assets/DataConfigs/Data/Career/career.bytes` 与对应 Text 表。两张表的 SHA-256 与该版本 `official-roles.json` 记录一致；包含 18 个职业条目。资源导出来源见该版本 `asset-export-report.json`。
- 读取相应的原生动画目录、帧文件和配置。未启动游戏验证本次提出的行为；源码推导的限制与真实游戏复现分开记录。
- 执行 `tools/Test-AuraSkinShared.ps1`：36 项断言通过。这是现有注册、选择、路径约束和协议行为的基线，不证明新功能或 Unity 显示正确。

来源：[版本记录](../../artifacts/game-reference/1.1.25405741/managed.manifest.json)、[角色清单](../../artifacts/game-reference/1.1.25405741/official-roles.json)、[资源导出记录](../../artifacts/game-reference/1.1.25405741/asset-export-report.json)。

**本轮的原生角色分组范围**

| 分组 | CareerId | 当前名称／形态 | 处理范围 |
| --- | --- | --- | --- |
| 阿米莉娅 | `career_1`、`career_17` | 原初魔女、闪耀偶像 | 明确归为一组 |
| 卡洛琳 | `career_5`、`career_11` | 猎杀魔女、启明天使 | 明确归为一组 |
| 可可 | `career_7`、`career_10` | 见习天使、权天使 | 明确归为一组 |
| 厄米娅 | `career_6`、`career_12`、`career_18` | 混沌魔女、混沌天使、极限突破 | 三个常规形态同组，各自保存选择；排除 `career_13` 战斗变身态 |
| 奈奈 | `career_2` | 见习魔女 | 保持单角色皮肤能力；`career_4` 灾厄化身不纳入共享 |

`career_3` 阿黛拉、`career_8` 薇薇安、`career_9` 失心躯壳、`career_14` 赛琳妮、`career_15` 露、`career_16` 墨丝汀，本轮未发现应按同名归并的其它职业条目，保持独立。

这里有三个不能通过名字或共用图片推断的边界：

1. `career_12` 与 `career_13` 的名称及五个现有静态皮肤字段相同，动画根却分别为 `AnimationLib/异色厄米娅`、`AnimationLib/异色厄米娅变身`。它们是不同运行时形态。根据已确认的变身边界，本轮只把 `career_12` 纳入皮肤组，不能把 `career_13` 归一化成它或让它继承其皮肤。
2. 奈奈的技能表调用 `ChangeCareer(DataId.career_4)`，灾厄形态及相关脚本又切回 `career_2`；厄米娅技能调用 `ChangeCareer(DataId.career_13)`，相关脚本切回 `career_12`。这些是运行中的形态变化，不应被换皮逻辑替代。
3. 不同角色会共用 DollIcon、Dialogue 等资源。例如多个角色共用原初魔女的 DollIcon。资源路径相同也不能成为角色归组依据。

**现有系统怎样工作，以及限制在哪里**

目前职责划分基本合适：AuraToolsExp 管理皮肤产品入口、内置包、设置和联机命令；AuraSkinShared 管理注册、资源选择、显示 Hook；AuraSharedCore 管理包安装、存储、租约和通用身份。共享源码编入同一 `Aura.Shared` 程序集，不应把角色分组做进通用 Core 或全局 ID 规范化函数。

| 表面 | 当前行为 | 对本需求的影响 |
| --- | --- | --- |
| 包格式 | `character.json` 和 `skin.json` 绑定一个 `targetCareerId` | 不能声明角色组或原生形态来源 |
| 资源身份 | `ownerModId:targetCareerId:skinId` | 皮肤身份与目标形态绑定，必须与新的适用关系解耦 |
| 候选解析 | `ByCareer` 精确按 ID 建索引，解析还检查目标 ID 相等 | 只改 UI 列表仍然无法选择其它形态皮肤 |
| 当前选择 | `selections.json` 按 CareerId 保存 | 可以保留“形态独立记忆”，不必为了共享候选强制合并设置 |
| 资产表达 | 五个图片字段与一个动画目录，均解析为包内文件 | 不能直接表达游戏内置资源路径 |
| 动画应用 | 持久写入全局 `ResourceLoader.RedirectPath`，缓存按 CareerId | 多人同职业不同皮肤及跨形态借用存在共享状态冲突 |
| 工具页面 | 从候选皮肤的 `TargetCareerId` 派生角色列表 | 没有额外皮肤包的原生形态不会自动成为管理入口 |
| 联机 | 按 PlayerId 收取快照，但带有单一 CareerId、皮肤身份和哈希 | 新解析需区分“玩家当前职业”和“所选外观来源” |

当前的“语义分组”是相同职业和相同 skinId 的多提供者候选组，不能直接作为“同一角色的多种形态组”。

现有内置包只有三项：阿米莉娅夏日清凉、乌娜夏日清凉、哥伦比娅还原配色。阿米莉娅的夏日包只声明 CareerImage、Character 和 Animation；未声明的头像等字段目前保留目标职业原生资源。这类不完整套件跨形态共享时，也需要明确继承规则。

第三方包现有公共入口是 `AuraSkinRuntime.RegisterPackage`。当前 AuraTools 的 `SharedResources` 自动发现实现主要处理音频／CG，没有皮肤注册调用，不能把“第三方皮肤组自动发现”写成已有能力。后续若需要纯声明接入，应扩展明确的发现合同。

源码：[模型](../../AuraSkinShared/Models/SkinManifest.cs)、[注册表](../../AuraSkinShared/Services/SkinRegistry.cs)、[包安装](../../AuraSkinShared/Services/SkinPackageInstaller.cs)、[资源路径](../../AuraSkinShared/Infrastructure/SkinPaths.cs)、[选择存储](../../AuraSkinShared/Services/SkinSelectionStore.cs)、[工具适配](../../AuraToolsExp-Dev/Features/Skin/AuraToolsSkinRuntime.cs)、[发现服务](../../AuraToolsExp-Dev/Features/SharedResources/AuraToolsSharedResourceDiscoveryRuntime.cs)。

**动画是需要一起解决的边界**

从当前源码可以确定，选择解析虽然接受 `instanceId`，`AppliedAnimationSkin` 和全局重定向却仅区分职业／资源路径。A 玩家和 B 玩家使用相同职业、不同动画时，最后写入的路径无法同时表达两人的选择；已载入帧、之后重建的帧和稍后加载的动画配置还可能来自不同选择。此结论是数据结构和调用链证据，尚未做本轮游戏内复现。

匹配的宿主快照显示：

- 大厅 `AnimatorRole.Init` 读取所给职业的 Animation，并加载 Idle 帧及其 config。
- 地图 `MapRole.Init`、场景 `SceneRole.Init` 有各自的加载实现，不能仅覆盖基类入口。
- 战斗 `StatusManager.InitAnimator` 按玩家对象的 `AnimationLocation` 枚举状态加载帧；`IRole.TryGetAnimationConfig` 又按该位置加载并缓存配置。
- `FightPlayer` 和 `OtherPlayer` 从真实职业 ID 读取 Animation。因此也要覆盖战斗本地玩家、远端玩家、变身时让出外观控制和变回后的重新绑定。
- 原生 `ModHookContext` 只有 Target 和 Arguments，`Modifiable` 省略 ReturnValue，After 只在成功返回时触发。普通 After Hook 不能替换 AnimationLocation 返回值；Before 临时改全局、After 恢复也不能保证异常路径清理。不能把这两种做法当作已证实的完整接入方案。

建议先确定统一的“按实例解析实际外观”合同。实现时需验证具有返回值／异常清理能力的宿主适配，或完整控制实例的帧与配置绑定；普通现有 Hook 不足以证明可行。具体接入机制应以最小原型和真实游戏验证决定，避免在讨论稿中承诺只增加一处 Hook 即可。

外观加载应将一套动画的帧、config、方向、偏移与大小作为整体。选中原生外观时直接引用游戏资源，不必把原生图片与动画重新导出成 MOD 文件。

资产存在状态也不同：厄米娅 `career_12` 有 Special，`career_6`／`career_18` 没有。即使排除变身态，常规形态之间借用外观仍须明确缺少动作时用所选外观的 Idle、原形态动作还是专用映射，不能默认所有形态状态齐全。调研发现的 `career_13` Special 和灾厄化身缺少 Hit／Defend 属于宿主原生变身表现，本轮不替它们补齐或覆盖。

源码：[运行时](../../AuraSkinShared/Mechanics/SkinRuntime.cs)、[全局重定向](../../AuraSkinShared/GameApi/ResourceRedirectApi.cs)、[Hook](../../AuraSkinShared/Hooks/SkinRuntimeHooks.cs)。宿主证据位于 `开发参考资料/反编译文件夹v1.1.25405741` 的 `Witch/AnimatorRole.cs`、`Witch/StatusManager.cs`、`Witch/FightPlayer.cs`、`Witch/OtherPlayer.cs`、`Witch/Witch/MapRole.cs`、`Witch/Witch/SceneRole.cs`、`Witch.Core/IRole.cs` 与 `Witch.Core/Modifiable.cs`。

**推荐的框架方向**

保留包安装与存储，重整皮肤领域的三项概念。下面的名称是讨论用概念，不是已发布 API。

| 概念 | 所负责的事实 | 推荐归属 |
| --- | --- | --- |
| CharacterGroup | 哪些精确职业 ID 可以共享皮肤；组有稳定身份及声明者 | AuraSkinShared 提供通用注册和冲突校验；AuraTools 提供原生硬编码清单 |
| AppearanceDefinition | 一套外观的稳定身份、适用组／形态、资源来源及继承策略 | AuraSkinShared；资源仍保留实际提供 MOD 的身份 |
| ResolvedAppearance | 某个玩家实例、实际职业及当前选择最终使用的图片、各状态帧和配置 | AuraSkinShared 的统一解析器，由 UI／动画／CG／录制读取 |

解析关系为：实际 CareerId → 适用边界检查 → 明确注册的角色组 → 可选外观 → 该 CareerId／玩家实例的当前选择 → 最终显示资源。战斗临时变身态在适用边界处交回宿主原生显示。实际 CareerId 始终保留，角色组不作为持久选择键。

外观来源至少有两类：

- **原生形态外观**：引用一个来源 CareerId 的原生视觉字段。由游戏数据目录就绪后的当前声明解析，不读取该来源形态“当前选择的皮肤”，避免 A 借 B、B 又借 A 的递归或污染。
- **MOD 皮肤外观**：继续使用已安装包内的文件；可明确声明基础外观及只覆盖的字段。旧 v2 包进入同一个内部模型，不建立第二套旧运行时。

原生角色的具体 ID 只在一份内置注册表中硬编码，运行时不按中文名、前后缀或资源相似度猜测。其它 MOD 默认保持单角色；作者通过公共声明／注册明确提供自己的组。角色组 ID 和皮肤提供者均保留命名空间，撞名不自动合并，冲突不按加载先后悄悄覆盖。外部扩展若要加入已有组，应走明确的扩展合同，不能抢占原组声明。

旧皮肤的 owner-qualified ID 可以保留为稳定资源身份，用单独的适用关系让它出现在组内其它形态的候选列表。因此这次不必仅为共享候选就改写所有磁盘路径或重装同一份资源。原生外观则使用单独、稳定的标识。

“恢复默认”应表示当前真实形态的原生外观；“使用原初魔女外观”应是明确的外观选项。两者在 `career_17` 上意义不同。

**已确认的体验与其余范围建议**

1. **共享候选，独立保存选择，已确认。** `career_1` 可以使用偶像外观，`career_17` 同时使用夏日皮肤；选择、恢复默认及旧设置保留都以实际形态为单位。切换一个形态的皮肤不会修改同组其它形态。
2. **变身后不处理皮肤，已确认。** 例如 `career_12` 选择混沌魔女外观，变成 `career_13` 后显示原生变身态；回到 `career_12` 后恢复保存的混沌魔女外观。奈奈与灾厄化身同理。无需设计皮肤套件内部的变身资源映射。
3. **套件的视觉范围。** 本轮采用现有五个图片槽和完整动画配置。Dialogue、表情、语音、技能图标及特效是另外的资源边界；当前皮肤模型尚未覆盖。若“整套”包含它们，应在实施前列入合同。仅有部分素材的 MOD 皮肤应清楚声明剩余字段继承来源。
4. **外观与原生解锁。** 本轮允许选择已声明组内的外观，保持纯外观功能。职业选择页原生 `IsLocked` 和玩法解锁不受改变。

前两项按用户回复确定，第三、四项按本轮范围落实。

**这次切换需要覆盖的消费者与保留数据**

- 选择页皮肤抽屉和工具管理页：按角色组组织入口，显示具体形态与来源；原生外观预览不再一律转成文件 `Raw:` 路径。
- 静态头像、立绘、玩偶、选择图与大厅／地图／场景／战斗动画：都读取同一个解析结果，模块停用、恢复默认、场景重建和池复用后恢复正确原生外观；战斗变身时清除前一形态的实例绑定并交回宿主，变回后读取原形态选择。
- 既有 MOD 包及暂时缺失的 MOD 选择：保留 owner 与资源身份。旧单形态包只有进入显式组才扩大适用范围，未声明组的第三方 MOD 维持原合同。
- 联机快照：同时保留玩家实例、真实 CareerId 和独立外观引用；检查适用关系、原生资源版本／包内容身份。收到默认选择必须表达该玩家的默认外观，不能误继承本机对相同职业的选择。资源缺失应可诊断并恢复，不能静默改存储选择。
- CG：当前团队快照使用所选 QualifiedSkinId 作为 RoleVariantId，图像解析读取 SkinDefinition 的 Character／CareerImage。增加原生外观后需要接入新的来源解析。
- 回放：当前生产实现是 v17，录制实际动画帧名、IRole 动画配置和 AnimationLocation 路径。新系统必须让记录的资源路径与实际绑定帧一致。共享层的 scoped selection API 仍存在，但不能用旧文档里的 v11 接入描述代替当前录制链证据。
- 配置与预设：皮肤候选开关既有工具配置，也有按 Role 存储的共享 override；换皮本身还在独立的 shared selections 文件中。已确定保留按 CareerId 独立选择，不迁移成组级选择。若调整候选开关的作用域，仍须一并处理旧 override 与预设，不覆盖同组其它形态的已存选择。
- 包 schema、作者文档、公共 API／协议兼容基线及测试：新格式和旧支持格式转换进入同一模型，明确旧读取器的支持范围；避免两个注册器或两个动画写入路径长期并存。

具体关联：[CG 团队快照](../../AuraToolsExp-Dev/Features/Cg/AuraToolsCgTeamSnapshotService.cs)、[CG 资源解析](../../AuraToolsExp-Dev/Features/Cg/AuraToolsCgSceneAssetResolver.cs)、[v17 录制](../../AuraToolsExp-Dev/Features/MatchRecords/ReplayV17/Recording/ReplayFactCaptureV17.cs)、[共享临时选择](../../AuraSkinShared/Services/SkinScopedSelectionStore.cs)、[皮肤配置](../../AuraToolsExp-Dev/Config/AuraToolsSkinSettings.cs)、[预设编解码](../../AuraToolsExp-Dev/Features/PresetLibrary/AuraToolConfigCodecs.cs)。

**后续实现验收范围**

- 四组常规形态之间全部方向可选；同组形态独立选择、保存与恢复默认；独立角色、外部 MOD 同名不串组、后加载及移除资源；`career_4`／`career_13` 不进入新增共享候选或皮肤配置目标。
- 不同玩家同时使用相同职业、不同外观；两个形态互借原生外观；默认与自定义并存；远端资源暂缺及重载。
- 不改变职业、技能和数值；奈奈／厄米娅变身后使用原生外观、变回后恢复原 CareerId 的皮肤，持久选择不发生写入；同组其它形态的设置不受影响；常规形态缺失动作状态的确定行为；图片与配置来自相同来源。
- 大厅、地图、场景、战斗、状态页、CG 和回放一致；切换、禁用、退出、重开及实例复用后的释放与恢复。
- 旧选择、候选开关、包身份与预设按约定保留；没有保留旧的永久全局动画写入器与新解析器并行竞争。
- 自动化从 `Test-AuraSkinShared.ps1`、`Test-AuraToolsExp.ps1` 开始；公共 API 改变再加共享兼容、相关网络与消费者检查。发布时只运行一次主产品构建／发布事务。Unity／游戏内验收单独记录。

当前没有必要重写 AuraSharedCore 包引擎、重构无关 MOD 或运行训练／原型归档维护。方案讨论的重点是皮肤领域身份、原生来源和实例显示这三处边界。
