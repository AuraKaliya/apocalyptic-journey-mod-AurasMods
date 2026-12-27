# 「流光」角色选取与控件分层导出

[可编辑母版](../../../src/resource/Terrias/GUI/Masters/Travel/Vesper/index.html)来自既有第三版「流光」工程，保留四张原始立绘、星空、样式、遮罩和 SVG。制作文件不参与游戏运行。人物名称由 [TerriusJourney](../../../src/Mods/Terrias/Adventure/TerriusJourney.cs) 按项目译名提供。角色预览与实际游玩资格分别判断。

在仓库根目录执行 `node tools/Build/TerriusVesper/export.cjs`。使用本机 Node.js 26.13.1、Playwright 1.62.1（Apache-2.0）和现有 Chrome。可用 `NODE_PATH` 指向本机 npm 模块目录，以 `CHROME_PATH` 指定浏览器。构建工具仅用于离线美术导出，不随 MOD 分发。临时目录为项目内的 `build/TerriusVesper`。

| [导出层](../../../src/resource/Terrias/GUI/World/Vesper) | 用途 |
| --- | --- |
| Sky、Orbit、Rays | 星空、独立星轨与流光 |
| Heading、Signature、Choose、Crest | 标题装饰、人物署名饰线、主按钮和选中描边 |
| Card 与角色标识 | 无文字的斜切卡面 |
| Focus 与角色标识 | 右侧柔边立绘及环境光 |

[WorldGallery](../../../src/Core/Public/Adventure/Worlds/WorldJourney.cs) 列出图层。发布清单按文件登记，Core 校验包和来源后提供纹理，挂载时由页面持有，切页和关闭归还。系统字体只在选角时创建，未覆盖的字形回退到宿主字体。循环、手柄焦点、点击区域、拖动和访客等待回执使用游戏侧逻辑。美术参考页中的网页操作与本地偏好不参与世界选择或保存。

## 书卷和战斗控件

同一套 Node、Playwright 和 Chrome 环境下，在仓库根运行 `node tools/Build/TerriusVesper/controls.cjs`。以[控件矢量母版](../../../src/resource/Terrias/GUI/Masters/Travel/Vesper/controls.cjs)为源，同时产出 [Controls.png](../../../src/resource/Terrias/GUI/World/Vesper/Controls.png) 和 [TravelPrints.cs](../../../src/resource/UnityProject/Assets/Core/GUI/TravelPrints.cs)。两个文件配套更新。图集使用 2048 × 1280 透明画布，以双倍分辨率绘制。每格留 4 个设计单位的隔离带。长按钮和短按钮各有自己的边饰。所有文字、生命、出手序号及按键都在运行期填入。

[TravelControls](../../../src/resource/UnityProject/Assets/Core/GUI/TravelControls.cs) 为书签、普通操作、当前条目、邀请和离开分别选择底板。每个按钮使用独立热区，位移和缩放只施加到内部视觉层。[TravelInsignia](../../../src/resource/UnityProject/Assets/Core/GUI/TravelInsignia.cs) 用圆形网格读取现有 Arcana 术式图，不复制贴图。队伍、出手顺序和回响按各自状态更新，不在图集内固定文字或配色。

通过 [Unity 交互检查](../../../src/resource/UnityProject/Assets/Editor/GUI/TravelControlChecks.cs) 用现有控件渲染队伍、术式、书页、行囊与试炼两档样张。输入、同轮名单变化和实机检查路径见[特瑞厄斯验收](../../../docs/测试/特瑞厄斯.md#书卷和战斗控件)。
