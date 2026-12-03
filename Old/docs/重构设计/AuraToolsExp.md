# AuraToolsExp · 工具入口、状态与拟议模块

清单版本 0.13.0。`AuraToolsBuiltInModules.Create()` 实际注册 26 个入口，含内部服务和暂时停用的功能。资源发现、顶层设置页及底层战斗核心还有独立初始化路径。按操作和数据所有者，建议归入下列 15 个模块。[产品清单](../../src/resource/AuraToolsExp/manifest/ModConfig.json) · [内置模块注册](../../src/AuraToolsExp/Runtime/Modules/AuraToolsBuiltInModules.cs) · [模块 ID](../../src/AuraToolsExp/Runtime/Modules/AuraToolModuleIds.cs) · [启动入口](../../src/AuraToolsExp/Runtime/Entry.cs)

| 注册 ID 前缀 | 当前入口 → 拟议模块 |
| --- | --- |
| gameplay | starter-deck、random-role → U3；custom-cards → U4；card-refresh、feast、safe-box → U5 |
| presentation | skin、card-visual → U6；battle-bgm、card-use-audio、character-voice → U7；skill-cg、card-use-cg、feast-cg、event-cg → U8；pixel-emoji → U9 |
| records | damage-statistics → U10；battle-replay → U11；adventure-archive → U12；battle-capture → U13 |
| multiplayer | mod-sync、lobby-status → U14 |
| system | preset-library → U1；file-logging、mod-health、card-ui-diagnostics → U15 |

### U1　工具箱、模块设置与预设

模块宿主、分类页、开关、配置存储、扩展接口和预设库构成工具入口。[Modules](../../src/AuraToolsExp/Runtime/Modules/) · [预设库](../../src/AuraToolsExp/Runtime/Features/PresetLibrary/)

- **待讨论**　内置模块、外部扩展、内部服务分别能否开关？确定一次预设导入的事务范围、未知模块和个人设置的处理。
- **自动测试**　反复启停、导入含未知模块/坏字段的预设，在中途注入失败。核对配置、订阅数、选择和焦点。
- **日志分析**　按 importId、moduleId、修订号记录读取、校验、应用与回滚，给出首个失败模块。
- **手动验收**　从工具箱调整两项并导出，再导入含失效模块的预设；重开后对照开关、值与失败提示。

### U2　资源发现与提供者管理

加载本体、自带及内容 Mod 的声明，分发到音频、CG、角色等注册表。[发现实现](../../src/AuraToolsExp/Runtime/Features/SharedResources/) · [Terrias 贡献清单](../../src/resource/Terrias/shared/aura.discovery.json)

- **待讨论**　同 ID、不同所有者或不同版本怎样共存？谁可覆盖玩家选择？刷新及卸载须保留哪些偏好？
- **自动测试**　并列加载双份同包与异主同名资源，模拟缺文件、半注册及替换版本；验证唯一登记、失败归属和释放。
- **日志分析**　按提供者、包指纹、资源键、解析结果区分未发现、未注册、用户未选与加载失败。
- **手动验收**　工具单装查看自带项，再加入 Terrias 刷新，选中其贡献并移除来源，检查失效说明与其他来源。

### U3　开局配置与天选

开局卡组/遗物属于工具配置，随机角色与使魔在房主开始冒险时揭晓。[开局](../../src/AuraToolsExp/Runtime/Features/StarterDeck/) · [天选](../../src/AuraToolsExp/Runtime/Features/RandomRole/)

- **待讨论**　普通冒险和内容专属模式谁掌管开局？房主与个人选择的优先级、空候选和随机可复现性如何处理？
- **自动测试**　固定种子覆盖角色/使魔双问号、空列表、玩家离房、多次开始和专属模式。断言只提交一次配置。
- **日志分析**　记录 run、模式、选池摘要、已定角色/使魔、卡组提供者及拒绝原因。
- **手动验收**　两人分别固定角色和选问号，启动普通冒险后再进入日耀回忆，核对各自开局卡组。

### U4　自建卡牌工坊

作品库、像素卡面、节点图、脚本生成、试算与制卡由工具拥有。[工坊实现](../../src/AuraToolsExp/Runtime/Features/CustomCards/) · [节点契约](../AuraToolsExp/custom-card-node-catalog.md)

- **待讨论**　区分浏览、草稿、保存、制卡。约定非法连接、随机目标、取消、旧作品导入和可执行节点范围。
- **自动测试**　图与作品往返序列化；构造跨作用域连线、空目标、取消、超预算。比对生成效果与作品内容，单纯浏览的存储写入为零。
- **日志分析**　按作品、版本、节点、端口、事务记录编译诊断和制卡结果，避免将完整私有作品写进普通日志。
- **手动验收**　画卡面、建一条随机敌人效果、撤销重连、保存重开并在实战使用，核对实际目标与费用。

