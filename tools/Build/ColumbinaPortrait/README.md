# 哥伦比娅「月归花海」制作与导出

[外观模块](../../../src/Mods/Terrias/Presentation/ColumbinaPortrait.cs)的稳定身份为 `Terrias/Skin.Columbina.MoonTide`。常规构建直接读取[正式资源](../../../src/resource/Terrias/Resources/Characters/Columbina/Skins/MoonTide)。下列制作工程、原画与预览留在开发端。

| 部分 | 来源与处理 |
| --- | --- |
| 备战 | 本机 `相关资源工程/live2D制作/Columbina` 的 P04 月窟全景。保留 `Columbina-Scene.model3.json`、模型、图集、显示信息、12 秒 `MoonTideIdle` 和海报。只追加[备战布局](GameEntry.json)。闭目造型不注册视线控制器。 |
| 状态页与头像 | 读取独立的 `model/Columbina.psd2live` 第一帧。状态页保留双鸽，选角图沿用原六角框，顶栏头像保留新发型与翼饰的透明轮廓。 |
| 冒险 | [1024 像素原画](../../../src/resource/Terrias/GUI/Masters/Columbina/MoonTide/Idle.png)由[拆件](Adventure/Plates.kt)、[骨骼](Adventure/Bones.kt)、[局部变形](Adventure/Corrections.kt)、[受光](Adventure/Light.kt)与[动作曲线](Adventure/Motion.kt)生成可编辑工程。 |
| 战斗定姿 | [四张透明原稿](../../../src/resource/Terrias/GUI/Masters/Columbina/MoonTide)由 image_gen 参照冒险立绘绘制，保留[生成记录](../../../src/resource/Terrias/GUI/Masters/Columbina/MoonTide/Prompts.json)。[组装脚本](Sprites.cjs)按[各姿势的缩放比例和落点](Poses.json)做透明度加权的面积采样。每张最下方的脚尖对齐第 308 行。 |

## 动作设计

动作以官方角色预告与游戏内演示为参考，造型沿用冒险原画。每种动作的第一条生成记录以冒险原画为输入，后续各条依次修整前一张的手势或月弧。下表中的名称用于审片，游戏内沿用原有动作标识。

| 动作 | 画面重点 |
| --- | --- |
| 攻击 · 旋身引潮 | 身体近乎竖直，向右转身，手腕自然下垂，以发裙的回旋和指尖水线传达方向。 |
| 技能 · 月神降临 | 两种技能共用一张闭目定姿。双手低于肩，掌心打开，月翼从肩后向两侧伸展。 |
| 防御 · 折翼守护 | 取意自[《飞往何方》约 02:46 的白鸽手势](https://www.bilibili.com/video/BV16erhBREXR/?t=166)。交腕点在下巴与月饰之间，手指向外展开，两侧月弧向内收拢。 |

## 从工程导出

从仓库根目录运行。按[制作环境](../../../docs/构建发布/开发环境.md)准备 PowerShell 7.4、PSD2Live 3.11.0、Temurin 25、Kotlin 2.4.10 和 Node.js。模块路径提供 `@napi-rs/canvas` 0.1.100 和 `pngjs` 7.0.0。影片使用 FFmpeg 8.1 编码为无声 H.264。

```powershell
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Export.ps1 -Reference
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Adventure/Build.ps1 compile
# 只在首次建模时运行 make。已有手工编辑的工程直接运行 check 和 export。
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Adventure/Build.ps1 make
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Adventure/Build.ps1 check
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Adventure/Build.ps1 export
node tools/Build/ColumbinaPortrait/Adventure/CheckIdle.cjs
node tools/Build/ColumbinaPortrait/Sprites.cjs
node tools/Build/ColumbinaPortrait/Ripples.cjs
```

[备战导出](Export.ps1)只复制已有的 P04 文件。修改备战原生工程后，先按本机 `Columbina/README.md` 重新导出 Cubism。加 `-Reference` 会以游戏 Cubism Core 核对原生姿势和导出结果。两份工程的 `reviewOnly` 让通用批处理跳过它们。

冒险工程位于 `相关资源工程/live2D制作/Columbina-Adventure`。首次运行会从原图建立输入副本。换原画时同步核对 `assets/source/Columbina-Adventure.png`、各部件切线和关节位置。确需重建时先备份分层源及工程，再用 `make -ReplaceExisting`。冒险待机有 33 层、32 根骨骼、46 条轨道。以 60 Hz 渲染 360 帧，每五帧取一张生成 384 × 384 的待机。查看双臂展开与抬腿时的遮挡，重点看发丝边缘、手指、交叠的膝盖、脚踝缎带和月弧。

## 引力涟漪和组包

[潮汐效果](Tide.cjs)由胸前月饰、弧面亮色、漂浮水珠与脚边水纹组成。以角色本人的引力涟漪是否大于零切换。每张待机有 20 个显隐阶段，使用共用[图块编码器](../LoneerPortrait/FrameTiles.cjs)。四张强化定姿各自确定月饰与脚尖位置。攻击时避开发裙和指尖水线，技能时保留月翼的羽片层次，防御时把月饰光限制在交腕下方。在倒影场景中，宿主按纹理首次透明边界定位倒影。所有强化画面透明度大于 0.1 的最后一行统一为 312，普通待机允许脚尖起伏。

```powershell
pwsh -NoProfile -File tools/Build/ColumbinaPortrait/Sync.ps1
pwsh -NoProfile -File tools/Test/Test.ps1 -Case portrait,experience,live2d,columbina,unity-resources -DesktopSession
node tools/Build/ColumbinaPortrait/Preview.cjs
```

同步仅更新本皮肤清单中的 91 个资源及 `MoonTideAssets.cs`。更换定姿或水纹后，核对动作图和 Unity 纹理样本再更新对应摘要。常规 `live2d` 校验读取包内模型。[预览](Preview.cjs)先比对正式目录和包内的八份定姿，再读包内图片绘制常态与引力涟漪对照图 `Gestures.png`。影片使用[回放脚本](Trace.ps1)设置层数和姿势时点，由包内 Core 计算阶段并核对像素。加 `--stills` 只生成静帧。输出放在冒险工程的 `preview/` 下。进游戏后按[手验清单](../../../docs/测试/按需测试.md)检查实际节奏和倒影。
