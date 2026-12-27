# 局部诊断与审片

## 先定可复现的片段

在制作区核对 `Live2D.json` 中的 stage、previous、file、clip、origin、points 与对应工程和存档摘要。保留用户手改。程序帧号从 0 开始，以秒数对齐显示从 1 开始的播放器。缩放或换时基后重定位。用 `Review.cmd` 或共享 `Play.cmd`，A 同时刻切版、P 切视图、B 换底色、G 切采样、方向键逐帧。不同工程的功能以实际播放器为准。缓存命中仍要查源摘要。

先正常速度看整体重心、力度和节奏。暂停复现，记录最后正常、首次异常、最差、恢复和循环接缝。以同一姿势先撤前景，再分别看承接面、附着光、合成和目标大小。改变一个因素后回放原片段和相邻动作。先查图层归属与补底，再看关节、局部形变、层序、运行时写入与采样。

| 已有参照 | 如何分辨 |
| --- | --- |
| 乌娜 P06 → P07 托莲侧 | F118 看 WispL 上的日轮残片与发梢。对 LitWispLLotus 和 WispL 同时测最小有向面积比和附着偏差。修补像素与修正变形分别验证 |
| 乌娜 P06 → P07 自身右侧 | F144 看卷发与垂袖，F580 看袖后底图。独立人物静止裁片按原画坐标查 LockR (215,516)、ArmChest (229,516) 应覆盖，ArmChest (222,515) 应留空 |
| 洛奈尔湖心 P01 → P02 | 按 JoinOffsets.csv 查 F165 腕下与垂袖、F214 表链上端、F256 左辫和肩、F318 腕上。最大相对位移只提示看哪里，另核对肩线与表链遮挡 |
| 奥莉米娅备战 P02 → P03 | F195 发袖、F237 帽冠与伞面、F276 信件、F441 星芒与伞纱、F538 膝侧。对照实际显示和撤前景，半透明部分单看合成。冒险小人另查交叠双手 |
| 哥伦比娅 P03 → P04 | 约 2.9 秒看裙尾，F558 看左外发与铃花，约 10.8 秒看回落。撤掉人物核对背景，保留闭目、翼饰和双鸽节奏 |

时间点仅用于上述版本。确认第一处异常时还要查前后邻帧。`Tools/Rig/MeshAudit.kt` 假定规则网格。轮廓网格按实际三角索引求面积。`Tools/Seams` 对既有工程的点位和几何改动范围有专门约束，只在配置与修正仍适用时运行。改过拓扑后，按原画坐标重新定位，不能复用旧顶点编号。约定应露出的点也要配应留空、应保持的点。

## 只读检查与自动选帧

从仓库根使用 PowerShell 7 和 64 位 Python 3.11+。`$py` 指向含 NumPy 的解释器，`$core` 指向游戏的 `Live2DCubismCore.dll`，`$ff` 指向与 ffprobe 同目录的 ffmpeg。没有 python 命令时可检查 `$HOME/.cache/codex-runtimes/codex-primary-runtime/dependencies/python/python.exe`。示例使用仓库中的模型与本机同版制作视频。给每次新审片指定独立输出目录。

```powershell
$work = Join-Path 'build/Live2DReview' ([guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$entry = 'src/resource/Terrias/Resources/Characters/Olimya/Skins/Invitation/Live2D/Olimya.model3.json'
& $py -B -X utf8 tools/Verification/Live2DReview.py $entry --core $core > "$work/geometry.json"
if ($LASTEXITCODE -gt 1) { throw '检查未完成' }
$movie = '相关资源工程/live2D制作/Olimya/preview/Olimya-Scene-Idle.mp4'
& $py -B -X utf8 tools/Verification/PortraitFrames.py "$work/geometry.json" $movie "$work/frames" --ffmpeg $ff --at 195 237 276 441 538
if ($LASTEXITCODE) { throw '取帧未完成' }
```

- [几何检查](../../../../tools/Verification/Live2DReview.py)只读一段完整的线性参数 Idle。静止时查索引、重合点、孤立点、重复面、非流形边、退化面和 UV。逐帧与模型默认姿势相比，独立检查闭合末键。`--warn-ratio` 默认 0.05 仅定位压缩风险。闭眼时眼白可能近零且已隐藏。检查透明度、裁剪和合成，不以阈值单独判美术好坏。
- 需要等价迁移时才加 `--baseline <原版.model3.json>`。要求画布、时基、图层身份、顶点顺序和三角形一致。核对动作轨道差集、混合标志、顶点轴向误差、透明度、屏幕色与层序。顶点轴向达 0.1 原图像素、透明度或屏幕色达 0.001、层序变化均提示不等价。不同拓扑改用原画锚点和轮廓重新对齐。此检查不模拟追踪、物理或 Unity 合成。
- 几何检查退出码 0 表示无所列硬错误，仍需读 `topology`、`events` 和 `inspect`。1 表示已输出问题报告，按 `failures` 排查。2 表示输入或比较条件不符。`loop` 独立比较首末位置、透明度、绘制顺序和屏幕色。`comparison.maxima` 保留微差，`differences` 记录首次越线、峰值及峰值后的首次恢复。`inspectionFrames` 包含风险与相邻帧，末键在影片中对应开头。
- 维护检查工具时，从仓库根运行 `pwsh -NoProfile -File tools/Test/Test.ps1 -Case live2d-review`。该用例检查专题入口，用合成网格和时基覆盖异常分支，不触发组包。可用 `$env:AURA_LIVE2D_PYTHON = $py` 指定解释器。再用匹配的模型与影片复核真实样本。
- [取帧工具](../../../../tools/Verification/PortraitFrames.py)核对画布、帧率、时间戳和帧数。使用原版或候选版各自对应的视频，提前对照工程、视图、动作和已有摘要。相同时基不能证明素材同源。输出文件名采用源帧号，记录输入摘要。人工检查过的帧另行注明。未取得对应渲染就记录为数值检查。
- 本地制作可选依赖为 NumPy 2.3.5（BSD-3-Clause，批量几何）、FFmpeg 8.1 及 ffprobe（本机构建 GPL-3.0-or-later，仅解码）、Pillow 13.0.0（MIT-CMU，通用技能检查 Alpha）。不进入 MOD。常规包测试仍按[按需测试](../../../../docs/测试/按需测试.md)运行，不依赖这些制作包或本机美术目录。
