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

## 编写与复用

1. 先看已有控件和样式。动态列表用 GuiControls 和 ViewComponent 组合。用稳定业务身份做键。必要时提供 ViewDefinition 的返回键。作用域使用真实的房间、冒险或战斗；重算可见条件不得提交事务。
2. 有预制体时复用 [Unity 制作流程](../aura-produce-gui-art/SKILL.md)。发布只读摘要可参考 [Terrias 注册](../../../src/Mods/Terrias/Companions/SpiritArchive.cs) 和 [Core 组件契约](../../../src/Core/Public/GUI/GuiContracts.cs)。使用声明方清单中的 GUI 包，预制体根默认关闭，避免携带交互监听。发布有序文本槽位和可见范围。消费方按提供者、组件 ID、兼容版本解析，并准备缺失时的备用内容。
3. 控件更新先读业务已提交状态，在变化通知中刷新。原控件与新模型绑定代次分开。核对按下和释放之间的刷新、焦点输入期间的外部改值、列表重排、迟到的图像和窗口退出。对照[刷新规则](../../../docs/GUI/架构/数据绑定与刷新.md)和[窗口输入](../../../docs/GUI/业务/窗口与交互.md)。
4. 保留本人权限、原业务修订及在途操作。请求期间的只读查看不能成为管理入口。相同意图重发使用原回执。日志接入参考[诊断技能](../aura-instrument-diagnostics/SKILL.md)，按 GUI 类别检查绑定、释放与局部更新情况，避免记录表单内容。

新增样例放进编辑器 [GuiComponents](../../../src/resource/UnityProject/Assets/Preview/GuiComponents.unity)。按变化范围构建 GUI 和 Release 包。使用 [Test.ps1](../../../tools/Test/Test.ps1) 按影响选择 gui、menu、settings、views-and-input 或具体业务。资源改动再显式选择 unity。分别记录首次及重复打开的等待、长帧、焦点和画面，离线逻辑结果不能代替实机验收。核对控件复用、降级、失效句柄和窗口关闭。分别陈述构建结果、安装状态与实机观察。
