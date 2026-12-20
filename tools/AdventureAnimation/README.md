# 乌娜的冒险动作工作台

这套工具从乌娜独立的冒险形象制作动作。所有审片文件都在本地，和备战大图、原有“输出”、游戏资源、安装包分开。解压离线包后双击根目录的 `index.html` 即可看成片，无需安装制作工具。工程目录以下都相对仓库根目录或离线包的解压根目录。

## R02 攻击原画审片

R02 单独研究乌娜攻击的五张关键原画。打开 `相关资源工程/live2D制作/Wuna-Adventure/动作审片/R02/index.html`。这些原画尚未绑定，使用 [原画审片工具](Keys/Proof.cjs) 和 [双窗检查](Keys/Check.cjs)。下面的 PSD2Live 工作流用于 R01 及同类工程。

如需重排 R02，请先复制版本文件夹，修改副本内的 `Plan.json`。以下命令的第一个路径参数指向副本，生成时会刷新其中的页面、动图、分镜和缩小帧。保留原画与参照。命令依赖下文的 Node 模块和 FFmpeg。

```powershell
node tools/AdventureAnimation/Keys/Proof.cjs build/AdventureAnimation/Wuna/KeysCopy D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe
node tools/AdventureAnimation/Keys/Check.cjs build/AdventureAnimation/Wuna/KeysCopy build/AdventureAnimation/Wuna
```

## R01 原生工程审片

打开 `相关资源工程/live2D制作/Wuna-Adventure/动作审片/R01/index.html`。左窗逐帧预览，右窗可选定姿、本体、原尺寸或待机起点。空格暂停或播放，左右键逐帧，数字 1 至 5 切换动作。先用原速看动作能否辨认，再用四分之一速关闭“附加特效”，检查手腕、发梢和衣袖。开“落脚线”查脚底，切换雾白背景查透明边，镜像仅影响预览。

|动作|工程时间轴|帧数|采样|时长|建议看哪一帧|
|---|---|---:|---:|---:|---|
|托莲 · 待机|AdventureIdle|72|12 帧/秒|6 秒|第 32 帧看托莲位置，末尾衔接开头|
|破晓 · 攻击|Attack|6|20 帧/秒|0.30 秒|第 4 帧伸臂，第 5 帧出光，第 6 帧收势|
|白曜 · 施法|Skill|8|20 帧/秒|0.40 秒|第 3 帧闭眼，第 6 帧抬掌并展开日轮|
|失衡 · 受击|Hit|3|20 帧/秒|0.15 秒|第 1 帧向后失衡，检查亮点在迎击侧|
|日冕 · 格挡|Defend|4|20 帧/秒|0.20 秒|第 2 帧竖掌成盾，检查指尖与背后日轮|

只循环待机。页面开启“接待机”会在一次动作结束后多停 10 个时间轴刻度，再切回短暂待机，方便对照。关闭后从头重复选中动作。20 秒短片 `Wuna.mp4` 依次展示待机和四个动作，用“末帧定格”标出为观察收势额外停留的时间。两种预览均未模拟游戏镜头、位移、倍速或技能触发。动作名称为审片用名。

## 如何改动作

1. 保留 `相关资源工程/live2D制作/Wuna-Adventure/model/Wuna-Adventure-P02.psd2live` 和同名 PSD。通过 [Wuna.json](Wuna.json) 核对两份输入的 SHA-256。每次从 P02 制作都保留原有 40 层、32 根骨骼和 72 个待机采样，拓展关节的旋转范围，并增加“火莲离手”“托莲侧后发接肩”“立掌收袖”三个控制参数。
2. 批量改姿势时，编辑 [Wuna.json](Wuna.json) 对应动作的通道。每个数对应一张交付帧。先定重心、腰胸和头，再调两臂、手腕、视线与火莲。[Timeline.kt](Timeline.kt) 在每秒 60 个刻度上插值，计算发束、袖口与衣摆的滞后。[PoseRig.kt](PoseRig.kt) 维护关节范围和抬臂遮挡。用 `Draft` 试做，满意后用 `Create` 写入新版本。
3. 单独精修时，在 `动作审片` 下新建一个工作编号，例如 `R80/model`。将 `R01/model/Wuna.psd2live` 复制进去，在 PSD2Live 3.11.0 编辑该副本并保存。保持五条时间轴的名称、时长、图层结构和待机不变。用 `Render` 从 R80 创建 R04，会保留已编辑的原生时间轴。原生修改不会自动写回 Wuna.json，之后继续沿这个工程迭代。
4. 原生工程包含人物、火莲与其内置光效。独立的攻击光束、施法弧光、受击火星和格挡盾由 [Effects.cjs](Effects.cjs) 读取逐帧锚点绘制。只改附加特效时也可用 `Render`。修改动作长度时须同步修改时序、特效和检查，当前工具按表格固定帧数。
5. 用 `Verify` 重新编译骨骼并逐帧比对。核对待机闭环、各层网格朝向、固定脚底、重复帧、画布边缘、合成结果、视频和清单。`-Browser` 增加离线浏览器检查，样张写入 `build/AdventureAnimation/Wuna`。工具或版本内容变化会造成清单不匹配。复查历史版本时使用该版离线包内的工具和输入。

