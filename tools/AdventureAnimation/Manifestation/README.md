# 乌娜「碎镜烛火」· 圣冕显化

[打开 R05 审片页](../../../相关资源工程/live2D制作/Wuna-Adventure/动作审片/R05/index.html) · [完整演出](../../../相关资源工程/live2D制作/Wuna-Adventure/动作审片/R05/Manifestation.mp4) · [显化待机](../../../相关资源工程/live2D制作/Wuna-Adventure/动作审片/R05/CrownedIdle.mp4) · [人物工程](../../../相关资源工程/live2D制作/Wuna-Adventure/动作审片/R05/Sun.psd2live)

首轮离线动作样片。展翼时有短暂强光，页面默认暂停。点击画面开始，空格暂停，左右键逐帧，F 全屏。「人物动作」沿用相同的画幅、时钟和升降，保留模型原有的掌心火莲，移除外加特效与布景。切页时可以在同一时刻比较手、头和两只靴子的位置。显化待机从独立循环的第一帧开始。

| 正片时间 | 动作 |
| --- | --- |
| 0 至 1.5 秒 | 原待机托莲，视线移向掌心 |
| 1.5 至 3.5 秒 | 伸手引光至胸针，两道光线沿脸侧上升，日轮让位，冠冕合拢并展翼 |
| 3.5 至 9.5 秒 | 腾空循环，双腿前后错开，翼尖有滞后，掌心与圣冕相继发光 |
| 9.5 至 12 秒 | 羽片散去，日轮复现，双脚回到原地 |

五枚晶体用于表现冠冕的造型。演出时点与发光节拍供审片使用，未绑定战斗状态、层数或等阶。画面无声，未修改皮肤、游戏数据、战斗时钟或卡牌 CG。

## 制作原件

- [Solar.kt](Solar.kt) 在 P02 冒险角色的骨骼和网格上增加两腿腾空、日轮隐现、服饰与眼部受光。独立工程 `Sun.psd2live` 内嵌原分层 PSD。保留 `AdventureIdle`，增加 `Coronation` 和 `CrownedIdle` 两条可编辑时间轴。人物动作每秒 60 个刻度，闭环末键只用于编辑与核对。
- [Scene.cjs](Scene.cjs) 控制舞台中的整体悬浮高度和镜头。头部、掌心、火莲、眼睛与胸针按重开模型得到的网格位移定位。[Wings.cjs](Wings.cjs) 绘制两翼和羽尖流焰，[Radiance.cjs](Radiance.cjs) 绘制圣冕、授冕光线、前后光带和余烬。这些图层在制作端合成，在 PSD2Live 中只显示角色本体。
- [World.cjs](World.cjs) 从项目内 `Terrias/Resources/Media/Scenery` 的灼焰天幕、月域与废墟图层制作离线背景，加上石台、投影与倒影。未使用参考视频中的图像。
- 制作工具与本机安装沿用[冒险动作工作台](../README.md#制作环境)。离线审片只需浏览器和同目录的三段 MP4、封面及 `index.html`。

## 重新生成

在仓库根目录运行。输出位于 `build/AdventureAnimation/Wuna/Manifestation`，可以清空重建。新版本另存至独立的审片目录，避免覆盖已编辑的工程。默认从 `相关资源工程/live2D制作/Wuna-Adventure/model/Wuna-Adventure-P02.psd2live` 和同名 PSD 取原始输入。

```powershell
pwsh -NoProfile -File tools/AdventureAnimation/Manifestation/Build.ps1 -Task All
```

从已保存的本体工程重渲染时用下列命令。保留角色层名、三条时间轴的原有长度和采样率。只改外部特效时，已有完整 720 帧和锚点就可以直接执行 `Film`。

```powershell
$tool='tools/AdventureAnimation/Manifestation/Build.ps1'
$model='相关资源工程/live2D制作/Wuna-Adventure/动作审片/R05/Sun.psd2live'
pwsh -NoProfile -File $tool -Task Body -Model $model
pwsh -NoProfile -File $tool -Task Film
pwsh -NoProfile -File $tool -Task Check
```

先执行 `Pose` 再执行 `Look`，在 `Proof` 子目录查看代表姿态。这批帧独立于完整成片。每次交付前用 `Body` 重建全段再执行 `Film`，或直接运行 `All`。浏览器检查用本机 Playwright 与 Chrome，截图保存在构建目录。
