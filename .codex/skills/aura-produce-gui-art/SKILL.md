---
name: aura-produce-gui-art
description: 为《魔女：终末旅途》的 Core、Terrias 或 AuraTools 制作通用组件、书卷主题 GUI 素材和可编辑的 Unity uGUI 组件。用于卡牌 CG 的取景与动态审阅页、从已确认的美术母版拆出透明素材、处理切片与留白、制作嵌套预制体、接入图书馆档案或构建 Windows AssetBundle。适合复用精灵档案检索栏的生产流程。
---

# 从母版到游戏界面

从仓库根目录运行命令。先读 [工程约定](../../../AGENTS.md) 和 [开发环境](../../../docs/构建发布/开发环境.md)。如需新增宿主入口，结合 [Core 接口工作流](../aura-design-core-interfaces/SKILL.md) 核实接点。

## 先区分演出和界面

角色技能、主题卡牌、美餐和濒危的独立原画、动作与视频修复，转用 [CG 创作与演出制作](../aura-create-cinematics/SKILL.md)。核对技能原图与形态，区分长期立绘和单次构图。只把获准的静帧或影片交给界面。技能 CG 使用统一画面，以角色、视线和手势为主。神选五张牌只显示牌背，无需按观看者切换。

按[短演出的节奏和主体](../aura-create-cinematics/SKILL.md#短演出的节奏和主体)复核全屏预览。两秒技能从准备好的手势入画，保留一次主动作和清晰的结果。物品卡给物件与碎片让出整窗空间，避免额外场景抢走焦点。缩略图、静帧和窗口裁切都要保住主体、持物点和选中标识。

人物连续动作按[人物动作预演与逐格复核](../aura-create-cinematics/SKILL.md#人物动作预演与逐格复核)检查角色自身的左右手。接入前同步核对大图、缩略图、无特效原画和返回焦点。检查容器翻转、裁切和遮挡是否改变了持物手或掩盖肩腕连接。若原画本身换手，退回分镜修正，禁止在界面单独镜像某一格。

### 卡牌 CG 的取景与预览

- 按[卡牌使用 CG 的分支与静帧](../aura-create-cinematics/SKILL.md#卡牌使用-cg-的分支与静帧)分开原卡、透明主体、材质样件、断面、效果图和旧版参照。暗底、浅底、透明格分别检查残点和漏边。原画与三维验证件各自标注用途，开发对照不变成玩家选项。
- 先标识别轮廓与命中点，再追踪离开原点的独立碎片。逐拍核对 4∶3、16∶10、16∶9、21∶9 和全屏，允许设计中的近景越框。窄屏检查左右断口，宽屏保住重要碎片的尖端。不能全程按同一个中心裁切，也不要拉伸主体。静帧取景只是构图验证，成片须复核连续运动和实际播放器。
- 对照页先用遮罩擦看同构图效果，再独看两侧原件。同步核对原图入口、当前标签、透明底色、窗口比例和全屏退出。旧版取帧、公式推算与游戏截图分开标识。只有关键帧时不自动播放。

### 动态演出审阅页

- 按[卡牌动态对照](../aura-create-cinematics/SKILL.md#卡牌动态对照)先分开原时标、事件对齐和单片。混合帧率时展示各路当前帧号，注明同时开始模式依据哪一路定位。原版近似、增强底片、无后期三维和合成片各自标注。审片控件与评分不得进入正式玩家页面。
- 用一条时间轴或预先锁定时点的并排影片做同步比较。打开时停在代表帧，首次播放从头开始。切片立刻停止旧片，不自动循环。提供静帧入口，标明强光。验证逐帧、慢放、暂停、重播、全屏与返回。用编码后的文件在宽屏、常规和窄屏实查字幕、焦点、画幅、进度与播放结束状态。离线等比显示的结果不能替代游戏内整窗合成。

### 单一成片与近镜复核

- 按[卡牌演出正式候选](../aura-create-cinematics/SKILL.md#卡牌演出正式候选)逐件检查近镜与断口。用平底运动片区分材质瑕疵和合成亮斑，再复看最终编码。比较并排影片要说明来源、同起点还是同事件，以及下方缩略图取自哪一路。静帧另给原尺寸入口。
- 同一 CG 只交付一个文件。成功条件、状态和观看端不引出多套素材。播放器的预览、原速、慢放、逐帧、静音和全屏共用同一媒体源。首屏停在同一成片的代表帧，不为海报或兜底另备文件。默认暂停，提示短闪。
- 实际检查窄屏、键盘、暂停、重播、声音和全屏返回。追踪触点、前倾、后缘与近景晶面。聚焦按钮时空格只激活该按钮。核实页面引用、文件数量和旧输出清理结果。

## 确定版面和所有者

- 取得确认过的母版、目标宿主界面、参考分辨率、容器尺寸、组件状态、显示文字和所有者。缺少某张母版时先查资源目录。只有新的美术取舍需要开发者决定时再询问。
- 延续游戏同类控件的字体、材质和操作位置。优先复用原生显示层。新增红绸按钮应独立创建交互根，避免复制带原生业务脚本的根对象。
- 用 [图书馆母版](../../../src/resource/Core/GUI/Masters/LibraryBook/Reference.png) 判断绘制精度和材质。用 [制作清单](../../../src/resource/Core/GUI/LibraryBook.json) 核对色板、原稿摘要、提示词、画布、有效图像尺寸和切片边界。[完整双页母版](../../../src/resource/Terrias/GUI/Masters/LibraryBook/SpiritBook.png) 决定双页构图，宿主实测容器决定布局。
- 例子使用游戏构建 25641160 的图书馆。参考画布为 1920 × 1080。原生左页为 786 × 827，检索栏为 736 × 66。图书馆入口保留两项原生操作。进入精灵档案时在原有书本上切换整套内容，临时隐藏原生建筑书签、左右页、前景人偶和关闭按钮，退出时仅恢复此前可见的对象。换宿主或版本后重新量取。

## 通用组件和命名

- 按[资源身份和命名](../../../docs/GUI/架构/主题与资源管理.md#资源身份和命名)确定所有者、主题、组件族和稳定英文 ID。新预制体及槽位用 PascalCase，包名用小写连字符。母版、分层原稿、Unity 源件、清单、展示场景和导出包分开。保留原件来源、许可、有效区域、透明边界、九宫格和摘要。
- 对照[设置与弹窗样式](../../../docs/GUI/业务/GUI美术规范.md)。可直接使用宿主视觉时只借字体、贴图、边界等显示信息，游戏解包件不入库、不入包。先用代表样张确认方向，新增绘制与批量生产分开。
- 同级页标题用深色九宫格、金框和菱形，分组标题弱化。标签留间隔并逐个描框，当前项使用完整描框与浅填充。键盘和手柄用四角指示焦点，移除通用底边亮条。搜索保留内凹底色，聚焦提亮整框。复选框热区透明，开关分轨道、滑块、宝石，分段选项各有文字。
- 先核实素材承担的业务。头像、选择图、对话图、立绘与模型首帧分别按用途登记。相同原件复用发布身份，声明多种真实用途。动画拆帧、遮罩、模型依赖和解码备用图保持内部使用。按容器等比适配，再为个别对象校正构图。检查缺图时的降级和列表复用后偏移复位。
- 对照[完整设置页](../../../src/resource/UnityProject/Assets/Preview/Components/CoreSettings.unity)核对 16 的栏边距、12 的行内边距与 8 的行距。检查标题、图标、页内清空、未勾选、开关两端、长名称与多操作折行。照实际业务顺序排列样例，编辑器和运行时共用样式依据。
- 编辑 [Common](../../../src/resource/UnityProject/Assets/Core/GUI/Common) 的已有源件，保留 `.meta` 和嵌套覆盖。预制体根初始关闭，不携带业务监听。同步[清单](../../../src/resource/Core/GUI/Manifests/Common.json)中的类型槽位，生成件由构建器写入。变更展示内容时核对当前示例与真实业务流程。
- 执行 `pwsh -NoProfile -File tools/Build/Build-Gui.ps1 -Task Components`，再按[构建与验证顺序](../../../docs/构建发布/开发环境.md#通用界面组件)重读资源。`-Task PreviewComponents` 输出控件、完整设置页、预设库、确认与选择样张。检查原生参考纹理实际可用数、短按钮透明区、长按钮边框、图标、换行与裁切。真实字体和输入留待实机确认。

## 逐件绘制与导出

1. 先拆分可伸缩底板、固定比例图案、文字和交互区域。共享图案归 Core，专属图案归提供者。字体、数字、计数和动态头像留给运行时。
2. 使用 imagegen 时先查看母版，再将同一份母版作为图像参考。每张只生成一个物件，使用透明背景，四边留有透明空间。描述完整轮廓、左上主光、金属反光、纸纹、暗边、折层和缩小后的可读特征。保留细节层次，避免简化成线稿。不要绘入文字、背景场景或其他控件。优先改用清单中同类物件的实际提示词。
3. 查看实际 Alpha、边缘、朝向和目标显示尺寸。若轮廓被截断、透明区带底色、材质走样或中段含不可伸缩花纹，回到绘制步骤。避免整张界面缩放后充当按钮。
4. 将透明原稿存入 `src/resource/<所有者>/GUI/Sources/LibraryBook/<英文名>.png`。在清单写明 `id`、`owner`、`prompt`、`sha256`、`width/height`、`artWidth/artHeight` 和 `border`。用 `Get-FileHash -Algorithm SHA256` 获取小写摘要。仅在确认实际变更后更新摘要。
5. 参照现有配置。检索图标画布为 112 × 96，显示区域为 56 × 48。纸面为 528 × 124，四边切片各 34 像素。收藏格底板为 288 × 288，四边各 62 像素。精灵球压印为 Terrias 专属的 224 × 224 图片。新图按实际轮廓确定留白与边界。
6. 运行下方导入命令。[导入器](../../../src/resource/UnityProject/Assets/Editor/LibraryArtwork.cs) 按 Alpha 边界裁切、等比缩放并用透明度加权采样，生成 Sprite 和导入配置。当前阈值适用于实心纸张、金属和压印。整幅铺满的庭院背景和纸张纹理用 `fullBleed` 保留四边，使用接近目标宽高比的原稿。大面积纸面使用独立纹理，避免拉伸检索框。玻璃、柔光、半透明投影另设保留透明层次的处理方式。

## 编辑与构建

```powershell
./tools/Build/Build-Gui.ps1 -Task Import
./tools/Build/Build-Gui.ps1 -Task Build
./tools/Build/Build.ps1 -Configuration Release
```

- 使用 [工程指定的 Unity 版本](../../../src/resource/UnityProject/ProjectSettings/ProjectVersion.txt)。本例为 6000.0.46f1，目标为 Windows x64。可用 `-Unity` 指定同版编辑器。若封装终端无法解析 Unity 的 AppData 联接点并报 199，可在已登录的 Windows 桌面会话下给 GUI 命令加 `-DesktopSession`。不要抢占已打开工程的编辑器。
- 编辑 [Unity 工程](../../../src/resource/UnityProject) 中的 [嵌套预制体](../../../src/resource/UnityProject/Assets/Core/GUI/LibraryBook/Prefabs) 和 [左页预览](../../../src/resource/UnityProject/Assets/Preview/ArchiveLayout.unity)。完整精灵档案使用 [Terrias 双页预制体](../../../src/resource/UnityProject/Assets/Terrias/GUI/LibraryBook/Prefabs) 和 [四书签预览场景](../../../src/resource/UnityProject/Assets/Preview/SpiritArchive.unity)。在场景的 `SpiritBookPreview` 上切换 `Spread`，仓库场景用 `Equipment Shortcut` 切换到指定精灵。使用 Inspector 设置锚点、留白、控件层级、九宫格和文本范围。预览中的系统字体和示例字只用于排版，游戏内由 Core 绑定原生字体与内容。
- 如需静态样图，执行 `./tools/Build/Build-Gui.ps1 -Task Preview`。它使用编辑器图形设备将场景渲染为 `build/gui/ArchiveLayout.png`。有本机对应版本解包目录时，场景临时引用书页和图鉴头像。缺少时仍可查看底色与占位文字。此外，`build/gui/` 下的 `SpiritCollection.png`、`SpiritTraining.png`、`SpiritInventory.png`、`SpiritFormation.png` 为四个书签，`SpiritChangeEquipment.png` 展示从收藏页携带指定个体进入的仓库。预览用示例数据和静态待机帧，不读取玩家存档。
- 图标采用 Simple 并保持宽高比，底板采用 Sliced。导入为 Single、200 PPU、Full Rect、sRGB、Clamp、无压缩、无 mipmap。装饰关闭射线检测。保持预制体根默认关闭，完成数据和字体绑定后再显示。
- [检索栏构建器](../../../src/resource/UnityProject/Assets/Editor/LibrarySearchBuilder.cs) 与 [页面构建器](../../../src/resource/UnityProject/Assets/Editor/LibraryLayout.cs) 只创建缺失的预制体。已有布局以序列化资产和嵌套覆盖为准。修改插槽时同步调整校验和绑定，保留对应的 `.meta`。先构建 GUI，随后编译 MOD，使生成的绑定摘要与资源包一致。
- [Core 挂载层](../../../src/Core/Presentation/Library/LibraryArchiveHost.cs) 管理宿主、资源、交互与释放。[档案接口](../../../src/Core/Public/Presentation/LibraryArchive.cs) 接收提供者声明。[Terrias 示例](../../../src/Mods/Terrias/Companions/SpiritArchive.cs) 提交查询及专属图片名。[双页构建器](../../../src/resource/UnityProject/Assets/Editor/SpiritBookBuilder.cs) 管理四套独立布局。两个 MOD 独立携带共享包。Terrias 的 `spiritarchive.bundle` 独立打包业务页面及其嵌套依赖，只由自身的 Product.json 声明。档案对象按个体 ID 和装备实物 ID 关联。直接选圣遗物书签应清除换装目标，从收藏页点更换装备时保留目标，点击部位时再附带部位筛选。禁止把原稿、游戏解包素材、系统字体和预览场景打入共享包。

## 复用到角色和使魔档案

- 在 [角色档案](../../../src/resource/UnityProject/Assets/Preview/CharacterArchive.unity) 和 [使魔档案](../../../src/resource/UnityProject/Assets/Preview/FamiliarArchive.unity) 的场景组件上切换 `Chapter`。从 0 开始，角色依次为角色、技能、生平，使魔依次为名录、培养、祝福、重生。批处理导出 `build/gui/Character{Profiles,Skills,Story}.png` 和 `build/gui/Familiar{Roster,Growth,Blessings,Rebirth}.png`。调整后看一次全文占位、短文、图片回退和禁用按钮的样式。
- [通用档案构建器](../../../src/resource/UnityProject/Assets/Editor/ProfileBookBuilder.cs) 复用检索栏、左侧书签与卡格。四人同屏用两列 `PortraitGrid`，使魔用三列 `BookGrid`。首两行保留完整的 `Cell0` 至 `CellN`，Core 按位置计算列数与行距。每枚书签对应独立的 `Pages/<章节>/Left` 和 `Right`。长文放进单独的纵向 ScrollRect，在正文节点上放 TMP_Text，用 RectMask2D 裁切，仅滚动正文。
- 按 [角色](../../../src/Mods/Terrias/Presentation/WitchArchive.cs) 和 [使魔](../../../src/Mods/Terrias/Companions/FamiliarArchive.cs) 的例子声明同一提供者包中的根预制体、书签键及顺序。记录用稳定的 `ArchiveLine.Key` 跨书签关联，昵称仅用于显示和检索。`Value.Name`、`Value.Note`、`Value.Count` 由 Core 提供，其余 `Value.<字段>` 取自详情。头像用 `Art.Avatar`，插图用 `Art.0` 等数字索引，跳转按钮用 `Jump.<章节>`。插图缺失时首图回退到头像。使用已登记的图片或原生精灵地址，保持原生资源的所有权。
- Terrias 的 `spiritarchive.bundle` 兼容原文件名，共用三本档案的嵌套依赖。增加新书时同步维护 [打包与重读](../../../src/resource/UnityProject/Assets/Editor/SpiritBookPackage.cs) 的入口集合和章节结构，保持角色及使魔专属绘画归 Terrias，预览场景和示例数据只留在编辑器。

## 检查成组后的外观

把同一模板的单开关、单入口、双操作及展开状态放回实宽页面比较。确认图标指向功能本身，摘要可以读完，边框没有重复包裹。用真实主题和文字查看交互态，检查缩放后边线、字面上下间距、点击区域以及图层遮挡。记录复用的原生资源、实际组件和编辑器替代项。

## 判断结果和交接

- 查看 `build/gui/Unity-*.log` 中的有效区域、实际放置尺寸、切片、资源包重读结果及退出状态。摘要不符先核对原稿，绑定缺失先核对预制体层级。保留手工编辑。
- 核对两个 `dist` 目录的发布清单、共享包摘要和专属资源归属。区分 Unity 构建成功、已部署、实机已显示和交互已确认。只陈述已有证据的阶段。
- 交付母版和提示词清单、可编辑预制体、预览场景、候选包位置和玩家入口。若由开发者操作实机，保留现有游戏会话，交付后等待反馈。图书馆示例入口为「图书馆 → 精灵档案」。

素材变化按对应资源选择校验。Unity 绑定、原生运行库验证、预览和游戏内画面分别记录。参见[按需测试](../../../docs/测试/按需测试.md)。
