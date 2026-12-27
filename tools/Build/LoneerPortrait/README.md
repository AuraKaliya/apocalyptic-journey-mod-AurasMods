# 洛奈尔「湖中晨星」制作与导出

[皮肤登记](../../../src/Mods/Terrias/Presentation/LoneerPortrait.cs)使用 `Terrias/Skin.Loneer.Starlake`。固定原稿、制作工程、导出中间件和随包资源分别维护。

| 用途 | 来源 |
| --- | --- |
| 备战场景和首帧 | 本机 `相关资源工程/live2D制作/Loneer-Starlake/model/Loneer-Starlake.psd2live`。使用 P02 合成场景和 12 秒 `StarlakeIdle`。 |
| 状态、头像和选角图 | 同目录的 `Loneer-Starlake-Actor.psd2live` 单独绘制人物。图标沿用原有轮廓。 |
| 冒险待机 | [原图](../../../src/resource/Terrias/GUI/Masters/Loneer/Starlake/Idle.png)与 [Adventure](Adventure) 的拆件、骨骼、蒙皮和动作脚本。可编辑文件和分层图留在本机 `相关资源工程/live2D制作/Loneer-Adventure/`。 |
| 攻击、技能、防御、受击 | [四张透明原稿与生成记录](../../../src/resource/Terrias/GUI/Masters/Loneer/Starlake)按 1254 × 1254 留存。使用内置 image_gen 参照冒险原图绘制，逐次提示词见 [Prompts.json](../../../src/resource/Terrias/GUI/Masters/Loneer/Starlake/Prompts.json)。 |
| 运行时文件 | [Starlake](../../../src/resource/Terrias/Resources/Characters/Loneer/Skins/Starlake) 只发布模型及依赖、海报、布局、三张人物图、76 张动作帧和星钟过渡文件。常规组包无需本机制作工程。 |

## 制作

从仓库根目录运行。工具位置和依赖沿用[立绘制作环境](../../../docs/构建发布/开发环境.md)，PowerShell 7.4 及以上。Node.js 需要通过模块路径或 `NODE_PATH` 找到 `pngjs` 7.0.0 和 `@napi-rs/canvas` 0.1.100。仅视频预览使用本机 FFmpeg 8.1，无声 H.264 编码。以上工具不随包分发。

```powershell
pwsh -File tools/Build/LoneerPortrait/Export.ps1 -Reference
pwsh -File tools/Build/LoneerPortrait/Adventure/Build.ps1 compile
pwsh -File tools/Build/LoneerPortrait/Adventure/Build.ps1 make
pwsh -File tools/Build/LoneerPortrait/Adventure/Build.ps1 check
pwsh -File tools/Build/LoneerPortrait/Adventure/Build.ps1 export
node tools/Build/LoneerPortrait/Sprites.cjs
node tools/Build/LoneerPortrait/Clock.cjs
```

场景导出与乌娜共用 [Export.kt](../WunaPortrait/Export.kt)，按单张图集和洛奈尔的眼部网格检查。画布 1792 × 1008，构图及鼠标响应区在 [GameEntry.json](GameEntry.json)。洛奈尔的原生工程使用滤色混合。导出到 Cubism 5.0 时，按发丝、皮肤、金属、湖水等材质为 108 个发光网格指定近似底色 `B`，用 `S + (1 − S) × B` 计算滤色，再按原透明度覆盖。混合形状沿用对应底色，保留原有顶点和亮度起伏。海报和模型采用同一次转换。更换背景或材质时，结合 `build/LoneerPortrait/publish/export-report.txt` 和原生工程重新核对颜色。

运行 `pwsh -File tools/Build/LoneerPortrait/Export.ps1 -Reference -Preview` 可同时输出几何参照和备战预览。后者在本机 `相关资源工程/live2D制作/Loneer-Starlake/preview/Loneer-Starlake-Cubism.mp4`，逐帧渲染转换后的场景，供离线对照。游戏中的光照和视线响应仍需实机检查。

