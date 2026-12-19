# 技能与卡牌 CG 离线工作台

[流程与接入边界](../../docs/GUI/架构/CG创作与演出.md) · [制作技能](../../.codex/skills/aura-create-cinematics/SKILL.md)

从仓库根目录运行。先确认提供者、用途、三项声明及审片状态。制作命令从 `GUI/Masters/SkillCinematics` 读可编辑原件，只把影片、核验结果和中间帧写入 `build`。不启动游戏、不调用在线推理，也不注册发布资源。

## 环境

|开发工具|用处与版本|来源和分发|
|---|---|---|
|Node.js 26、@napi-rs/canvas 0.1.100|计划与程序特效|沿用本机 Node 环境，canvas 为 MIT。Playwright 1.62.1 为 Apache-2.0，仅离线查审片页。|
|Blender 5.2.5、FFmpeg 8.1 essentials|场景、渲染、解码、合成和审片转码|沿用本机安装，分别遵守 Blender GPL 及该 FFmpeg 构建的许可。|
|PSD2Live 3.11.0、Temurin 25.0.5、Kotlin 2.4.10|导出单次动作和分层渲染|复用原工程工具链。按 PSD2Live 随附的 GPL 和 Cubism 专有组件许可分开处理。探针只读取开发机游戏自带动态库。|
|[SAM 2.1 Hiera Tiny](https://huggingface.co/facebook/sam2.1-hiera-tiny)、Transformers 5.14.1|可选的主体轮廓评估|模型卡标明 Apache-2.0。使用本地目录 HieraTiny-de431c。|
|[ComfyUI v0.49.0](https://github.com/Comfy-Org/ComfyUI/tree/v0.49.0)、[Wan 2.2 TI2V 5B](https://huggingface.co/Comfy-Org/Wan_2.2_ComfyUI_Repackaged)|可选的离线图生视频试验|推理代码 GPL-3.0，模型卡标明 Apache-2.0。Python 3.13.9 独立环境，PyTorch 2.12.0+cu130、torchvision 0.27.0+cu130。|

以上均为开发侧依赖，不随 MOD 发布。创作底图、分层源件、工程、审片和试验产物同样不进入产品包。两张新图的创作说明分别在[神选](../../src/resource/AuraTools/GUI/Masters/SkillCinematics/Amilia/Prompt.txt)和[日蚀](../../src/resource/Terrias/GUI/Masters/SkillCinematics/Crown/Prompt.txt)。参考链接只作构图研究。

## 生成审片件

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
- 成片、画幅和入口在 `build/gui/SkillCinematics/index.html` 同目录。合成记录与 `Checks.json` 在 `build/reports/SkillCinematics`，中间帧与 Cubism 导出在 `build/Cinematics`。审片按一部作品一个主片查看。减弱、未知与反噬对照保持独立。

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
