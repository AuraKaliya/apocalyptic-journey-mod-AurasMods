# AuraToolsExp 基础工具模块

本文记录妙妙方案库、MOD 健康检查、大厅状态面板和冒险历程的生产边界。

## 妙妙方案库

- 稳定 ID：`system.preset-library`，文件格式 `AuraTools.Preset`，当前 Schema 1。
- 20 个可持久化模块各自提供显式 Codec；Codec 声明导出面、排除面、风险和依赖，不通过反射猜测配置归属。
- 只导出设置和资源引用，不复制音频、图片、模型、日志、训练样本或数据库。
- 应用前执行文档版本、模块版本、只读配置和内容引用预检；未知的新模块警告后忽略。
- 自定义开局只接受游戏当前已注册的角色、卡牌和遗物。未注册引用警告后忽略；技能类和隐藏卡牌继续采用自定义开局既有排除规则。锁定内容和未启用卡包只要仍在游戏注册表中即可使用。
- 卡牌和遗物只在通过原生“世界推演”入口绑定了 `Witch:world-simulation` 运行身份时应用。`NormalMapManager` 只是宿主实现，不能作为模式身份；任何未声明身份或由其他 MOD 激活的自定义模式均失败关闭。旧版在非世界推演中写入的 AuraTools 遗物标记会按记录的精确 ID 单向清理。
- 应用按 Codec 顺序执行，变更总线在事务期间批处理；失败时逆序恢复已触碰模块。每次应用先在 `PresetLibrary/Backups` 写入回滚方案。

## MOD 健康检查

- 稳定 ID：`system.mod-health`。
- 只检查游戏主体会读取的契约：一级 MOD 目录、`ModConfig.json`、依赖、`Configuration.json`、`Scripts/Entry.dll`、游戏识别的 `Data`/`Text` CSV 和显式资源引用。
- 通过当前游戏 `loadedModDirectories` 判断启用但加载失败；反射入口不可用时明确降级，不把所有 MOD 误报为失败。
- DLL 仅在“启用但游戏未加载”时复现 `Assembly.LoadFrom(...).GetTypes()`，用于识别当前游戏 API 下的类型加载失败；不会执行初始化方法，也不提供自动修复。
- 报告只保存 MOD 标识、相对路径、异常类型和诊断信息，不导出绝对本机路径。

## 大厅状态面板

- 稳定 ID：`multiplayer.lobby-status`。
- 复用游戏原生 `LobbyInfo.PlayerInfo`、`GameEntryUI.Ready` 和现有 MOD 同步快照，显示玩家、角色同步、准备状态、游戏版本和相对房主的 MOD 差异。
- 面板提供现有 MOD 配置同步入口，但不建立第二套同步协议。
- MOD 健康摘要只显示本机结果；完整报告、文件路径和诊断内容不通过大厅网络广播。
- 准备大厅只放置一个“大厅状态”停靠按钮。MOD 配置在该面板内展开；DPT 使用独立悬浮按钮，详情/历史窗口的遮罩与内容面板是兄弟节点，点击内容不会冒泡到关闭遮罩。

## 冒险历程

- 稳定 ID：`records.adventure-archive`，默认关闭采集。
- 与 DPT/战斗回放共用 `MatchRecords.sqlite3` 物理数据库，但只拥有 `adventure_archives`、`adventure_archive_events` 和 `adventure_archive_snapshots` 三张表；当前冒险历程 Schema 为 4。
- 本地档案按存档身份与玩家视角续接，通过 `network_adventure_id` 关联 `battle_records`；Legacy 记录仍使用原档案 ID 关联，不猜测网络身份，不复制或修改回放数据。删除档案不会删除战斗记录。
- 原生 `GameApp.ContinueGame` 的切场回调绑定当前角色、设置 `IsStarted` 并调用 `RoleTable.Listen` 后才建立记录；准备阶段的 `InitRoleTable` 和可能提前返回的 `GameEntryUI.StartGame` 不建立档案。续档沿用同一记录。
- 返回主菜单、切换存档、离开房间和退出游戏冻结计时并暂存；`SaveInfo.Delete` 成功后只将对应旧存档档案标为“丢弃”。正常结算由 `GameExitUI.Start` 或 `SlotSettlementUI.Start` 收尾，重复结算和过期回调不再修改终态记录。
- 时长是单调时钟累计的游玩毫秒数，包含暂停菜单、思考和设置时间，排除主菜单及离线间隔，不受 `Time.timeScale` 或系统改时影响。每 10 秒写检查点，正常离开即时保存；崩溃后只恢复已提交时间，并标记为“已记录”部分时长。
- 地图前进、事件与选择、商店、奖励、战斗开始/结束和冒险结束生成结构化时间线。异步快照和事件按钮回调绑定会话代次；续档事件采用独立发生身份，避免重置计数后吞掉新事件。
- 快照同时保存稳定内容 ID、所有者、当时的本地化名称、所在区域、数量、金币、理智、层数与地图节点。界面按快照差异生成卡牌、遗物、祝福和金币变化。
- Schema 1 的旧数组先转换为结构化快照，再与 Schema 2/3 一起单向迁移到 Schema 4。旧未收尾记录标为“历史记录未完整结束”，时长未知，保留最后观测时间、全部事件、快照和战斗关联；有明确存档身份与删除证据时才补丢弃。不会将迁移时刻伪装为真实结束时间，也不会按相近时间强行合并准备记录。
- 一级模块状态使用缓存计数，不在工具箱渲染路径查询数据库。

## 验证

- `AuraToolsExp-Dev.Tests` 覆盖模块清单、配置事件批处理，以及冒险档案的时间线、快照、`AdventureId` 关联和独立删除。
- `tools/Test-AuraToolsExp.ps1` 审计 20 个模块 Codec、敏感字段排除、事务回滚、模块设置页和图标清单。
- Unity UI Preview 使用与生产一致的模块目录和图标资源，并单独覆盖记录、联机、智能战斗和系统分类。
