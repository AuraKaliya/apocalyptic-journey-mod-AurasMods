# 奥莉米娅「鎏金邀约」制作与导出

[皮肤声明](../../../src/Mods/Terrias/Presentation/OlimyaPortrait.cs)使用 `Terrias/Skin.Olimya.Invitation`。备战沿用「黄金露台」P03，冒险另做交叠双臂的像素人物。常规组包直接使用[随包文件](../../../src/resource/Terrias/Resources/Characters/Olimya/Skins/Invitation)，无需本地制作工程。

| 用途 | 来源 |
| --- | --- |
| 备战与海报 | 本机 `相关资源工程/live2D制作/Olimya/model/Olimya-Scene.psd2live`，2848 × 1602，12 秒 `GoldenLetterIdle`。 |
| 状态、选角与头像 | 同目录的 `Olimya.psd2live` 输出独立人物，沿用原职业的图标轮廓。 |
| 冒险待机 | [原画](../../../src/resource/Terrias/GUI/Masters/Olimya/Invitation/Idle.png)、[拆件](Adventure/Plates.kt)、[骨骼](Adventure/Bones.kt)和[待机曲线](Adventure/Motion.kt)。本机工作目录为 `相关资源工程/live2D制作/Olimya-Adventure`。 |
| 攻击、技能、防御、受击 | [四张 1254 × 1254 透明原稿](../../../src/resource/Terrias/GUI/Masters/Olimya/Invitation)由 image_gen 参照冒险原画绘制，保留[生成记录](../../../src/resource/Terrias/GUI/Masters/Olimya/Invitation/Prompts.json)。 |

## 制作

从仓库根目录运行。按[立绘制作环境](../../../docs/构建发布/开发环境.md)准备 PowerShell 7.4、PSD2Live 3.11.0、Temurin 25、Kotlin 2.4.10 和 Node.js。用模块路径或 `NODE_PATH` 提供 `@napi-rs/canvas` 0.1.100 和 `pngjs` 7.0.0。仅预览影片需要 FFmpeg 8.1，输出无声 H.264。工具、原稿和审片文件均不随包分发。

```powershell
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Export.ps1 -Reference -Preview
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Adventure/Build.ps1 compile
# 仅首次建模执行 make。保留已有工程时跳过这一行。
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Adventure/Build.ps1 make
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Adventure/Build.ps1 check
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Adventure/Build.ps1 export
node tools/Build/OlimyaPortrait/Adventure/CheckIdle.cjs
node tools/Build/OlimyaPortrait/Sprites.cjs
node tools/Build/OlimyaPortrait/Butterflies.cjs
```

[场景导出器](../WunaPortrait/Export.kt)读取 P03，按材质校正 48 个滤色网格，保留六个金蝶网格的颜色变化。模型使用单张图集，左右眼白分别为 `ArtMeshLayer5` 和 `ArtMeshLayer10`。[布局](GameEntry.json)以 1920 × 1080 为参照，整图缩放 0.63，偏移 (−54, −31)，保留完整画布。感应区以原图左上角为原点，从 (1008, 8) 起，宽 832、高 1248。预览输出到本机 `Olimya/preview/Olimya-Invitation-Cubism.mp4`。

[冒险构建](Adventure/Build.ps1)与洛奈尔共用[工程读写和导出](../LoneerPortrait/Adventure/Build.ps1)，首次从原画初始化 `assets/source/Olimya-Adventure.png`。更换原画时核对本地副本。要重新拆件和绑定，先备份手工修改，再用 `make -ReplaceExisting`。工程包含 37 层、29 根骨骼、50 条曲线。重开工程检查闭眼、双手交叠、星空内衬、重心和循环接缝。用本机 `Review.cmd` 查看局部。两侧鬓发在肩膀之前，袖口深色描边随手臂运动。抬眼早于下巴，微笑、指尖和发尾错时收住。重画轮廓时，留意右鬓发与手指之间的底色，以及左侧卷发离开肘部后露出的隐藏面。

`export` 生成 360 帧 1024 × 1024 制作稿，每五帧取一张，按透明度加权缩小至四分之一，放在 384 × 384 画布的 (64, 62)。`输出/Actor.png` 来自备战的独立人物，`输出/Idle` 有 72 张冒险帧。[动作脚本](Sprites.cjs)按五分之一缩放战斗原稿，各姿势单独设置水平重心和鞋底末行。支撑脚统一落在第 312 行，从零计数。[全帧检查](Adventure/CheckIdle.cjs)核对发袖交界、肘边色块、鞋底与回环前后的轮廓变化。

[局部光效](Highlights.cjs)分别补充掷币轨迹、点金法印、伞缘和受击碎片。普通动作和蝶群形态共用脸、手、腿的保护区域，核对原图不透明度至少为 240 的像素以及整个靴底区域。更换姿势时同时复核各区域的坐标。

[蝶群绘制](Gilding.cjs)逐帧跟踪胸针，四个动作各有独立的金蝶位置。完整显现后按每只蝶的大小检测蝶身周围与人物轮廓的间距。金线先按衣摆位置限制区域，再按颜色提亮。[蝶群导出](Butterflies.cjs)将 72 帧待机各绘制 20 个显隐阶段，再用[共享图块写入器](../LoneerPortrait/FrameTiles.cjs)生成 RFA2。四张定姿分别导出完整形态。触发读取本人战斗中的伪金是否大于零，沿用 Core 的状态外观播放逻辑。

## 同步和复核

确认 `build/OlimyaPortrait/publish/Skins/Invitation` 后运行下列命令。[同步脚本](Sync.ps1)只处理[产品清单](../../../src/Mods/Terrias/Package/Product.json)的 91 个具名资源及 [InvitationAssets.cs](../../../src/Mods/Terrias/Presentation/InvitationAssets.cs)。修改已发布资源时按改动范围调整 `VersionFor`，将冒险动作与备战、头像的版本分开。核对[随包检查](../../Verification/Test-ExperiencePackage.ps1)和 [Unity 检查](../../../src/resource/UnityProject/Assets/Editor/MediaResourceChecks.cs)引用的摘要。Unity 分别检查从零计数的第 0 帧第 10、20 阶段及第 71 帧第 20 阶段，按纹理顺序逐帧取 RGBA 摘要。

```powershell
pwsh -NoProfile -File tools/Build/OlimyaPortrait/Sync.ps1
pwsh -NoProfile -File tools/Test/Test.ps1 -Case portrait,experience,live2d,olimya,unity-resources -DesktopSession
python -B tools/Verification/Test-WunaPortrait.py --invitation --reference build/OlimyaPortrait/publish/poses.bin
node tools/Build/OlimyaPortrait/Preview.cjs
```

模型参照文件必须与当前导出同批生成。[预览](Preview.cjs)读取正式帧和过渡文件，[回放脚本](Trace.ps1)提供伪金变化及动作时点，使用包内 Core 计算过渡进度并核对解码像素。加 `--stills` 只重绘对照图。预览输出到本机 `Olimya-Adventure/preview`，游戏中的实际节拍、鼠标感应和镜头仍按[实机清单](../../../docs/测试/按需测试.md)检查。
