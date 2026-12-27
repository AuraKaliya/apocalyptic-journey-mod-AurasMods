# 日耀回忆 · 开局整备

四步共用一扇详情大窗。左侧用于比较候选，右侧保留已选内容，底栏提示还差多少和下一步会做什么。点击图片文件名可看 1920 × 1080 原图。所有画面由同一套 [Unity 母版](../../../../UnityProject/Assets/Terrias/GUI/SolarPreparation/SolarPreparation.prefab)渲染。

| 步骤 | 画面 | 操作 |
| --- | --- | --- |
| 开局牌组 | [首次进入](Empty.png) · [混合组牌](Deck.png) · [卡牌详情](CardDetails.png) | 按卡包、牌名和费用筛选。左键加入，右键看完整效果及卡包来源。相同卡牌合并计数，右侧可增减数量。选满时，点击候选只看详情。 |
| 分配本源 | [分配 50 点](Origins.png) | 点选某项本源，在下方查看它的超凡祝福。浅色条表示初始值，彩色条表示本次分配。重置只撤回本次加点。 |
| 选择祝福 | [选满 15 份](Blessings.png) | 左侧切换阶级，右侧始终保留四阶至一阶的 2、3、5、5 个位置。点击右侧已选祝福移除一份，点击空位切换至该阶。 |
| 确认整备 | [整套核对](Review.png) | 分栏检查本源、牌组和祝福。每栏可单独返回调整。提交后收起仍保留等待状态，结果待核对时可以查询。 |

## 日耀包与备战选包

默认从【日耀：烬冠天幕】和本人本局备战所选的可用卡包中合计选出 11 张。备战已经选中日耀包时，候选不会重复。[筛选卡包](PackPicker.png)展示封面、名称和种类数。切换到[基础卡包](PreparedPack.png)后，左侧只展示该包的卡牌，右侧保留其他包的已选牌。筛选不会改写备战选包，祝福额度和来源保持不变。

![卡包筛选与备战来源](PackPicker.png)

## 在 Unity 中预览

用 Unity 6000.0.46f1 打开 [UnityProject](../../../../UnityProject)，选择菜单 **Aura → GUI → 日耀回忆整备**，或打开 [SolarPreparation.unity](../../../../UnityProject/Assets/Preview/SolarPreparation.unity)。在场景根对象 **SolarPreparationPreview** 的 Inspector 中切换 **Sample**。切换示例会重置预览草稿。

- 从 **Empty** 开始体验首次整备。**Partial** 已选 5 张。**Deck** 已选满，便于返回比较各步。**No Matches** 和 **Card Details** 展示搜索无结果和卡牌详情。
- **Pack Picker** 可直接查看卡包选择窗。**Prepared Pack** 展示按基础卡包筛选的结果，回到【全部卡包】可继续混选。
- **Threshold** 还剩 10 点，给魔力加两次 5 点即可看到 30 点的奖励点亮。**Origins**、**Blessings**、**Review** 可直接看其他三步。
- **Waiting** 展示等待确认。**Recovery** 展示结果待核对。两种状态下均不能返回修改或重新提交。

进入播放模式后可操作。收起后点右上角【继续整备】可恢复当前选择。Esc 优先返回详情来源，之后按当前页面清空搜索、回到上一步或收起。焦点在候选上时可按 I 查看详情。预览只在内存中操作示例，确认和查询只演示界面变化，不会读取玩家存档、发送联机请求或结算奖励。

## 母版与来源

[母版目录](../../../../UnityProject/Assets/Terrias/GUI/SolarPreparation)内有总窗体、页头、页脚、四个页面、卡包筛选、卡面、牌组行、本源行、祝福候选和详情，共 13 个预制体。可以单独调整嵌套分件，在预览场景中重新预览。生成入口只补缺失的文件。示例绑定和本地字体仅在编辑器临时实例中生效。

[排样数据](../../../../UnityProject/Assets/Preview/SolarPreparation/Samples.json)包含乌娜、20 种日耀牌、从 6 个原生备战包抽取的 20 种卡牌和每阶 8 种祝福。示例中使用基础卡包、通用卡包、教廷防卫技战术、奥尔德林诸神谕、血鬼谱系综述和万物元素之始。40 种仅为排样数量，正式候选由玩家本局的选包和可用资格决定。示例中魔力达到 30、感知达到 20、精神达到 10，共达到 6 个超凡祝福门槛，均不占 15 份开局祝福。加点栏显示本次分配结果，不预结算普通祝福的属性加成。

[美术清单](ArtSheet.json)记录来源与原图。窗口和控件沿用 Core 素材，乌娜和日耀卡图来自 Terrias。原生备战卡包封面、原生卡图和祝福图标从本地游戏资料读取，四项本源暂用各自首个超凡祝福的图标。文字由系统字体代排，正式字体、真实卡池、手柄及游戏内缩放仍需在接入后核对。

## 重新导出

修改母版后，在仓库根目录运行 `pwsh -NoProfile -File tools/Build/Build-Gui.ps1 -Task BuildSolarPreparation` 生成[正式资源包](../../Bundles/solarpreparation.bundle)。随后运行 `pwsh -NoProfile -File tools/Test/Test.ps1 -Case unity-solar-preparation -DesktopSession`。

编辑器示例输出到 `build/gui/SolarPreparation`。正式资源包回读后的画面输出到 `build/gui/SolarPreparationLive`，由 Terrias 的正式页面代码绑定排样数据，使用本地示例图和替代字体。批处理不会覆盖本目录的八张审阅原图。

## 四步连看

### 开局牌组

![开局牌组与费用分布](Deck.png)

### 分配本源

![本源分配及超凡祝福门槛](Origins.png)

### 选择祝福

![分阶比较与已选祝福](Blessings.png)

### 确认整备

![整套核对与返回调整](Review.png)