### U5　冒险便捷操作

奖励选牌刷新、进食后处理剩余食物、顶栏保险箱是三种不同的写入或访问入口。[刷新](../../src/AuraToolsExp/Runtime/Features/CardRefresh/) · [美餐](../../src/AuraToolsExp/Runtime/Features/Feast/) · [保险箱](../../src/AuraToolsExp/Runtime/Features/SafeBox/)

- **待讨论**　刷新次数属于哪次奖励？美餐何时算完成、触发几次 CG？保险箱在哪些场景只读或不可打开？
- **自动测试**　奖励双击、食物为空/中途取消、关闭保险箱后重进，分别核对抽取次数、消耗、完成信号与库存。
- **日志分析**　记录奖励会话、原/新候选集、食物序列、保险箱操作和状态提交。
- **手动验收**　同一次奖励连续点刷新，执行多份食物的美餐，再开关保险箱；核对牌、食物、库存和提示。

### U6　角色皮肤与卡牌视觉

皮肤绑定角色和动作，卡框/特效绑定卡牌或主题。选择、纹理、Shader 和运行时对象寿命不同。[皮肤](../../src/AuraToolsExp/Runtime/Features/Skin/) · [卡牌视觉](../../src/AuraToolsExp/Runtime/Features/CardVisual/)

- **待讨论**　决定逐卡、主题、角色与玩家覆盖的优先级，缺资源和池化对象复用时的恢复规则。
- **自动测试**　同名异主皮肤、预览中切换、晚到纹理、关闭后复用同一对象。核对材质与选择的代次。
- **日志分析**　关联资源提供者、目标角色/卡实例、选中项、生效项与释放时刻。
- **手动验收**　切三个皮肤和两个卡框，开关模块并重新进战斗，检查原动作、材质和卡牌可读性。

### U7　音乐、出牌音效与角色语音

战斗 BGM、出牌声音、角色动作/阶段语音有独立入口，竞争同一播放设备。[音频模块](../../src/AuraToolsExp/Runtime/Features/Audio/)

- **待讨论**　抢占、淡出、音量、角色自定义和宿主原声如何排优先级？哪些声音能进入导出回放？
- **自动测试**　同时触发 BGM、卡音和语音，切角色、缺文件、卸载来源及结束战斗，检查仲裁和恢复。
- **日志分析**　记录信号、声道、候选来源、优先级和最终播放/中断原因。
- **手动验收**　两种角色切 BGM，连出带音效的牌后结束战斗；听比例、切换点及主菜单原声。

### U8　角色、卡牌、美餐与事件 CG

角色技能/低生命、卡牌、美餐和队伍事件共享表现契约。当前事件 CG 的产品可用性恒为关闭。[CG](../../src/AuraToolsExp/Runtime/Features/Cg/) · [可用性开关](../../src/AuraToolsExp/Runtime/Config/AuraToolsEventCgAvailability.cs)

- **待讨论**　决定是否恢复事件 CG；各信号何时消费，多人缺素材、跳过和低动态设置是否只影响本机？
- **自动测试**　枚举技能和卡牌匹配、同场多次濒危、美餐重复完成、终局抢占及事件功能关闭，核对实际排队数。
- **日志分析**　按 signalId 对齐匹配规则、资源身份、首帧和中断原因，比较两端本地可用性。
- **手动验收**　双装时逐项触发，客机缺一张图再跳过动画，比较两端战斗进度与展示差异。

### U9　像素表情

像素编辑、帧、作品收藏和冒险中使用属于同一个创作流程。[像素表情](../../src/AuraToolsExp/Runtime/Features/PixelEmoji/)

- **待讨论**　本地私有作品、展示与联机传输的范围，帧数/像素预算、接收方缺作品时的反馈如何设计？
- **自动测试**　往返编码透明像素和多帧，拒绝无效尺寸或超预算，重复发送或中断接收后检查占用。
- **日志分析**　按作品摘要、帧数、消息身份和解码结果分析丢帧、重发与缓存占用。
- **手动验收**　制作透明多帧表情并重开，双人在冒险中使用；对方关闭显示后两端仍可操作。

### U10　伤害与贡献统计

DPT、来源细分、战后与冒险累计，以及伙伴归因，取决于同一次伤害的最终结果。[DamageMeter](../../src/AuraToolsExp/Runtime/Features/DamageMeter/)

