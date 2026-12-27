# 从制作工程到游戏

## 选择工作范围

[开发环境](../../../../docs/构建发布/开发环境.md)列出现有 PSD2Live、Kotlin、JDK 和游戏运行库。核对本机版本、当前宿主构建与编译脚本。制作区 `相关资源工程/live2D制作` 是可选本地来源。只读审查先核对目录和历史摘要。缺制作源时可继续检查包内运动，不对可编辑性下结论。

| 目标 | 实际入口与副作用 |
| --- | --- |
| PSD 和原生工程 | 用户级 `psd2live-rigging/scripts/check_psd_stack.py` 可只读核对无分组 RGB/8 PSD、由底至顶的图层 CSV 和内嵌文件。已有工程先用指定版本重开。Stage、Seams 的 check、verify 和播放器 prepare 等可能写报告或缓存，先读脚本 |
| 备战模型 | [乌娜](../../../../tools/Build/WunaPortrait/Export.ps1)、[洛奈尔](../../../../tools/Build/LoneerPortrait/Export.ps1)、[奥莉米娅](../../../../tools/Build/OlimyaPortrait/Export.ps1)共用[转换代码](../../../../tools/Build/WunaPortrait/Export.kt)。从仓库根调用对应 Export.ps1，制作输出在 build 下。加 -Reference 才生成同轮 poses.bin |
| 闭目场景 | [哥伦比娅导出](../../../../tools/Build/ColumbinaPortrait/Export.ps1)复制本机已导出的 Cubism 文件并核对摘要。改过原生源要先重做对应导出。此处 -Reference 在本机制作区单独验证，不沿用前三者的 poses.bin |
| 冒险与剧情 | 见[冒险](adventure-portrait.md)、[剧情](scene-portrait.md)。初建、重建、导出、同步分别确认，保留已有可编辑工程和源画。核对 reviewOnly 与角色专用入口，不能从通用批次是否跳过推断实际发布身份 |
| 正式同步 | 仅获准后执行对应 Sync 或 Publish 操作。核对提供者、对象、皮肤 ID、用途、资源版本与摘要。预览、原稿、工程、检查工具、运行库不随包分发。审查和制作默认止于各自交付物 |

## 运行时约束

1. [PortraitModel](../../../../src/Core/Presentation/Media/Portraits/PortraitModel.cs)查找名为 Idle 的组，要求组里一段可循环、正时长的参数动作。每条曲线必须能找到参数，首帧和模型画布一致。鼠标响应在待机采样后写入，分开查眼球、场景注视和道具交互。
2. 现行三角色共享转换器会拆分普通轴和混合形状轴、复制相应动作轨，并要求胶水为空。洛奈尔和奥莉米娅按材质校准滤色。目标运行库和制作工具能打开模型不能证明这几项等价。
3. 使用[包内检查](../../../../tools/Verification/Test-WunaPortrait.py)按对象选择选项。乌娜不加角色参数，洛奈尔用 `--starlake`，奥莉米娅用 `--invitation`，哥伦比娅用 `--moon-tide`。`--root` 指向含入口文件的 Live2D 子目录，省略时读 dist。对前三者可用 `--reference <同轮 poses.bin>`。按[审片流程](review-workflow.md)补充实际几何、运动和目标大小。按[测试说明](../../../../docs/测试/按需测试.md)先看统一计划，获准组包后再执行 live2d 及相应直接消费者。
4. 独立记录文件校验、原生重开、Core 数值、实际渲染、游戏手验。版本和视觉结果有差异时保留现用版本及首个有差异的输入。禁止用新版参考刷新旧版基准来消除差异。

## 升级或试验

- 现有编译器按 3.11.0 的内部 JAR 和接口工作。只用于可信本地工程。[4.1.3 无头版](https://github.com/tsunehimatoi/psd2live/releases/tag/v4.1.3)可用于副本试验，本机路径为 `D:/ThirdLibrary/PSD2Live/4.1.3-headless/PSD2Live-headless`。使用该目录自带的 Java 和 `app/psd2live-headless.jar`，隔离配置、输出与临时目录。先读该版本帮助和[上游安全公告](https://github.com/tsunehimatoi/psd2live/security/advisories/GHSA-64pc-34f4-5pvr)。
- 先复制源文件，比较工程摘要、内嵌 PSD、参数与动作。`animation list` 只列目录。若另存 v3，重新检查归档并重开。导出测试选 `export <副本> --target moc3 --set sdk_version=5.0 --output <新目录>`，检查损失报告、受光与混合轴映射。运行库比较须使用候选与现行模型各自的真实动作。迁移保持定制转换的职责，不能直接覆盖旧发行包。
- 备战升级至少复核现有四种工程的关键差异。乌娜查托莲侧受光与远侧靴，洛奈尔湖心查头纱和表链，奥莉米娅查发缘与伞纱，哥伦比娅查裙体与指尖。将编译器报告的近似、与现行版本的实测差异以及实际可见异常分别记录。
- [织点](https://github.com/Teaseedw/Zhidian)只用于带原画的 `.cmo3` 可编辑副本。新拆件先按[通用制作方法](../SKILL.md#制作边界)选网格，已有角色先复现异常。对依赖旧顶点的路径、胶水和关键形保留原稿。重布改变拓扑时重新定位原画锚点，比较回放和遮挡，不能强行通过同拓扑比较。