在根目录用 PowerShell 7.4 或以上执行。下面是独立示例。编号不重复使用，`Draft` 只刷新 `build/AdventureAnimation/Wuna/Draft`。

```powershell
pwsh -NoProfile -File tools/AdventureAnimation/Build.ps1 -Task Draft -Browser
pwsh -NoProfile -File tools/AdventureAnimation/Build.ps1 -Task Create -Revision R03
pwsh -NoProfile -File tools/AdventureAnimation/Build.ps1 -Task Render -FromRevision R80 -Revision R04
pwsh -NoProfile -File tools/AdventureAnimation/Build.ps1 -Task Verify -Revision R01 -Browser
pwsh -NoProfile -File tools/AdventureAnimation/Pack.ps1 -Revision R03
```

`Create` 和 `Render` 遇到已有目标会停止。失败的输出留作排查，下次选新编号。`Pack.ps1` 先回验，再在版本目录旁生成同编号 GIF 和 ZIP。压缩包保留双份 P02 输入、动作工程、帧、短片、审片页与制作脚本。避免把手工修改仅存在草稿或生成的 PNG 中。

## 文件与坐标

|版本内位置|用途|
|---|---|
|`model/Wuna.psd2live`|含原始 PSD 的可编辑动作工程|
|`raw/动作/0.png`、`Anchors.csv`|1024 × 1024 原生渲染，帧序从 0 起。锚点记录火莲、手掌、眉心与胸前的画布坐标|
|`body/动作/frame_0001.png`|带透明边的 384 × 384 人物帧。按预乘透明度缩至 256 × 256，四边各留 64 像素|
|`effects/动作`、`sprites/动作`|21 张独立特效和全部 93 张透明合成帧，帧序从 1 起。每组的 config.json 只记录审片采样建议|
|`compact/Idle`|待机中央 256 × 256 的透明备份，不裁战斗特效|
|`Bounds.csv`、`Meshes.csv`|每帧人物与合成边界、各层最小有向三角形面积比。人物脚底最下行 y=312|
|`Wuna.png`、`Board.png`、`sheets`|五个定姿、无附加特效分帧、各战斗动作分镜|
|`Review.json`|本次审片文件和生成工具的摘要，标明仅用于审片|

## 制作环境

沿用开发机本地安装。默认工具根为 `D:\ThirdLibrary`，可用 `-Library` 指定同样布局的其他路径。所有软件和字体均在本地调用，不随动作包分发。

|依赖|用途和范围|
|---|---|
|PSD2Live 3.11.0、Temurin 25.0.5.1+2、Gradle 缓存的 Kotlin 2.4.10|工程读写、离线渲染和编译。沿用已有 PSD2Live 工程的许可边界，Temurin 采用 GPLv2 + Classpath Exception，Kotlin 为 Apache-2.0。工具依赖此版 PSD2Live 内部接口|
|Node.js 26.13.1、@napi-rs/canvas 0.1.100|MIT，程序特效与审片图。用 PATH 解析 node，用 NODE_PATH 或开发机已有 Node 模块目录解析 canvas|
|FFmpeg 8.1 essentials 与 ffprobe|本机 GPLv3+ 构建，编码静音 H.264 短片、GIF 和读取视频信息|
|Playwright 1.62.1、Chrome|可选。Playwright 为 Apache-2.0，Chrome 使用本机安装，可通过 CHROME 指定路径|
|微软雅黑、楷体、Georgia|只用本机字体绘制审片文字|

这套关节权重、图层名、锚点和光效针对乌娜。后续角色能复用审片与导出方法，需单独核对其冒险原画、骨骼和招式。
