# 技能与卡牌 CG 离线工作台

[流程与接入边界](../../docs/GUI/架构/CG创作与演出.md) · [制作技能](../../.codex/skills/aura-create-cinematics/SKILL.md)

从仓库根目录运行。先确认提供者、用途、三项声明及审片状态。制作命令从 `GUI/Masters/SkillCinematics` 读可编辑原件，只把影片、核验结果和中间帧写入 `build`。不启动游戏、不调用在线推理，也不注册发布资源。

## 环境

|开发工具|用处与版本|来源和分发|
|---|---|---|
|Node.js 26、@napi-rs/canvas 0.1.100|计划与程序特效|沿用本机 Node 环境，canvas 为 MIT。Playwright 1.62.1 为 Apache-2.0，仅离线查审片页。|
|Blender 5.2.5、FFmpeg 8.1 essentials|场景、渲染、解码、合成和审片转码|沿用本机安装，分别遵守 Blender GPL 及该 FFmpeg 构建的许可。|
|PSD2Live 3.11.0、Temurin 25.0.5、Kotlin 2.4.10|导出单次动作和分层渲染|复用原工程工具链。按 PSD2Live 随附的 GPL 和 Cubism 专有组件许可分开处理。探针只读取开发机游戏自带动态库。|
|[SAM 2.1 Hiera Tiny](https://huggingface.co/facebook/sam2.1-hiera-tiny)、Transformers 5.14.1|静图轮廓评估和逐帧遮罩跟踪|模型卡标明 Apache-2.0。使用本地目录 HieraTiny-de431c。|
|[ComfyUI v0.49.0](https://github.com/Comfy-Org/ComfyUI/tree/v0.49.0)、[Wan 2.2 TI2V 5B](https://huggingface.co/Comfy-Org/Wan_2.2_ComfyUI_Repackaged)|可选的离线图生视频试验|推理代码 GPL-3.0，模型卡标明 Apache-2.0。Python 3.13.9 独立环境，PyTorch 2.12.0+cu130、torchvision 0.27.0+cu130。|

以上均为开发侧依赖，不随 MOD 发布。创作底图、分层源件、工程、审片和试验产物同样不进入产品包。两张新图的创作说明分别在[神选](../../src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Prompt.txt)和[日蚀](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Prompt.txt)。参考链接只作构图研究。

## 原画与动作分镜

【炽冕崩落】沿用[原画与材质](#卡牌原画与冲击对照)，动态版见[卡牌动态审片](#卡牌动态审片)。原分镜入口是 [神选](../../src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Direction/Board.json)、[炽冕崩落](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Direction/Board.json)、[晨星祈愿](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Prayer/Direction/Board.json)。同目录的 `Origins.json` 保存底图与修订依据。角色换皮时按形态另选身份与衣饰。保持原画、分镜演示、模型输入与后续游戏合成分离。

```powershell
$env:TEMP=$env:TMP=[IO.Directory]::CreateDirectory("$PWD/build/.tmp").FullName
$env:NODE_PATH="$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules"
$python='D:/ThirdLibrary/AuraCinematics/2026.12/Scripts/python.exe'
node tools/Cinematics/Direction.cjs
node tools/Cinematics/CheckDirection.cjs
```

在 `build/gui/SkillCinematics/Direction/index.html` 用方向键切换姿态，点大图看原尺寸。神选提供分镜效果、无牌阵原画及手臂动作对照。所有观看者共用一套牌背演出，审片和合成均不读取实际卡牌数据。晨星祈愿的六张画面保留开阔天空。`Direction/Studies` 只存姿势参考和修订前的原稿，不能用作 H3 引导帧。表格起止时间是设计节拍，H3 按每秒 24 帧读取段内代表时刻。输出计划和浏览器核验在 `build/reports/SkillCinematics/Direction`。改图或改分镜后先重新生成页面并复核，得到确认再做成片。

单手贯穿的镜头在 `Board.json` 写 `continuousHand`，按角色自身填 `left` 或 `right`。H3 将它写入整段动作约束。可选的 `armCrop` 用左上角横纵坐标、宽和高占原画的比例指定共同取景范围，生成无独立特效的动作对照图。选区应包含全程的肩、肘、腕及持物点。看图按[动作复核步骤](../../.codex/skills/aura-create-cinematics/SKILL.md#人物动作预演与逐格复核)执行。双手配合或中途交接时省去单手约束，逐拍说明各手分工。

神选的 `focus` 在展掌格指向棱晶中心，在选择格指向金边牌背中心，在收势格指向余光起点。改画后重标这些点，检查连接线、遮挡和牌阵边距。先生成审片页，再做下文的编辑器回读。`CheckStudio.py` 核对三套神选配方的参考图和各引导帧与审片页原画的摘要。页面和配方检查均无法判别画中的手侧。

### H3 进阶工作流

基础环境见[本机工作流](#minimax-h3-本机工作流)。[精修清单](Finish.json)单独锁定 H3 Fun ControlNet Union 和 SeedVR2 3B INT8 及 VAE。当前 ComfyUI 模板采用 [Union 原版](https://huggingface.co/alibaba-pai/MiniMax-H3-Fun-Controlnet-Union)，按 MiniMax H3 社区许可使用。[SeedVR2 权重](https://huggingface.co/Comfy-Org/SeedVR2)标记为 Apache-2.0。均用于本地制作，不随游戏分发。只在缺少对应权重时运行下载工具。

```powershell
& $python -I -B tools/Cinematics/DownloadH3.py --pack control
& $python -I -B tools/Cinematics/DownloadH3.py --pack seed
```

双击 [Start-Studio.cmd](Start-Studio.cmd) 进入分镜工作流。[Start-H3.cmd](Start-H3.cmd) 只提供基础实验环境。Studio 会核验基础权重和两个精修包，即使仅打开其中一种配方也需备齐。本机监听地址为 127.0.0.1，模型离线加载。批处理与编辑器共用互斥锁。以下分别为浏览器回读验证和交互编辑。无任务名不会提交推理任务。

```powershell
& $python -I -B tools/Cinematics/H3.py --studio --browser
& $python -I -B tools/Cinematics/H3.py --studio --serve --open
```

工作流侧栏搜索 `Aura-Studio`。以 `build/Cinematics/H3/Studio.json` 索引为准。已编辑的同名文件会保留，新版加摘要后缀。按项目保管自己的可编辑副本。不要在临时预览目录保留原片。编辑器的运行按钮会实际提交，分镜确认前只打开检查。三种预设都取同一参考顺序、分时提示与镜头时长。

|预设|参数|用途|
|---|---|---|
|draft|512×288，Ref2VA Turbo 4 步|先看握持与受力。首尾帧试验用 FL2VA Turbo 8 步。|
|preview|1024×576，常规 20 步|复查脸型、服装和道具。|
|master|1344×768，常规 24 步|评估细节和渲染预算，检查画幅和裁切。|

[配方编排](H3Studio.py)把参考内容和引导时点分开，按 [H3 提示指南](https://github.com/MiniMax-AI/MiniMax-H3/tree/main/skills/h3-prompt-writing)区分主体、意图、保留项、分时动作、环境声音与配乐。载入多张参考图后串接 Add Guide。每个节点读取同一原始 latent，正向条件逐段传递。多时点可引用同一画面。按 `17n+5` 补足最短片长，尾部保持，再按设计时长剪辑。若要留前后余量，先在编辑副本标记入点，再同步平移姿态和声音。动作参考在编辑器接 LoadVideo → GetVideoComponents → ref_video_0，提示中明确 `<Video 1>` 只传递动作。避免导入无权使用的参考画面和声音。

### 两秒演出

既有三段试片位于 `build/gui/SkillCinematics/Performance/index.html`。每段 48 帧，每秒 24 帧。按[短镜头表](ShortTakes.json)从确认过的姿态起拍，[演出表](Performance.json)定义最终剪辑、节拍和说明。每个节拍依次指定代号、名称、缩略图所用帧号和可选的实际起点。编号从 0 计。起点可以早于缩略图，例如对照用的旧王冠试片第 14 帧开始崩碎，第 16 帧的碎晶最易辨认。

沿用上文环境、分镜回读和本机 H3 权重。若已有同版三维渲染、H3 原片、请求和工作台输出，直接运行剪辑与检查即可。下列拍摄命令只供没有同名批次时使用。补拍改用新标签并回看实际取帧。原片、动作与演出都仅供离线审片。

```powershell
$env:BLENDER_USER_CONFIG="$PWD/build/Cinematics/Blender"
& 'D:/Blender/blender.exe' -b --factory-startup --disable-autoexec --python-exit-code 1 --python tools/Cinematics/PrismCrown.py -- --render --cpu
$hd=@('--studio','--draft','--width','1024','--height','576')
& $python -I -B tools/Cinematics/H3.py @hd --label Quiet01 --seed 64387 AmiliaEase
& $python -I -B tools/Cinematics/H3.py @hd --label Quiet02 --seed 19694 AmiliaGlance
& $python -I -B tools/Cinematics/H3.py @hd --label Grace01 --seed 47261 PrayerUnfold
& $python -I -B tools/Cinematics/H3.py @hd --label Prism01 --seed 32518 PrayerAscend
& $python -I -B tools/Cinematics/H3.py @hd --label Prism02 --seed 32518 CrownRush
```

[三维原件](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Direction/Crystal.blend)保存五个主冠齿、赤核和碎晶的真实轨迹。[三维脚本](PrismCrown.py)只在后台进程运行。`--probe 8 12 14 32` 试算程序几何，`--author` 只允许新建原件。`--render` 读取已保存的工程，使用独立目录核对整批 RGBA 后交给 H3。同一机位的 48 帧补尾到 56 帧供模型参考，前 48 帧与三维断面按原帧号合成。更改原件需重做渲染和对应 H3 拍摄。

```powershell
& $python -I -B tools/Cinematics/Performance.py
node tools/Cinematics/CheckActing.cjs --performance
& $python -I -B tools/Cinematics/CheckPerformance.py
```

[剪辑](Performance.py)读取回执和引导图，[合成](Performance.cjs)独立生成五张装饰牌背、祈愿反光与王冠冲击。制作诊断时可核对同一时点的动作与合成。先复核主动作，再看演出。浏览器核验页面、切换、缩略图与播放时点，[专项检查](CheckPerformance.py)核对影片、输入、边距、反相范围、停顿和退场。数字帧与回执在 `build/reports/SkillCinematics/Performance`。合成审查需另查实际观感。

### 角色技能精修与合成

角色技能独立使用 [精修与合成](Skills.py)，入口在 `build/gui/SkillCinematics/Skills/index.html`。两秒原剪辑和无特效动作沿用 `Performance`，核对的是该次实际影片与角色来源。保留同一套公开演出。此分支只接收角色技能，不会创建卡牌任务。

1. 确认上轮动作前，分别用 `& $python -I -B tools/Cinematics/Quality.py Amilia --screening` 和同样的 `Prayer` 命令，在 `build/reports/SkillCinematics/Performance` 生成 `<角色>.blank.json`。已有同版审查时沿用原记录。独立审查先看仅动作，再看演出。按实际意见填写 `raw` 的审查者、可读性、独立特效是否已关和各硬缺陷，再填 `screening.reviewer`、`screening.notes`。另存为 `<角色>.review.json`，保留剪辑和影片摘要。此时精修成片的 `final` 仍为空。
2. 沿用上面的 Python、Node 和临时目录环境。确认过的动作保留原来 48 帧。只有新拍或变更源片时才运行第一条命令，换用新标签。复用同版精修仅需从第二条命令开始。单独补拍某人时只列该人，在合成命令以 `--amilia` 或 `--prayer` 覆盖这位角色的标签。批次资料位于 `build/reports/SkillCinematics/H3/Studio/Restores`。

```powershell
& $python -I -B tools/Cinematics/H3.py --studio --restore --label Skills01 Amilia Prayer
& $python -I -B tools/Cinematics/Skills.py --label Skills01
node tools/Cinematics/CheckSkills.cjs
& $python -I -B tools/Cinematics/CheckSkills.py
```

3. SeedVR2 将 1024×576 的底片连续精修到 1536×864，使用 21 帧时间窗口、2 个潜空间帧重叠，合并后再解码。[光源与饰物轨迹](Skills.json)按原画面坐标和从零起算的帧号标注。[合成器](Skills.cjs)保留原片的轮廓与饰物，按轨迹添加反光和装饰牌背。减弱版保留人物节奏，牌背在落点淡入。两支静音，H3 生成的声音单独留在制作端。这个步骤沿用已经确认的动作片，不能代替正式候选的常规采样对照。
4. 在页内切换仅动作、精修前动作、完整演出、上版演出和减弱动效。非 16:9 在页内从外缘柔化延展，MP4 保留完整原幅。画面比较按各自相同帧号进行。浏览器核对播放暂停、单步、全屏、减弱入口及四种比例，专项检查再解码核对时长、位置、选中时点与星光。
5. 结果在 `build/reports/SkillCinematics/Skills`。独立审查者先看 `-Action` 再看两种合成，按实际结论将 `<角色>.blank.json` 另存为 `<角色>.review.json`，填写 `raw`、`final`。四比例评分仅针对离线样片。最后运行 `& $python -I -B tools/Cinematics/CheckSkills.py --review`，校验逐项分数、缺陷、减弱版、画幅、页面和剪辑版本。实机另验。

### 卡牌原画与冲击对照

[制作设计](../../docs/GUI/架构/卡牌使用CG制作.md) · [原画、参考关系与提示](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Impact/Artwork.json) · [静态材质工程](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Impact/CrownStudy.blend)

【炽冕崩落】独立使用 `Crown/Impact`。只从 `Shot.json` 取身份、原件路径、凭据和分支语义。旧环境、动作、时长与合成参数不参与新稿。十幅生成原画按参考关系保存，`Descent.png` 为全冠定妆，`Fall.png` 为起手。材质绘画稿见 `Surfaces.png`，三维结构查 `Alloys.png`。后者单独建模，不能当成整冠动画渲染。

在上文的 Node 环境中，先用 [Blender 后台脚本](CrownMaterials.py)重开源件复渲，再生成[离线审阅页](CrownImpact.cjs)并跑[页面核对](CheckCrownImpact.cjs)。

```powershell
$env:TEMP=$env:TMP=[IO.Directory]::CreateDirectory("$PWD/build/.tmp").FullName
$env:NODE_PATH="$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules"
$env:FFMPEG='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe'
$env:BLENDER_USER_CONFIG="$PWD/build/Cinematics/Blender"
& 'D:/Blender/blender.exe' -b --factory-startup --disable-autoexec --python-exit-code 1 --python tools/Cinematics/CrownMaterials.py --
node tools/Cinematics/CrownImpact.cjs
node tools/Cinematics/CheckCrownImpact.cjs --require-reopen
```

- 默认只读保存的工程并输出 `Reopened.png`，没有可用显卡时可在最后的 `--` 后追加 `--cpu`。仅创建全新材质工程才用 `--author`，已有原件时拒绝覆盖。`--proof` 根据脚本另出低采样样张，不替代重开检查。未复渲时可省略 `--require-reopen` 只验页面。若工作区已有旧复渲图，先按当前原件刷新它。改材质或画稿后要更新原件与清单摘要并重新确认。
- 打开 `build/gui/SkillCinematics/Impact/index.html`。首页用方向键切换五个姿态，材质页可换透明格和浅底，冲击页可直接拖动图片或操作滑杆。全屏沿用所选画幅。地址末尾可追加 `#art`、`#metal`、`#rift`、`#burst`、`#compare`、`#legacy`。页面只展示静帧，无自动播放，原图链接打开完整文件。
- 旧版基准只用于离线研究。读取原 MOD 注册和 37 张素材，按 16∶9 居中取样，固定暗底按显示 RGB 近似默认材质叠加。选取十张分别保留源图、抠黑、遮罩反相及屏幕层。[旧包方形素材](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Reference/Original.webm)单独抽取第 8 张。前次试片只有在本地存在且摘要匹配时才出现。后两项均为素材取帧，不带游戏 UI。
- [浏览器检查](CheckCrownImpact.cjs)可用环境变量 `CHROME` 指定浏览器。报告在 `build/reports/SkillCinematics/Impact`，`Legacy.json` 记每张源图及运算参数，`Review.json` 记原件、页面和复渲读数，`Browser.json` 记裁切、对照和反例。先查摘要再看实际截图。生成目录中的样张和代码都不能代替源件。不要把浏览器估算的取景写成游戏实测。

### 卡牌动态审片

本节仅生成离线对照。参考[设计与选择标准](../../docs/GUI/架构/卡牌使用CG制作.md#动态对照)、[试片声明](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Motion/Takes.json)和[可编辑的破碎工程](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Motion/Collapse.blend)。试片不进入正式包。

先执行上节的 `CrownImpact.cjs` 重建原版参考，再从仓库根目录运行以下命令。复用现有 Python、PyTorch、Blender、FFmpeg、Node 与 Playwright 环境，无需下载模型。临时目录沿用上文。并排影片的标题使用本机微软雅黑，可用环境变量 `CROWN_FONT` 指向可用的中文字体文件。

```powershell
$python='D:/ThirdLibrary/AuraCinematics/2026.12/Scripts/python.exe'
$env:FFPROBE='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffprobe.exe'
$env:OPTIX_CACHE_PATH=[IO.Directory]::CreateDirectory("$PWD/build/Cinematics/OptixCache").FullName
& 'D:/Blender/blender.exe' -b --factory-startup --disable-autoexec -noaudio --python-exit-code 1 --python tools/Cinematics/CrownMotion.py -- --frames 0 95
& $python -I -B tools/Cinematics/CrownComposite.py
& $python -I -B tools/Cinematics/CrownReview.py
& $python -I -B tools/Cinematics/CheckCrownMotion.py
node tools/Cinematics/CheckCrownMotion.cjs
```

1. [三维运动](CrownMotion.py)从保存的工程渲染含透明度的 PNG 和位置记录，输出到 `build/Cinematics/CrownMotion/Geometry`。主块由独立封闭截面、弧形表面及其背衬组成，贴图来自定妆拆件与材质原画。程序按冲量、旋转、阻力和重力设置关键帧，片中没有运行刚体碰撞求解。只试算新脚本时可将 `--frames 0 95` 换成 `--proof 0 12 16 17 20 22 42 62`，结果另存。仅建立全新工程时用 `--author`，不覆盖已有文件。手工改件后更新原件摘要并复核受影响帧。
2. [离线合成](CrownComposite.py)读取 D1 的原版时标与 37 张素材、D2 原画摘要和已保存的三维输出。需要快速看效果时给出 `--proof 12 16 18 21 25 --takes C B`。改动合成代码或时间轴后重新生成所有影片。原版和新片共用固定暗底，均无音轨。A 保留原素材自身的爆光与碎晶，新增色彩仅跟随可辨认的切面。B 与 C 使用相同三维渲染帧。C 的冷黑效果保留赤核，用轮廓和独立笔触强调冲击。
3. [对照输出](CrownReview.py)一次解码单片，将相同起点、接触点和 B/C 对照片分别编码成独立文件，避免依赖多个播放器自行同步。仅改[页面](CrownMotion.html)时追加 `--page`。四路片按 48 帧每秒就近取样原版参照，119 帧共约 2.479 秒。原版独立影片保留 50 帧每秒、124 帧的 2.48 秒时间轴。接触前后只在新片边缘补首末帧。
4. 在 `build/gui/SkillCinematics/CrownMotion/index.html` 先看同时开始，再用触底对齐和 B/C 对照。可追加 `#Start`、`#Aligned`、`#Pair`、`#Original`、`#A`、`#B`、`#C`、`#Raw` 或 `#Body`。默认停在代表帧，第一次播放从片头开始。选缩略图、拖动进度条或按方向键定位，空格暂停。原版包含明暗交替，敏感时优先看静帧或三维原片。
5. [解码与运动检查](CheckCrownMotion.py)逐一验证时间轴、早裂、下坠、源帧、分屏区域、最后一帧、当前摘要和包清单。[浏览器检查](CheckCrownMotion.cjs)须在前项通过后执行，检查 9 个入口、逐帧定位、变速、全屏和多种画幅。证据在 `build/reports/SkillCinematics/CrownMotion`。单片回执中的亮部来自编码前抽样，`Checks.json` 来自编码后缩小的灰度画面，两者不能直接替换。技能的[独立审查](../../.codex/skills/aura-create-cinematics/SKILL.md#卡牌动态对照)仍需单独看底片和成片。

### 卡牌演出正式候选

按[单一成片](../../docs/GUI/架构/CG创作与演出.md#单一成片)制作。[炽冕崩落](../../docs/GUI/架构/卡牌使用CG制作.md#正式候选)用[一个可编辑工程](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Finish/Crown.blend)和[一份镜头声明](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Finish/Performance.json)维护。上轮方向对照和早期动作试片只作研究，本轮无需预先渲染旧片。

从根目录复用上节工具环境。Blender 后台渲染的逐帧几何和位置在 `build/Cinematics/CrownFinish`。只改光效时复用几何，从合成步骤开始。只改页面时重建页面并复测。

```powershell
$env:FFMPEG='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe'
$env:FFPROBE='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffprobe.exe'
$python='D:/ThirdLibrary/AuraCinematics/2026.12/Scripts/python.exe'
& 'D:/Blender/blender.exe' -b --factory-startup --disable-autoexec -noaudio --python-exit-code 1 --python tools/Cinematics/CrownFlight.py -- --frames 0 95
if ($LASTEXITCODE) { throw 'Crown render failed' }
& $python -I -B tools/Cinematics/CrownFinish.py
& $python -I -B tools/Cinematics/CrownFinishReview.py
& $python -I -B tools/Cinematics/CheckCrownFinish.py
node tools/Cinematics/CheckCrownFinish.cjs
```

1. [运动与材质](CrownFlight.py)从保存的工程渲染。用 `--proof 0 13 20 24 27 54 64` 替换 `--frames 0 95` 可从原始三维分件验证脚本。仅首次派生工程时用 `--author`。保存手改工程后更新来源摘要并重渲。
2. [合成](CrownFinish.py)按实际几何追踪赤晶、触点和冠齿，先做触底与前倾，再开断口。只编码一条 H.264 画面轨，在码流与容器中标记 BT.709。禁止附加音轨。可用 `--proof 13 24 27 54` 检查局部光照。
3. [审片页](CrownFinishReview.py)位于 `build/gui/SkillCinematics/CrownFinish/index.html`，目录只容许页面和 `Crown.mp4`。同一无声资源供直链、预览、逐帧与慢放使用。无需静帧替补、状态片或声音按钮。制作检查与发布清单隔离。
4. [逐帧检查](CheckCrownFinish.py)核对成片数量、支点、前倾、赤核分离、光效、实际解码帧、色彩标记与零音轨。[页面检查](CheckCrownFinish.cjs)核对真实来源、暂停、键盘、无声音控件和不同画幅。结果在 `build/reports/SkillCinematics/CrownFinish`。按[制作技能](../../.codex/skills/aura-create-cinematics/SKILL.md#卡牌演出正式候选)复核审片。

### 卡牌演出游戏接入

[炽冕崩落](../../docs/GUI/架构/卡牌使用CG制作.md#游戏接入)由 Terrias 发布。将认可的无声成片原样放入 [Resources/Media/Scenes](../../src/resource/Terrias/Resources/Media/Scenes/BlazingCrown.mp4)，保持原选项和资源 ID，更新资源版本、摘要、发布清单和内容测试。原方形视频只作离线对照。检查旧备用图、同名资源及其它提供者的重复副本已退出发布。校验源件、审片件和发布文件的 SHA-256 一致。去除音轨时，用 FFmpeg 的 `-map 0:v:0 -an -c:v copy` 复制视频流，逐帧比较时间戳、视频包与实际解码结果。色彩标记还应核对 H.264 头和容器。

```powershell
pwsh -NoProfile -File tools/Build/Build.ps1 -Configuration Release
& $python -I -B tools/Cinematics/CheckCrownFinish.py --package
pwsh -NoProfile -File tools/Cinematics/Test-SkillPlayer.ps1 -Package -Crown
pwsh -NoProfile -File tools/Cinematics/Test-SkillPlayer.ps1 -Package
```

[播放器检查](SkillPlayerCheck.cs)用隔离 Unity 工程加载包内 Core 的全屏画布与真实视频。卡牌检查在 `build/reports/SkillCinematics/CrownGame/Unity` 留存 4 种画幅的前倾、破碎、贴镜样张，并检查准备和播放时取消、连续两遍播放、无音轨和无音源。第一帧延迟从打开画布内的解码器计算，不包括出牌、资源预检与游戏场景开销。正式验收另看实际战斗与联机。最后一条命令回归角色技能的既有播放和静帧。

### 正式候选与游戏接入

只处理开发者已认可的角色技能。已认可的精修版保留为独立对照。正式重采样使用同一组 H3 起止帧、提示、随机种子与取帧表，关闭 Turbo 并用 24 步。按前述环境准备 ComfyUI 和浏览器，各批次使用新标签，避免覆盖审片依据。

```powershell
& $python -X utf8 -I -B tools/Cinematics/H3.py --studio --candidate --label Roles01 AmiliaEase AmiliaGlance PrayerUnfold PrayerAscend
& $python -X utf8 -I -B tools/Cinematics/SkillCandidates.py --label Roles01
```

先看 `build/reports/SkillCinematics/H3/Studio/Candidates/Roles01` 的无特效动作。独立审查者逐支用 `*.blank.json` 填入 `*.review.json`，记录动作、接触点及实际缺陷。无特效动作通过后再精修。同帧比较旧片和正式重采样，按角色决定取舍。[选片表](SkillRelease.json)中的 `Skills` 保留已审版本，`Regular` 使用本批精修。检查神选的腕部与袖口，晨星祈愿的星芯与手指缝，换片要重标遮挡和光轨。

```powershell
& $python -X utf8 -I -B tools/Cinematics/H3.py --studio --restore --from-candidate Roles01 --label Regular01 Amilia Prayer
& $python -X utf8 -I -B tools/Cinematics/SkillRelease.py render
node tools/Cinematics/CheckSkills.cjs --release
& $python -X utf8 -I -B tools/Cinematics/SkillRelease.py verify
```

打开 `build/gui/SkillCinematics/ReleaseSkills/index.html`。复核动作、完整片、减弱片和静帧，在 `build/reports/SkillCinematics/ReleaseSkills` 分别填写独立复核文件 `*.review.json`。脚本校验来源、工作流、修订、浏览器实播和评分。只有审查通过才能执行 `stage`。它只复制六个运行时文件到对应提供者的素材目录，已有文件必须一致，不操作 Git 和游戏安装。

```powershell
& $python -X utf8 -I -B tools/Cinematics/SkillRelease.py review
& $python -X utf8 -I -B tools/Cinematics/SkillRelease.py stage
pwsh -NoProfile -File tools/Build/Build.ps1 -Configuration Release
pwsh -NoProfile -File tools/Cinematics/Test-SkillPlayer.ps1 -Package -DesktopSession
```

组包前核对演出声明、素材摘要、产品清单和所需 Core 接口。Unity 检查使用独立的 `build/Cinematics/SkillPlayer` 工程、Release 程序集和包内素材。它实际解码并检查首帧、四种窗口、暂停时钟、静帧与取消。验证记录位于 `build/reports/SkillCinematics/ReleaseSkills/Unity`。另查游戏内选项、触发时点、共享、切换战斗与输入恢复。

### 动作试片

源分镜的长版动作可供对照。先确认当前分镜和编辑器回读。整段用 Ref2VA 读取全部姿态。此处按源分镜相邻且原画不同的两拍用 FL2VA 补拍，每次生成 39 帧。用 `--description` 单独补充这一对姿态的动作要求。两条路线均保留分镜规定的机位与手侧。默认 512×288，可显式切换到 1024×576，仍属 Turbo 动作草稿。

以下为从空白草稿目录重建[选帧表](Acting.json)所需的拍摄命令。已有对应原片和回执可以直接执行剪辑。每次换种子、提示或引导图都要用新标签，按实际内容调整帧号。已存在的批次禁止覆盖。

```powershell
$hd=@('--studio','--draft','--width','1024','--height','576')
& $python -I -B tools/Cinematics/H3.py @hd --label MotionHD Crown Prayer Amilia-Heart-Cast Prayer-Nascent-Lift Amilia-Grasp-Heart
& $python -I -B tools/Cinematics/H3.py @hd --label ImpactHD --seed 67419 Crown-Contact-Fracture
& $python -I -B tools/Cinematics/H3.py @hd --label GestureHD Amilia-Watch-Grasp Amilia-Select-Settle
& $python -I -B tools/Cinematics/H3.py @hd --label LandingHD --seed 91817 --description "A powerful radial burst carries all large pieces outward left and right past the side edges. The altar is solid. Any low shards ricochet off the top surface and skid sideways. All fragments stay above the altar. Keep the camera and altar fixed, let the gold sparks softly die." Crown-Break-Embers
& $python -I -B tools/Cinematics/H3.py @hd --label AscentHD --seed 91817 --description "Her cupped hands slowly rise together in one even arc, following one small floating star up and to the left. The star glides freely above her fingertips, her sleeves and wrist pendant trail behind the motion. Stable face and camera." Prayer-Lift-Matins
& $python -I -B tools/Cinematics/H3.py @hd --label ContinuityHD --seed 14963 Prayer-Whisper-Vigil Prayer-Matins-Dawn Crown-Fracture-Break
```

`cuts` 每项按批次、镜头和取帧序列排列。源帧号从 0 起，单个数取一帧，嵌套的两个数表示闭区间。同一原片只允许顺序取帧，按原定时长向上取整到 24 帧每秒。用 `beats` 指明拿掉特效后实际可见的动作。保留 `build/reports/SkillCinematics/H3/Studio/Drafts` 中的请求、回执、原始音画及独立试听音轨，同时保留工作台对应的输入图和输出影片。

```powershell
& $python -I -B tools/Cinematics/Acting.py
node tools/Cinematics/CheckActing.cjs
```

[剪辑脚本](Acting.py)核对分镜、原画、工作流、执行回执与原片，按选帧表输出静音片。更换剪辑时可传入选帧表副本的路径。打开 `build/gui/SkillCinematics/Acting/index.html` 逐拍对照视频和原画。实帧、来源及浏览器记录在 `build/reports/SkillCinematics/Acting`。实际运动与亮度变化均会引起帧差，须独立复看接缝、侧别、指序、落点与碎片去向。通过主动作审查再进入精修和合成。

### 视频跟踪与修复

1. 先复核动作，动作不成立回原画。需局部修正时，选定恒定 24 帧、宽高分别为 32 的倍数、每边至少 256 的短片。首帧用像素坐标给出正点与可选负点。先用 Ctrl+C 停止同一工作区的编辑器，再执行跟踪。1920×1080 的高不符合网格，可等比缩放到 1024×576 后重新标点。下列命令中 $clip 为准备好的片段路径。跟踪从文件第 0 帧开始，先选好需要修复的时间范围。帧数取 5、22、39、56、73 等，最大 362。示例只取开头 22 帧，坐标和描述随待修部位更换。
2. [跟踪脚本](TrackVideo.py)白色代表重绘，黑色保留。检查 `build/reports/SkillCinematics/H3/Studio/<标签>.track.json`、遮罩、手指遮挡、发丝、轮廓和附着点。相邻重合度只用于定位跳变。丢失目标时切成更短片段重标，保留前后余量。
3. 修复用 `--control repair`，最后按同一遮罩把原片未选部分合回。轮廓控制用 `edges`。自行准备的姿态、深度或轮廓输入用 `prepared`，接入前核对帧号，必要时在编辑器直接替换控制视频。技能动作片不包含角色名、实际牌面和数值。【神选】的牌背在动作层外统一合成。
4. SeedVR2 的独立工作流默认对输入片放大 1.5 倍并匹配颜色，输出无声。要精修已修复的动作，先把实际验过的修复片换到该工作流的输入。长片按连续小段处理并检查接缝。单卡按跟踪、重绘、放大依次执行。保留原片、单独音轨及前后对照，禁止把推理音轨直接当作游戏声音。

```powershell
& $python -I -B tools/Cinematics/TrackVideo.py --source $clip --label Detail01 --frames 22 --point 251 162 1 --point 190 132 0
& $python -I -B tools/Cinematics/H3.py --studio --track Detail01 --description "Restore a single gold clasp on the velvet sleeve." --control repair --serve --open
```

### 试验与验收

预备下方基础工作流的日蚀试片和 `CheckH3.py` 记录。独立试验只取该片前 22 帧。第一行建立遮罩，第二行提交五段测试，第三行验证。制作新原画时如已有相符的试验记录，只需用 `--studio --bench --browser` 重新回读编辑器配方并复验。单独 `--studio` 和 `--track` 不加载日蚀试验记录。技术验证使用假设的太阳变色，观察遮罩内外变化。该试验不代替角色或冠体审片。

```powershell
& $python -I -B tools/Cinematics/TrackVideo.py
& $python -I -B tools/Cinematics/H3.py --studio --browser KeyBench MotionBench EdgeBench RepairBench SeedBench
& $python -I -B tools/Cinematics/CheckStudio.py
```

[评分表](Quality.json)与[审查工具](Quality.py)只用于审片。运行 `Quality.py Amilia` 可在分镜报告目录生成空表，复制另存后填写。使用同一命令加 `--record <填写后的表> --raw <无特效原片> --final <合成片>` 核对修订和两份影片的 SHA-256。每项硬性缺陷明确标注有无，记录审片人、窗口和选用的声音。无特效动作可用制作阶段的诊断记录，正式审片只展示一份成片。空白、过期、越界评分或任一硬性缺陷均无法通过。满分 100，达 90 分仍需开发者确认。所有输出留在离线工程。

## 既有合成试验

以下包含旋转冠冕、湖心立绘和抽象牌阵，供技术复验。当前技能原画以本页上方的分镜为准。

使用 PowerShell 7.4 及以上。项目已有 Node 依赖时直接复用。以下路径对应开发机，可按本地安装调整。每条命令须成功才执行下一条。

```powershell
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$true
$env:TEMP=$env:TMP=[IO.Directory]::CreateDirectory("$PWD/build/.tmp").FullName
$env:BLENDER_USER_CONFIG="$PWD/build/Cinematics/Blender"
$env:NODE_PATH="$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules"
$env:FFMPEG='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffmpeg.exe'
$env:FFPROBE='D:/ThirdLibrary/ffmpeg/ffmpeg-8.1-essentials_build/bin/ffprobe.exe'
node tools/Cinematics/Plan.cjs
& 'D:/Blender/blender.exe' -b --factory-startup --disable-autoexec --python-exit-code 1 --python tools/Cinematics/Crown.py -- --render
./tools/Cinematics/Prayer.ps1 -Existing
node tools/Cinematics/Render.cjs
node tools/Cinematics/Review.cjs
node tools/Cinematics/Check.cjs
```

- `Plan.cjs` 校验三种策略组合和触发身份。离线回执使用示意字段，只用于验证拒绝路径和表现选择。游戏的去重、时效、主机确认、可见性及真实冷却时序需要接入时另测。
- 已有工程优先直接打开。仅在有意重建时才给 Blender 传 `--author` 或给祈愿脚本传 `-Reauthor`，二者会替换对应作者工程。重新创作祈愿还需要本机未纳入 Git 的湖心工程，命令会先核对原文件摘要。直接使用已保存的 Prayer.psd2live 时无需原始湖心工程。用 `-NoFilm` 只导出模型，不生成新影片。
- 只换日蚀背景时可跳过两条动作生产命令。重新执行计划、`node tools/Cinematics/Render.cjs Crown`、汇编和检查。仅试排海报用 `--posters`，输出到 `probe`。动作源或生成器改变须重渲对应动作。电影抽帧每次重新执行，逐片核对来源摘要、帧数和实际合成输入，完成编码后才替换旧片。
- `Review.cjs` 的可选参数是本人提供的战斗截图路径。传入时追加战斗进出场示意，检查时加 `--battle`。可用 `node tools/Cinematics/CheckGallery.cjs "C:/Program Files/Google/Chrome/Application/chrome.exe"` 离线核对浏览器交互。
- 成片、画幅和入口在 `build/gui/SkillCinematics/index.html` 同目录。合成记录与 `Checks.json` 在 `build/reports/SkillCinematics`，中间帧与 Cubism 导出在 `build/Cinematics`。审片按一部作品一个主片查看。新作品遵循单一成片原则。

## 可选探针

```powershell
$python='D:/ThirdLibrary/AuraCinematics/2026.12/Scripts/python.exe'
$env:HF_HOME="$PWD/build/Cinematics/HF"
$env:HF_HUB_OFFLINE=1
$env:TORCH_HOME="$PWD/build/Cinematics/torch"
$env:TORCHINDUCTOR_CACHE_DIR="$PWD/build/Cinematics/torch_tmp"
$env:CUDA_CACHE_PATH="$PWD/build/Cinematics/cuda"
& $python -I -B tools/Cinematics/ProbeMotion.py "C:/Program Files (x86)/Steam/steamapps/common/Witch's Apocalyptic Journey/Witch's Apocalyptic Journey_Data/Plugins/x86_64/Live2DCubismCore.dll"
& $python -I -B tools/Cinematics/ProbeLayers.py D:/ThirdLibrary/SAM2.1/HieraTiny-de431c
& $python -I -B tools/Cinematics/ProbeVideo.py
```

动作探针只验证模型、曲线、顶点与透明度。必须另查 `CubismExport.txt` 的损失报告。掩膜探针用已有透明原件的 alpha 作对照，将背景合成为统一深色后只向模型输入 RGB 与手动提示点。此项只评估主体，不评估遮挡补绘或可编辑分件。视频探针使用本地日蚀景片、固定种子、官方节点和已下载权重，不导入自定义节点。权重版本为 Comfy-Org 修订 `5df3a4a3ed0628002308022198249dbbbd045d09` 的 5B FP16、UMT5 XXL FP8 与 Wan 2.2 VAE。模型目录通过 `--weights` 指定，推理代码通过 `--comfy` 指定。

## MiniMax H3 本机工作流

双击 [Start-H3.cmd](Start-H3.cmd) 打开本地 ComfyUI，在工作流侧栏搜索 `Aura-H3`。首次进入出现模板库时关闭弹窗即可。运行中保留控制台，结束时用 Ctrl+C。仅监听 `127.0.0.1`，默认端口 8188，使用离线模式、原生节点、独立工作目录和磁盘卸载。不启动其它 MOD。不读 API 密钥。输出在 `build/Cinematics/H3/output/Review`。

|工作流|输入与使用场景|可调策略|
|---|---|---|
|Aura-H3-Eclipse|日蚀景片作为首帧|FL2VA，可给末帧插槽接另一张图片。适合约束环境的始终构图。|
|Aura-H3-Amilia|神选宽幅原画，保留左侧暗区|Ref2VA，先只做眨眼、发丝、手势等细微动作。牌阵和触发结果由独立图层提供。|
|Aura-H3-Regalia|日蚀底图和本工程 Blender 冠冕动画|Ref2VA，按提示词中的 `<Picture 1>` 与 `<Video 1>` 对应构图和动作。替换为自己的动作参考时使用 24 帧每秒，核实节奏。|

来源采用 [MiniMax 官方说明](https://github.com/MiniMax-AI/MiniMax-H3/blob/main/README.zh-CN.md)、[ComfyUI 原生工作流](https://docs.comfy.org/tutorials/video/minimax/minimax-h3) 和 [Comfy-Org 权重](https://huggingface.co/Comfy-Org/MiniMax-H3/tree/4b53a35191437de05370da548e59aeabe2a5a09a)。开发机使用 [H3 清单](H3.json) 中固定的七份 safetensors，包括两种裁剪 INT8 ConvRot 主模型、各自的快速采样 LoRA、NVFP4 AWQ 编码器、FP16 视频及 FP32 音频 VAE。模型使用 [MiniMax H3 社区许可](https://huggingface.co/MiniMaxAI/MiniMax-H3/blob/main/LICENSE)。仅供本地开发使用，不随 MOD 分发。前端 1.61.21、官方模板 0.11.135、内嵌文档 0.5.20 与现有 ComfyUI v0.49.0 配套。

- [下载工具](DownloadH3.py)按固定版本分段续传，校验 SHA-256 后才把权重放进 `D:/ThirdLibrary/MiniMax-H3/Comfy-4b53a35`。已安装时直接复用。可选 `--direct` 只绕过 curl 的显式代理配置。仅缺模型或需要修复环境时运行。用 [H3Assets.py](H3Assets.py) 做全量摘要复核，通常启动按身份、大小、修改时间和版本复用已核验记录。
- 工程的基础输入来自母版，动作参考需先运行上面的 Crown.py 渲染。生成器保护已有手改文件，内容变化时生成带摘要的独立副本。已生成文件名见 `build/Cinematics/H3/Presets.json`。自己的项目请另存命名，保留到可编辑原件目录。清理 build 会失去其中未转存的修改。
- 本地节点时间网格是 `17 × n + 5` 帧。默认 512×288、56 帧、24 帧每秒，适合快速试片。这个本地短片设置超出了公开服务常规时长范围。制作时可尝试更长的镜头再剪辑，确认帧间细节和人物稳定性。现场音轨只用于审片，剧情声音、角色语音和音效通道由游戏管理。
- 浏览器编辑与批处理共用同一工作目录，同一时间运行一个会话。脚本批处理从 [H3Workflows.py](H3Workflows.py) 生成配方，交互保存的个人草稿不会被自动提交。不同试验用 `--label` 分开报告。以下命令按需选择。

```powershell
$python='D:/ThirdLibrary/AuraCinematics/2026.12/Scripts/python.exe'
& $python -I -B tools/Cinematics/H3.py --serve --open
& $python -I -B tools/Cinematics/H3.py --prepare --browser Eclipse Amilia Regalia
& $python -I -B tools/Cinematics/H3.py --label Detail --width 1024 --height 576 --frames 73 Amilia
```

浏览器核验另需使用前文的 Node、Playwright 以及本机 Chrome。普通交互启动不需要浏览器自动化。样片及运行参数在 `build/reports/SkillCinematics/H3`。应用 [牌阵对照](H3Compare.cjs) 前，针对选定的 Detail/Amilia.mp4 标定同目录 Track.json，保存 `sha256`、`size` 宽高和 `curve` 列表。每行是以 0 起算的帧序号、棱晶中心 x 和 y 像素坐标，覆盖首尾及转折点，当前示例使用 73 帧。执行 `node tools/Cinematics/H3Compare.cjs` 后重建审片页。用 [CheckH3.py](CheckH3.py) 校验三份编辑器配方、样片音视频、参考动画、跟踪版本和合成对照。
