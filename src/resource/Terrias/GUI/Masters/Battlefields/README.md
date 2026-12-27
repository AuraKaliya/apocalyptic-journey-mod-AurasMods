# 战斗场地美术母版

[场地画册](Gallery.html)展示灼热天幕、轮回花庭和月之领域。按左右方向键切换场地。画册中的层数、聚焦和入场提示只用于查看静帧。所有原件及排版都在本目录内维护，与运行时登记和发布资源分开。

## 画面

| 场地 | 取景与层数 |
| --- | --- |
| 灼热天幕 | [赤日与焦城](ScorchingCanopy/Distance.png)、[黑曜桥](ScorchingCanopy/Viaduct.png)、[断柱与铁链](ScorchingCanopy/Ruins.png)分别绘制。桥心起有九组熔金裂隙，按层点亮。第 4、7 层增加云间亮度，第 9 层照亮日心。余烬置于前景。 |
| 轮回花庭 | [月洞门与浅水石阶](SamsaraGarden/Courtyard.png)为整体概念画。[水莲](SamsaraGarden/Lotus.png)按闭合、绽放和满层花心排列。先在左右池面交替开放四朵，最后一朵位于月洞门倒影中。第 5 层只示范满层造型。 |
| 月之领域 | [镜湖与悬塔](MoonDomain/MirrorLake.png)为整体概念画。完整月轮位于双方之间，桥下露出月光的水面倒影。单层只展示启用徽章。 |
| 场地徽章 | [纹章原件](Badges/Emblems.png)从左至右为裂日、莲花和弯月。每格 724 × 724，按 64 × 64 输出图标，另看 32 × 32 辨识度。图框与层数分开排版。 |

[原件清单与绘图提示词](ArtSheet.json)记录每项原件、透明度用途、画布、参考图和摘要。[场地排版](Artwork.js)保存景层定位、裂隙路径、水莲锚点和光照样式。[战斗取景](Placement.js)保存实机图的界面取景范围、角色位置及徽章排版。落脚线位于 1600 × 900 画布的第 555 像素附近，只适用于本次取景。

## 实景对照

本机 [完整画册](../../../../../../build/gui/Battlefields/index.html) 内嵌本次看稿素材，按住空格查看原始图 5，拖动分界线观察同一机位，悬停徽章查看说明，按 N 查首次出现的名称。天幕分层页可独看透明景层。[可编辑三层样板](../../../../../../build/gui/Battlefields/ScorchingCanopy.ora)为 1600 × 900 的 OpenRaster 文件，采用天幕九层状态。

实景合成沿用玩家图 5 的原生控件、血条、意图和手牌。乌娜与两只敌人使用同姿势附近的透明待机帧，敌人名字按原位重排。新增文字采用本机游戏构建 27493125 的 HarmonyOS Sans SC Medium Fallback 字体。三张战斗图共用同一帧战况，原有灼烧、卡牌与伤害数字仅供遮挡检查。

本机重放实景时，将原图放在仓库下的 `build/gui/Battlefields/shot.png`，同时放入项目乌娜的第 22 帧 `witch.png`、游戏资源 AnimationLib 下活性晶簇第 12 帧 `crystal.png` 与吞金兽第 12 帧 `gold.png`。缺少本机对照素材时，源画册仍可查看原画、天幕分层与徽章。游戏解包件、玩家原图及完整实景画册仅供本机审稿。

## 正式景层与徽章导出

在仓库根目录配置本机 Playwright 的 `NODE_PATH` 和 Chrome 路径后，运行 `node tools/Build/BattlefieldAtlas.cjs`。[导出脚本](../../../../../../tools/Build/BattlefieldAtlas.cjs)直接读取母版并写入 [Scenery](../../../Resources/Media/Scenery)。核对三张主图、各自的内部图集和三枚独立徽章的摘要、发布版本和 [WorldArtwork](../../../../../Mods/Terrias/Presentation/WorldArtwork.cs) 中的依赖声明。只更新本机预览用的透明界面切片时附加 `--review-only`。

导出按左上原点排版。1600 × 1440 图集的前 900 行放两翼，900 至 1259 行为桥面，1264 行起从左到右放九枚 176 × 176 裂隙。桥面与裂隙共享落脚线。[天幕定位](../../../../UnityProject/Assets/Terrias/GUI/CanopySheet.cs)给出各裂隙中心、光源和亮度阈值。角色、敌人、顶部控件与手牌只在本机 F9 对照中合成。

花庭和月域的主图为 1600 × 557，覆盖至落脚线以下两行。按原画 y=580 和 y=590 对齐到设计稿第 555 行。两张图集的第 900 至 1259 行放石阶与池水或断桥与镜湖。上半区分别放[花庭枝叶](SamsaraGarden/Boughs.png)和[月域碎石](MoonDomain/Spolia.png)。花庭从第 1264 行起放三格水莲，月域从独立四格取五处浮石。图集与远景共享中心投影。水莲开放顺序和浮石位置沿用同一份[场地位置声明](../../../../UnityProject/Assets/Terrias/GUI/CanopySheet.cs)。

[原件记录](ArtSheet.json)与[独立景层记录](Production.json)保留原图和生成依据。上方画册用于查看初始构图。动态审稿按[测试说明](../../../../../../docs/测试/按需测试.md#战斗表现交接)从 Unity 的实际景层导出。
