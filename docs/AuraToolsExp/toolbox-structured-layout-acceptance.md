# 妙妙工具结构化布局：实施与验收

2026-09-22。对应 [已确认设计](toolbox-structured-layout-design.md) 与
[游戏卡面目录方案](custom-card-artwork-catalog-design.md)。本轮改动已进入生产代码与游戏安装包。

## 实际改动

- 通用组件新增显式表单列、真正的字段宽度上限、同排字段布局、编辑区/预览区宽度规则、数据列规格和虚拟资源网格。
  标签、值、帮助的坐标由页面合同决定；Flow只保留在工具栏、次要动作和局部控件组合。
- 回放、BGM、出牌音效、开局、日志、自动战斗及模型参数迁移到连续表单。角色音频、语音和CG参数子页采用相同字段布局。
- 卡牌视觉拆为卡框、特效、映射三个任务页签，使用共享目标选择、滑块/数值组合、稳定动作栏和独立原生卡牌预览。
  切换页签不应用草稿，搜索也不会因候选显示上限而丢掉有效目标。
- 工坊属性使用480宽名称、160宽费用步进、240宽稀有度、320宽类型和560宽风味字段。
  主区与预览区拥有一致外边界，成品卡牌沿用原生DictionaryShowItem；缩放与输入保留原有草稿事务。
- 游戏卡面替换三项硬编码下拉框，支持搜索、来源筛选、真实缩略图、原图/成品切换以及窄窗预览抽屉。
  短窗中的原图和成品按内部视口等比适配，原图不会只露出上半部分。
- 皮肤增加资源预览，并区分候选预览和当前选择；资源/记录/方案/健康/大厅/开局列表采用声明的列规格。
  冒险详情以时间线、当前状态、关联战斗切换，保留已有数据和操作路径。

像素表情与蓝图继续保留专用主画布布局；停用的事件CG未重新开放，第三方详情仍由其提供者拥有。
没有为了UI验证启动训练、联机战斗、制卡或删除玩家记录。

## 卡面目录与兼容

目录使用运行时Addressables的Sprite定位元数据，加上生效Card表的Icon引用；按原始资源键去重，保留名称别名、引用卡牌和可确认的来源。
资源目录扫描不加载所有图片，可见网格按帧分批加载，共享缓存按产品及卡面类别管理。
页面关闭注销目录订阅，过期的缩略图请求不覆盖复用后的格子。

当前安装环境的实机结果为：

| 项目 | 结果 |
| --- | ---: |
| 原生资源键 | 300 |
| 生效Card的不同Icon引用 | 388 |
| 合并并去重后的目录项 | 394 |
| 1600×900首屏实际缩略图视图 | 25 |

数量来自当前游戏与已加载内容，并未写成生产常量。已验证三项旧模板之外的卡面、未被卡牌表引用的“思维交换”、
目录末项“黑曜骑士”以及不可用的“智慧之证4”。不可用项显示原因，保留原有草稿选择，不用占位图冒充请求成功。

TemplateIcon、UsePixels和Pixels继续使用原文档合同，没有为扩充目录升级schema或重写旧作品。
预览使用当前草稿或独立源卡元数据副本，中和InitScript，不调用Craft、不执行源卡的使用效果。

## 验证

| 检查 | 已验证内容 |
| --- | --- |
| 产品行为 | 2264条断言及工具自有内容检查通过 |
| 工坊独立Unity验证 | 96张捕获；输入、撤销、焦点、画布、字段宽度与预览布局检查通过 |
| 受控发布 | 生成Lua、实机XLua绑定、共享兼容、架构、资源、事务发布与DLL包完整性通过 |
| 生产实机 | 从当前目录枚举18个内置详情工厂，检查1600×900、1280×720、922×838、1024×640、1920×1080 |
| 结构一致性 | 值列起点与数据列误差≤1.1像素；字段不突破宽度上限；费用步进≤161；滑块手柄不随行高拉长 |
| 可达性与生命周期 | 子页返回、关闭/重开、窄窗预览、展开参数区、卡面目录订阅注销 |
| 卡面真实性 | 合并目录逐项覆盖资源键和Card引用；真实Sprite一致性、原生成品预览、失效引用保护与虚拟化 |

最终实机检查共134张捕获，全部通过；短窗原图完整适配视口的补充断言也通过。

## 实机截图与发布记录

| 页面 | 生产截图 |
| --- | --- |
| 战斗回放 | [共享列的连续表单](assets/layout-v3-implemented-20260922/replay.png) |
| 战斗背景音乐 | [音频文件与操作](assets/layout-v3-implemented-20260922/battle-bgm.png) |
| 卡牌视觉 | [卡框](assets/layout-v3-implemented-20260922/card-frame.png) · [特效与原生预览](assets/layout-v3-implemented-20260922/card-effect.png) |
| 卡牌属性 | [限宽字段与完整预览区](assets/layout-v3-implemented-20260922/card-properties.png) |
| 游戏卡面 | [资源目录](assets/layout-v3-implemented-20260922/artwork-browser.png) · [原生成品](assets/layout-v3-implemented-20260922/artwork-native-preview.png) |
| 卡面边界状态 | [缺失资源](assets/layout-v3-implemented-20260922/artwork-unavailable.png) · [1024×640完整原图](assets/layout-v3-implemented-20260922/artwork-narrow.png) |
| 其他页面族 | [皮肤](assets/layout-v3-implemented-20260922/skins.png) · [模型表单](assets/layout-v3-implemented-20260922/model-forms.png) |

归档：[实机报告](assets/layout-v3-implemented-20260922/game-ui-report.json)、
[卡面目录检查](assets/layout-v3-implemented-20260922/artwork-catalog-report.json)、
[发布与安装收据](assets/layout-v3-implemented-20260922/release-receipt.json)。

发布事务：`8e104524d98f4811a91941a80bfb054b`。
源输入指纹：`E3DEBFC91021A171B25F2AB16ADC0C0CF65741D9C0778B1A4819DF1696E1C86C`。
仓库包与游戏目录的AuraToolsExp Entry.dll哈希一致：

    F133CBF9B80887A82DD16309DFA2B6E6B2394BFE14FBE1264DA890B20E226C72

实机测试结束后已恢复本轮测试前的工具配置，清理临时探针；测试中的卡面更改只发生在未保存草稿中并在关闭前复原。
现有玩家作品、仓库卡牌、记录与模型没有被测试流程重写。

## 证据边界

实机截图来自生产DLL、当前游戏字体与当前安装资源。设计HTML与独立Unity宿主适配器不充当真实游戏资源证据。
对没有实际房间/记录的数据页，验证的是当前状态和公共列合同；不声称覆盖每一场真实多人会话或长时间媒体压力场景。
几何检查、功能检查与截图复核分开执行，捕获数量不替代视觉判断。

实现入口：
[表单组合](../../AuraToolsExp-Dev/Features/Settings/ToolboxDetailUi.Forms.cs)、
[布局组件](../../AuraToolsExp-Dev/Features/Settings/Components/ToolboxStructuredLayout.cs)、
[卡面目录](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardArtworkCatalog.cs)、
[卡面浏览器](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardArtworkBrowser.cs)、
[生产实机探针](../../tools/AuraToolsUiGameProbe/Structured.cs)。