冒险工程首次构建时从原图初始化 `assets/source/Loneer-Adventure.png`。已有可编辑工程时跳过 `make`，以免覆盖手工修改。重做拆件或绑定时先归档本地修改，再执行 `make -ReplaceExisting`。`check` 重开工程，逐项检查参数响应、闭眼遮挡、动作首尾与支撑脚。`export` 输出 360 帧制作稿，每五帧取一张，按透明度加权缩小至 384 × 384 画布。用本机工程中的 `Review.cmd` 查看 60 帧待机和局部放大。

冒险工程有 45 层、34 根骨骼和 59 条曲线。两颗星屑通过 `ParamOrbitX`、`ParamOrbitY` 绕着晨星移动，`ParamOrbitGold` 和 `ParamOrbitIce` 分别控制明暗。调整[拆件轮廓](Adventure/Plates.kt)时，检查披纱、垂下的发束和肩部前后关系。托星袖缘跟随衣袖，左侧裙尾随外裙摆动。

更换战斗姿势时在 [Sprites.cjs](Sprites.cjs) 更新支撑脚末行，脚底与待机对齐到第 312 行，从零计数。[PoseAccents.cjs](PoseAccents.cjs) 在 384 × 384 的定姿图上添加星轨、星座、盾缘反光和碎星，保留透明原稿。同步核对 [Clock.cjs](Clock.cjs) 的表盘遮挡、怀表位置和 [Preview.cjs](Preview.cjs) 的高清对照图。待机时逐帧拟合怀表金圈，四个定姿单独设置表心。攻击时前倾，缩小该姿势的光晕以避开裙摆。

星钟按 72 帧待机、攻击、技能、防御、受击排序。每张源图均有 66 个阶段。第 1 至 36 阶段表示 12 层指针读数，移动一层用 0.18 秒。第 37 至 48 阶段是归零后 0.60 秒的绽放和收拢。第 49 至 66 阶段是 0.90 秒的怀表起光和双向扫弧。预合成时先绘制钟盘，再叠角色，最后叠加表镜光。[RFA2](../../../docs/Core系统/Core公共接口.md#角色皮肤动作帧) 仅合并完全一致的图块。调整采样数或时长时，同步更新皮肤声明、回放采样和检查。

## 同步与核对

先核对 `build/LoneerPortrait/publish/Skins/Starlake` 和 `build/LoneerPortrait/Clock`。同步脚本只读取产品清单中登记给 `Visual.LoneerPortrait` 的文件，并重建 [StarlakeAssets.cs](../../../src/Mods/Terrias/Presentation/StarlakeAssets.cs)。更新已发布的原件时递增变动文件的资源版本。替换定姿后核对[包校验](../../Verification/Test-ExperiencePackage.ps1)中的姿势摘要。重新生成星钟后核对[纹理测试](../../../src/resource/UnityProject/Assets/Editor/MediaResourceChecks.cs)中满层、展开和受击重置的像素摘要。

```powershell
pwsh -File tools/Build/LoneerPortrait/Sync.ps1
pwsh -File tools/Test/Test.ps1 -Case portrait,experience,live2d,Morning,unity-resources -DesktopSession
node tools/Build/LoneerPortrait/Preview.cjs
python -B tools/Verification/Test-WunaPortrait.py --starlake --reference build/LoneerPortrait/publish/poses.bin
```

校验使用 64 位 Python 和游戏原生 Cubism Core。预览先由 [Trace.ps1](Trace.ps1) 读取 `dist/Terrias` 中的 Core 和星钟文件，以模拟的层数写入和姿势选择驱动真实播放逻辑。预览程序独立解码正式资源，逐次核对像素摘要。输出目录是冒险工程的 `preview`，其中 `ClockMotion.png` 为八个关键画面，`MiracleClock.mp4` 为 12 秒星钟演示，`Loneer-Adventure.mp4` 为 18 秒原稿与游戏帧对照。仅需图片时传 `--stills`。演示压缩了扣层间隔并延长了动作停留，实际战斗时机由游戏决定。
