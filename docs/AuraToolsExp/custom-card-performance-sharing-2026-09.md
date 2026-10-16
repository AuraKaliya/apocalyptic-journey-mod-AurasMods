# 卡牌工坊编辑性能与蓝图分享

日期：2026-09-26。责任属于 AuraToolsExp 的 CustomCards 功能。

设计稿用于一次性生成独立成品。成品生成之后与设计稿无关系；编辑、撤销、导入和依赖处理只针对设计稿。本次没有增加设计稿与成品的绑定或更新机制。

本轮完成了编辑会话编译复用、分区撤销、作品库可见行复用和蓝图依赖说明。作品文档仍为 v4、节点 v2、Lua 运行库修订 5。既有作品、迁移原稿和生成效果脚本继续使用现行契约。

## 编辑性能

- `CardBlueprintCompilationCache` 归当前工坊会话所有。蓝图与工坊共用同一编译和诊断结果；内容或资源目录改变后失效，布局和视口操作不重新编译。
- 图刷新中的连线与节点查询先建立索引，避免为每个节点重新扫描全部连线来计算展示签名。
- `CardBlueprintHistory` 保留统一的 40 步撤销顺序，按属性、蓝图、卡面记录受影响分区，未变分区共享不可变快照。跨分区编辑按原顺序撤销、重做；保存修订和作品身份保留，视口浏览不回退。
- 两种迁移原稿仍保存在设计稿中，历史记录不再为每一步复制这些原稿。像素编辑仍是一笔一次记录，节点移动仍是一次手势一次记录。
- `CustomCardLibraryBrowser` 持有页面自己的只读作品快照，搜索只筛选已有条目。库变更、资源目录变更或重新取得应用焦点时重新读取。持久写入继续使用原有作品库服务、修订冲突检查和变更总线。
- 作品库复用现有 `ToolboxVirtualGrid`，只有可见行与缓冲行创建原生卡牌预览。行复用更新全部操作对象，编辑时复制设计稿，关闭时释放资源和订阅。
- 异常条目保留原数据导出与独立删除，库封套不可读时依然拒绝写入。

## 蓝图分享

“更多 → 蓝图依赖”集中显示引用。导出后显示分享摘要，导入并切换作品后显示本地检查结果。窗口提供重新检查、定位引用节点、选择卡面与明确改用默认卡面的操作；较多资源按页展示。

文档增加可选 `References` 信息，记录资源种类、标识、名称、有证据的来源及观察到的版本。已有 v4 文件没有此字段也可读取。数量、字段长度、类型和重复记录经过检查，仍计入现有正文和文件预算。

清单是说明信息，实际依赖每次从当前蓝图重建。多余或过时的声明不能给蓝图添加效果，也不能把缺失资源伪装成可用。实际执行路径及其数据输入引用与未接入流程的引用分开标识；当前使用自绘像素时，保留的游戏卡面引用不阻挡制作。

| 情况 | 行为 |
| --- | --- |
| 自绘像素卡面 | 像素随蓝图携带 |
| 当前流程引用缺失状态 | 可以保存、导入、编辑、再导出；制作被阻挡，提供节点定位 |
| 未使用节点引用缺失状态 | 保留引用并提示，不额外阻挡制作 |
| 当前卡面资源缺失 | 制作被阻挡；由玩家选择可用卡面或明确采用默认卡面 |
| 来源未知 | 显示来源未确认；图片引用者不被当作图片提供者 |
| 本地已知来源与作者记录不同 | 显示差异提示；版本信息不构成强制同版本要求 |

本轮分享范围只涉及蓝图文件。外部 MOD 的状态实现和图片文件没有被自动打包。

## 验证与证据

- `tools/Test-AuraToolsExp.ps1 -SkipMedia -SkipModelIntegration`：最终全行为套件 2361 项断言通过，结构化配置、协议和资源内容检查通过。
- 最终工坊专项 756 项断言通过，包含生成 Lua 的测试桩执行，以及跨属性／蓝图／卡面的连续撤销、分支重做、修订保留、资源恢复、伪造清单和缺失资源磁盘往返。
- 最大 1024 节点草稿附两份各 1 MiB 的旧稿，128×128 像素连续 40 笔后可完整撤销。该样本原完整快照字符串保留量估算为 118,210,760 字符，分区历史为 1,734,793 字符；这是序列化字符串指标，不是进程物理内存读数。
- 91 个相连效果的有效蓝图通过编译。纯 .NET 成本记录见 [editing-costs.json](../../output/custom-card-review/editing-costs.json)，不将其耗时解释为 Unity 帧耗时。
- `tools/Test-CustomCardUnity.ps1`：101 个截图场景及交互通过，覆盖四种尺寸。128 张作品库连续三次搜索无存储重读，保留 6 个预览行；滚动复用后编辑打开正确作品。注释框连续调整 12 次没有效果编译。
- [Unity 报告](../../output/unity/custom-cards/captures/report.json)登记的 [49 个源文件](../../output/unity/custom-cards/production-source-hashes.json)与本轮最终产品源文件一致。
- `tools/Test-AuraGame.ps1 -Scenario workshop`：缺失状态和卡面说明、明确替换卡面、节点定位、异常作品恢复、未编辑草稿关闭、原生展示及窗口重开通过。账号仓库数量和用户存档保持不变，无未处理异常。见 [最终实机报告](../../output/game-acceptance/workshop-performance-sharing-20260926-final/workshop/report.json)。实机截图 `native-blueprint-dependencies.png` 与 `native-library-recovery.png` 已查看。
- 第一次新增探针使用了错误的原生 Canvas 查找范围；探针改为使用工坊所属根 Canvas 后最终通过。失败记录保留，不计入通过证据。

主产品通过 `tools/Build-MainSharedConsumers.ps1` 统一编译和发布，零警告、零错误。发布事务 `3c615c5e63024894beb548853e45c34b`。AuraTools Entry SHA256 为 `3128F879D5CF2C080A8DEEF26A5776AC2634DB9EC844925C7BCE2D50EA4CFDDC`，与最终实机环境加载的 Entry 完全一致。

此次为定向功能验证与仓库包发布，实机使用隔离游戏和存档副本。未运行其他领域的 comprehensive 发布认证；本次没有修改 Lua 效果运行语义，也不把工坊界面检查解释为完整战斗或联机验收。

## 主要实现

- [编辑会话与页面](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardWorkshop.cs)
- [分区历史](../../AuraToolsExp-Dev/Features/CustomCards/CardBlueprintHistory.cs)与[编译复用](../../AuraToolsExp-Dev/Features/CustomCards/CardBlueprintCompilationCache.cs)
- [作品库浏览](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardLibraryBrowser.cs)
- [依赖分析](../../AuraToolsExp-Dev/Features/CustomCards/CardBlueprintDependencies.cs)与[依赖窗口](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardWorkshopDependencies.cs)
- [新增行为测试](../../AuraToolsExp-Dev.Tests/CustomCardEditingBehaviorTests.cs)