- **待讨论**　确定护盾、过量、持续伤害、队友与召唤物的分摊和分母。治疗、辅助及未知来源是否独列？
- **自动测试**　用已知 HP/盾序列、同名玩家和重复网络消息对账，分摊之和等于已计伤害，切换战斗后累计正确。
- **日志分析**　按 damageId、来源单位及语义所有者保存归因、有效量与回合分母，从总数下钻原事件。
- **手动验收**　双人各造成一段直接伤害，再让精灵输出，比较战斗数字、统计行与战后总计。

### U11　对局记录、回放与视频

录制、封存、原生显示、定位、播放速度和 FFmpeg 导出共用一份对局记录。[MatchRecords](../../src/AuraToolsExp/Runtime/Features/MatchRecords/) · [表现观察](../../src/AuraToolsExp/Runtime/Features/BattlePresentation/)

- **待讨论**　定义记录缺帧、外部提供者缺席、输入等待剪辑及不可播放时的提示。播放器和导出是否共用同一时间线？
- **自动测试**　对同一记录顺播与定位比较状态摘要；截断、缺素材、音频剪切与导出取消后核对时间、原记录和进程回收。
- **日志分析**　按 recordId、事件序号、逻辑帧、表现时间、提供者和导出时间戳寻找首个音画分歧。
- **手动验收**　录一场含抽牌和单位退场的战斗，拖动、倍速、导出，比较三个相同时刻；关闭后能正常进下一战。

### U12　冒险历程

时间线记录地点、选择、收藏和战斗关联，档案包含玩家视角、冒险身份与计时。[冒险档案](../../src/AuraToolsExp/Runtime/Features/AdventureArchive/)

- **待讨论**　同一冒险和同一战斗何时可关联？中断恢复、离线时长、视角缺失和多个存档如何展示？
- **自动测试**　模拟断电、回菜单、读档、同名冒险和缺少关联键；核对有效时长和事件数量。
- **日志分析**　记录 adventureId、玩家视角、saveKey、事件序号和 battleId；关联失败保留原因。
- **手动验收**　分两次游玩同一冒险，中间回菜单并打开另一个存档；确认时间线和回放链接没有串档。

### U13　战斗捕获、BattleCore 与 AI 候选

现有工具支持手动保存战斗状态与规则缺口。BattleCore 提供快照、决策及规则执行；旧训练/玩家自动控制未出现在内置模块清单。[捕获](../../src/AuraToolsExp/Runtime/Features/BattleCapture/) · [BattleCore](../../src/AuraToolsExp/BattleCore/) · [历史 AI 设计](../AuraCombatAI/README.md)

- **待讨论**　先决定重构目标止于观察、离线模拟、建议还是自动控制。未识别规则、随机输入或非本地权威时允许哪些操作？
- **自动测试**　同一快照与输入两次推进应得到同一摘要；对比一个普通出牌和一个选择取消场景。规则缺失必须标出具体绑定。
- **日志分析**　记录宿主/规则身份、快照摘要、随机位置、首个差异字段和未覆盖绑定，分别统计捕获与预测。
- **手动验收**　导出当前战斗并离线推进一次，与实战下一状态对照；遇未覆盖规则仍由玩家继续操作。若决定增加控制，另订验收。

### U14　大厅状态与 Mod 配置同步

现有大厅面板展示玩家、准备情况与 Mod 差异；同步处理房主配置。[大厅](../../src/AuraToolsExp/Runtime/Features/LobbyStatus/) · [配置同步](../../src/AuraToolsExp/Runtime/Features/ModSync/)

- **待讨论**　哪些差异仅提醒，哪些阻止开局？客户端同意、拒绝、离房、重连时本机配置由谁恢复？
- **自动测试**　乱序/重复快照、换房主、未知 Mod 和离房中止同步；检查准备状态和本机写入范围。
- **日志分析**　按 lobby、成员、配置修订和包摘要对齐差异列表、同意与应用结果。
- **手动验收**　双人使用不同配置入房，先拒绝再同意，同步后离房重开并检查各自配置。

### U15　日志、健康检查与内部诊断

文件日志、Mod 健康检查、内部卡牌 UI 诊断属于工具维护功能。[日志](../../src/AuraToolsExp/Runtime/Features/Logging/) · [健康检查](../../src/AuraToolsExp/Runtime/Features/ModHealth/) · [内部诊断](../../src/AuraToolsExp/Runtime/Features/Diagnostics/)

- **待讨论**　哪些信息默认记录，哪些只在复现时开启？区分安装、初始化、资源加载和玩家禁用；约定保留周期与脱敏。
- **自动测试**　提供缺入口、错资源、合法禁用及日志目标不可写四个样本，检查报告定位和游戏仍可操作。
- **日志分析**　按启动会话、Mod、依赖和首个失败步骤区分根因与后续阻塞，避免重复报错刷屏。
- **手动验收**　人为缺一项可选素材后打开健康页，从玩家可见提示找到同一条日志；恢复素材并刷新。
