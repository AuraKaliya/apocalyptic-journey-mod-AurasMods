# 无尽深渊 · Unity 界面母版

打开仓库中的 `build/gui/EndlessAbyss/Unity/index.html` 查看本轮 Unity 渲染。左右键切换样张，点击图片切换原始大小。图册按玩家步骤整理，和同目录中的 PNG 一起使用。需要试走选择、刷新和返回时，打开下方的 Unity 场景。

模式选择、续玩、备战大厅、战斗与结算沿用原生页面。首图起的个人和队伍操作见[游戏界面规划](../../../../../../docs/GUI/业务/游戏界面规划.md#无尽深渊)。

## 正式界面包

`tools/Build/Build-Gui.ps1 -Task BuildEndlessAbyss` 由 [AbyssPackage](../../../../UnityProject/Assets/Editor/EndlessAbyss/AbyssPackage.cs) 从可编辑预制体和图集构建 [endlessabyss.bundle](../../Bundles/endlessabyss.bundle)。Terrias 组包时将它放入 `Resources/GUI`。包中只保留界面原件及其依赖，示例角色、牌组与地图底图只供编辑器展示。

`tools/Test/Test.ps1 -Case unity-endless-abyss` 从 Terrias 运行时导出各页控件，回读正式包并检查启用的按钮、指针预览和焦点。正式控件图册在 `build/gui/EndlessAbyssLive/index.html`。这里仍使用本地字体、解包图像与示例数据，房间同步、战斗回图和实际发放要在游戏中核对。

## 预览场景

在 Unity 6000.0.46f1 打开 [UnityProject](../../../../UnityProject)，选择 **Aura → GUI → 无尽深渊**，也可以直接打开 [EndlessAbyss.unity](../../../../UnityProject/Assets/Preview/EndlessAbyss.unity)。在 **Game** 窗口查看画面。选中 **EndlessAbyssPreview**，通过 Inspector 的 **Sample** 切换中文示例。切换会重置本次选择并重读[示例数据](../../../../UnityProject/Assets/Preview/EndlessAbyss/Examples.json)。

场景从【首图 · 选择主题】开始。进入播放模式后可点击，也可用方向键移动焦点和提交键操作。Esc 从详情退回原物，从目标退回奖励，再收起到地图。右上角入口恢复草稿。地图顶栏左起第一个行走图标演示撤离。还有必办事项时，点击撤离或右侧前进箭头会恢复当前选择或等待说明。

| 示例 | 查看与操作 |
| --- | --- |
| 首图 | 左侧行记分三页。默认预览学院必修，聚焦或悬停只改变预览。点选并确认后显示 15 张牌的组成。另有只开放学院必修、预览其他主题、末页及等待队员的示例。 |
| 地图与震荡 | 首层确认震荡后回到地图。第 5 层确认后打开个人里程碑。第 7 层首领的战后震荡发生在第 8 层地图上，确认后再领第 8 层奖励。队员能查看策略和说明。 |
| 里程碑 | 三张奖励卡各有一次刷新。异界来客直接领取，其他奖励先指定实物。等待次元名单时保留刷新次数。确认全部不可用且无法刷新时显示无奖励退出，默认聚焦收起。 |
| 指定实物 | 遗物按阶级翻页，净化和铭刻只列主牌组。详情返回原物，收起恢复页码、选择与焦点。返回奖励保留三卡和刷新次数。同名牌分开选择，原件移出后显示当前牌序，等待重新选择。 |
| 等待与撤离 | 收起后在地图右上显示完成进度或等待到账。第 8 层完成 3 个节点的样张显示累计深度 45。房主默认聚焦取消，队员只能查看。接续结算示例停在已确认状态。 |

## 编辑分层

| 编辑位置 | 用途 |
| --- | --- |
| [EndlessAbyss](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/EndlessAbyss.prefab) | 包含地图、震荡与 [Journey](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Journey.prefab) 三层。地图装饰不接收输入，选择窗口拦截后方操作。 |
| [Map](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Map.prefab) | Crown 保存模式、阶段、楼层和队伍值，Resume 保存继续入口。 |
| [Shock](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Shock.prefab) | Header 保存来源与收起，Footer 保存预计变化、提示和确认。[StrategyCard](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/StrategyCard.prefab) 的插图、代价、收益、选择、焦点和 [Refresh](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Refresh.prefab) 独立。 |
| [Opening](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Opening.prefab) | 左页为图和行记，右页复用 Theme 和 Spell。四张主题牌分别绑定到独立槽位。 |
| [Milestone](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Milestone.prefab) | PilgrimHeader 负责标题、来源、收起与返回。Boon 维护石拱、插图、效果、条件、提示与刷新，沿用震荡的三卡位置。 |
| [TargetPicker](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/TargetPicker.prefab) | Spell 使用 Core 的 Deck 卡框和 196 × 296 卡面规格。Artifact 维护遗物图文。Detail 单独显示详情。 |
| [Departure](../../../../UnityProject/Assets/Terrias/GUI/EndlessAbyss/Departure.prefab) | 分开编辑楼层、进度、深度、警示和确认。Progress 显示选牌与领取结果、等待及结算状态。 |

预制体根默认关闭。请在 Prefab Mode 编辑源件，场景中的本机字体和示例绑定会随预览重建。生成器只补缺失的预制体、场景和总窗体中缺少的 Journey 分层。

### 示例与本机素材

- 预览使用本机 Noto Serif SC、宋体、微软雅黑等字形临时代排，正式 TMP 字体留给游戏绑定。行记、费用、说明和牌组为简体中文示例，卡牌和遗物说明按版面缩写。示例不读写游戏存档、不发送房间消息、不实际发放奖励。
- 默认读取 `build/gui/EndlessAbyss/Stage.png` 作为实机对照底图，找不到时读取本地画廊图层，无本机资料时保留纯色底。底图不含可操作的原生节点。撤离和前进热区只在临时预览实例中创建。
- 卡包封面、卡图和遗物图标从本机游戏构建 `27493125` 的解包目录读取，缺失时用引路星、次元牌或宝箱占位。游戏实机图、本机字库与解包原件不进入 MOD。

## 原稿与导出

[美术清单](ArtSheet.json)保存十件透明原稿与一张横版远景的来源、完整提示词、尺寸、Alpha 边界及 SHA-256。[地图](Map.svg)、[震荡](Shock.svg)、[行记与里程碑](Journey.svg)提供可编辑的装饰分件。两种卡框参考原 MOD 的震荡与里程碑卡片重新绘制。圣杯、裂牌、蝶蛹和竖瞳对应四项策略。宝箱、次元牌、净化羽和火漆对应四种奖励。石桥与远城为独立背景。

[Unity 分件清单](Sprites.json)列出原稿与 36 张图形的摘要。Tablet 和 Gilt 两张 288 × 288 的图形四边各切 72 像素，卡框与徽记保持原比例。收起操作与次按钮引用 Core 的 [ButtonFace](../../../../Core/GUI/Sources/Common/Buttons/ButtonFace.png) 和 [ButtonRim](../../../../Core/GUI/Sources/Common/Buttons/ButtonRim.png)。眼睛和蝶翼分别按徽记和插图尺寸采样。文字、数字与输入区域留在预制体中。

在仓库根目录按需执行下列步骤。

1. 修改图形源件后运行 `node tools/Build/EndlessAbyssSprites.cjs` 导出图形。正常打开场景无需执行。该命令复用本机 Node.js、Playwright 和 Chrome 离线导出流程。
2. 关闭占用同一工程的批处理后运行 `pwsh -NoProfile -File tools/Test/Test.ps1 -Case unity-endless-abyss -DesktopSession -Timeout 480`。使用项目隔离副本时按构建入口指定 `AURA_GUI_REVIEW`。
3. 在 `build/gui/EndlessAbyss/Unity/` 查看图册。35 种状态按 1600 × 900 导出。地图、首图、震荡、里程碑、遗物、净化、撤离另有 1920 × 1080、1280 × 720、1024 × 768 和 2520 × 1080 四档。宽窄屏保留完整的 16∶9 参考舞台。

### 地图与震荡的矢量排样

[图册生成器](../../../../../../tools/Build/EndlessAbyssReview.cjs)将矢量母版与[交互模板](../../../../../../tools/Build/EndlessAbyssReview.html)合成离线文件。需要重新对照原生地图时运行 `node tools/Build/EndlessAbyssReview.cjs "本轮地图实机图.png"`，参数为 1600 × 900 实机图的路径。随后可用 `node tools/Build/EndlessAbyssSprites.cjs --stage` 导出预览底图。

打开 `build/gui/EndlessAbyss/Gallery.html` 可比较震荡展开和收起两种状态。按住对照按钮查看实机底图。切换房主、队员和跨层示例，检查策略勾选、刷新与预计数值。该图册聚焦地图与震荡，完整流程见 Unity 场景。
