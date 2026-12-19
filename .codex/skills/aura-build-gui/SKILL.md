---
name: aura-build-gui
description: 为《魔女：终末旅途》的 Core、Terrias、AuraTools 或第三方 MOD 接入 GUI 组件、原生入口、局部刷新和跨 MOD 预制体，排查重叠按钮、失效点击与焦点问题。
---

# 接入 Core GUI

先取得玩家入口、提供者与模块、宿主构建号、作用域、可见条件、数据来源、点击副作用、返回位置。读[界面规划](../../../docs/GUI/业务/游戏界面规划.md)、[公开契约](../../../docs/Core系统/Core公共接口.md#gui-组件与入口)和[组件库](../../../docs/GUI/业务/组件库.md)。

## 选择接入点

- 在 [GuiContracts](../../../src/Core/Public/GUI/GuiContracts.cs) 选择 GuiArea。需要 GuiApi 的模块声明 GUI.Components，通过 session.GetService<IGuiApi>() 取得。一般设置项由 ISettingsApi 声明；入口用 GuiEntry。备战辅助项加入 Toolbox。地图按钮加入 MapTopBar。不要为同一个功能在多个原生页面反复登记坐标按钮。
- 模式从 IAdventureModeApi 已注册的 ModeSpec 产生。图书馆整本档案走 ILibraryArchiveApi。角色 HUD 仍由 MOD 自定位置与主题。遇到新宿主区域先追到原生显示、隐藏、销毁和复用时点，再扩展 Core，见[原生适配](../../../docs/GUI/架构/原生界面扩展.md)。
- 先确认旧按钮是否承担额外操作。例子是实况样本只能从有效的本人战斗采集，历史样本分析不能补采；迁移时保留独立的主动保存路径。单装、双装和提供者停用后分别检查可达性。
- 复制原生外观时只保留需要的图像、字号、布局及状态层。原生预制体可能含持久化事件。参考 [NativeSlots](../../../src/Core/GUI/Extensions/NativeSlots.cs) 的新交互根和 [ArchiveRibbon](../../../src/Core/Presentation/Library/ArchiveRibbon.cs) 的红绸。设置窗口启动时会预先显示再隐藏，OnEnable 不能触发实际业务动作。

## 对照原有操作

- 以最新确认的玩家流程和原 MOD 最后有效界面为基准。核实首次进入、有数据重开、切换、撤销、保存和返回。先列出保留的信息位置、操作层级和控件反馈，再映射预制体与复合组件。
- 功能卡片先选仅开关、仅入口或两者都有。共用开关列，齿轮、还原与折叠各自操作。没有有效摘要时收成单行，展开区只放少量参数。用真实字段核对关停仍可配置、直接搜索、数字边界、无上限、确认和取消。
- 对照[详情布局](../../../src/Core/Public/GUI/DetailPages.cs)选择表单、对象、资源、记录、比较或编辑。保留调用方与返回位置。标题和底部操作占用实测高度，正文分配剩余空间。网格先分宽后取本行最大高度，窄屏改列或切换分栏方向。大图直接占预览区。声音由玩家主动试听。
- 制作类工具在同一窗体保留编辑对象。分离文档动作、工作区导航和局部工具。用统一测试入口的 `settings`、`card-studio`、`unity-studio` 按变更选取代表页。检查按钮文字与可见边框、弹窗最上层、搜索清空、翻页、返回原控件及选中项在末行的情况。
- 用真实视图回调构建代表样张。核对数据与渲染两端，特别检查禁用态的字与边框、列表空隙滚轮、选中态、关闭与手势取消。使用统一入口的 `card-studio` 和 `unity-studio` 分别验证制卡流程和编辑器绘制。

## 从页面到组件

1. 用一个实际操作列出入口、主任务、可选动作、危险动作、等待、失败和返回焦点。参考原生同类窗口及原 MOD，记录容器尺寸、字号、最长译文和空数据。玩家页面保留必要后果与可执行的恢复方法，诊断和校验身份留给日志。
2. 依次核对主题、基础控件、组合布局、窗口模板和业务页。[通用组件清单](../../../src/resource/Core/GUI/Manifests/Common.json)已有的结构优先复用。相同结构共享预制体，结构差异使用嵌套或变体，主题只改变视觉。避免在业务代码里逐页创建色块、文字和监听器。
3. 从 [GuiControls](../../../src/Core/Public/GUI/Components.cs) 声明操作类型、尺寸、可用、选中和等待。用 `ViewContext.Language` 生成译文。删除和替换用 `ChoiceRequest.AsDialog`，安全操作排首位，业务复核原件。参考[预设库](../../../src/Mods/AuraTools/Tools/Settings/SettingsPresets.cs)。
4. 排版先分配宽度再测正文。覆盖窄宽、长译文、滚动首尾和重新定位。反馈分别验证悬停、按压、焦点、选中、禁用、等待和结果。音效沿用宿主音量，退出时终止动画和媒体请求。输入失焦改回原值、弹窗关闭同帧、重绑后释放按键都要单独检查。

### 选控件和检查操作

- 先判断生效时点。即时开关用 `Switch` 配标题，预设勾选用透明 `CheckBox`，命名选项互斥用 `Segments`。分开页标题、分组标题、正文和分类标签。参照[组件选型](../../../docs/GUI/业务/组件库.md#按玩家操作选择控件)。
- 搜索用 `Search`。固定图标、光标和框内清空位置。切人、切分类或切场景更新编辑会话，验证清空后继续输入和返回时的列表定位。选中、键盘焦点、鼠标悬停分别检验。
- 迁移已有页面先记录游戏和原 MOD 的入口、每行数据来源、可执行动作和返回位置。用真实玩家流程校对可编辑样张。避免从控件示例推导新增业务。
- 资源字段用 `ResourceSelector`。按[用途与对象](../../../docs/GUI/架构/主题与资源管理.md#业务用途与候选)在 `SettingSnapshot.GetResourceCandidates` 和 `NativeChoices` 读取普通选项。对象显示可读名称，创作素材从独立入口浏览，头像、立绘、选角图和动画帧分别查证。通过 `IPresentationApi.ResolveAppearance` 按用途请求形象，用本地化显示名，按真实身份复核。预览前后核对同地址换版、原件撤回、返回取消和同一音频再次试听。每次新试听递增播放序号，结束或失败只刷新当前视图。预设仅复核已勾选目标，重发保持原意图。

## 编写与复用

1. 先看已有控件和样式。动态列表用 GuiControls 和 ViewComponent 组合。用稳定业务身份做键。必要时提供 ViewDefinition 的返回键。作用域使用真实的房间、冒险或战斗；重算可见条件不得提交事务。
2. 有预制体时复用 [Unity 制作流程](../aura-produce-gui-art/SKILL.md)。发布只读摘要可参考 [Terrias 注册](../../../src/Mods/Terrias/Companions/SpiritArchive.cs) 和 [Core 组件契约](../../../src/Core/Public/GUI/GuiContracts.cs)。使用声明方清单中的 GUI 包，预制体根默认关闭，避免携带交互监听。发布有序文本槽位和可见范围。消费方按提供者、组件 ID、兼容版本解析，并准备缺失时的备用内容。
3. 控件更新先读业务已提交状态，在变化通知中刷新。原控件与新模型绑定代次分开。核对按下和释放之间的刷新、焦点输入期间的外部改值、列表重排、迟到的图像和窗口退出。对照[刷新规则](../../../docs/GUI/架构/数据绑定与刷新.md)和[窗口输入](../../../docs/GUI/业务/窗口与交互.md)。
4. 保留本人权限、原业务修订及在途操作。请求期间的只读查看不能成为管理入口。相同意图重发使用原回执。日志接入参考[诊断技能](../aura-instrument-diagnostics/SKILL.md)，按 GUI 类别检查绑定、释放与局部更新情况，避免记录表单内容。

### 图像和声音的使用期

- 用[加载与释放](../../../docs/GUI/架构/主题与资源管理.md#加载与释放)确定谁持有原件。窗口、控件、图鉴页和预览使用现有 Core 入口。换绑、翻页、异常重绘与关闭均清退旧绑定，临时隐藏仍要区分保留的画面和应取消的等候。
- 观察两个消费者共用一张图或一段声音时的先后退出。检查冷缓存与热缓存、临时覆盖与真实原件、切换玩家、迟到结果、原生控件复用和错帧。改资源持有时按需加 `resource-lifetime` 和显式 `unity-resources`。

### 场地闪回与卡牌残留

- 先画出宿主实际写图的所有入口。排查开局牌面、场地和战斗手牌时，同时查原生换材质、翻面完成与中断回调、内容热更新、异步加载和回池。区分组件暂时禁用与整个视觉根退出。参考[卡牌交接](../../../src/Core/Presentation/Media/NativeCardDeparture.cs)。
- 让档案读写、无关选择框开关和图标偏好各跑一轮。统计同帧受影响的对象，检查未改变的卡图、卡框、牌底及场地没有归还后重新申请。同一场地叠层只更新表现参数。静止镜头保留几何，移动、缩放、父变换和窗口变化要重算。
- 换场时分别持有当前画面和待显示画面。先复核归属、有效选择和首帧，再在同一帧交接。检查快速连换、失败、撤回、断线、重开和失效回调。未启用的根也要显式归还材质、网格和申请。
- 使用 [Unity 资源检查](../../../src/resource/UnityProject/Assets/Editor/BattlePresentationChecks.cs) 和[按需测试](../../../docs/测试/按需测试.md#战斗表现交接)。对照同速的原生、主题框、框与牌底、再加材质。分别判定原生文字提前淡出、额外图层残留、结束后回写和同名牌串图。

## 样张与验证

- 通用组件用 [CoreCommon](../../../src/resource/UnityProject/Assets/Preview/Components/CoreCommon.unity) 和 [CoreSettings](../../../src/resource/UnityProject/Assets/Preview/Components/CoreSettings.unity)，书卷用 [GuiComponents](../../../src/resource/UnityProject/Assets/Preview/GuiComponents.unity)。样例数据仅留在编辑器。改动预制体或清单后按[构建入口](../../../docs/构建发布/开发环境.md#通用界面组件)重建生成件与包。
- 用 [Test.ps1](../../../tools/Test/Test.ps1) 按影响选 `gui`、`menu`、`settings`、`views-and-input`、`components` 及直接业务。资源和音画联动另核对 `content`、`consistency`、`portrait`，检查真实单装与双装入口。通用资源显式指定 `-Case unity-components`，书卷指定 `-Case unity`。查看 `build/gui/` 的编辑器日志和样张，区分本机样字与游戏实际字形。
- 实机分别核对首次和再次打开、键鼠与手柄、分辨率、语言、焦点、音量和长帧。验证资源缺失、旧绑定、跨页返回和关闭释放。分开列出已构建、已安装、编辑器结果和实机结果。
