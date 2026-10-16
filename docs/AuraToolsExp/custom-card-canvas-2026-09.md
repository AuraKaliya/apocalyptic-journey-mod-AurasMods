# 卡牌工坊画布与图像入口

日期：2026-09-26。负责模块：AuraToolsExp / CustomCards。

画布是当前设计稿卡面的唯一最终数据源。外部文件和游戏卡面先转换为画布像素，原生预览与新生成成品消费同一份画布。设计稿仅用于一次性生成独立成品；本次未增加成品与设计稿之间的绑定。

## 已实现的交互

- 效果蓝图缩略图增加固定外框和独立底色；内部白色矩形继续表示当前视野，原有点击和平移行为保留。
- 稀有度选项使用“一阶／二阶／三阶”，数值仍是 1／2／3。
- 自绘画布提供 64×64、128×128，移除“模板”按钮和 32×32 编辑选项。
- 选择游戏卡面只预览素材，不更改设计稿或保存状态。点击“再创作”后，按当前画布尺寸等比完整放入、居中、透明补边，再切换到自绘页。
- 导入 PNG／JPG 后打开独立裁剪窗口。完整放入、裁剪铺满、拉伸填满使用同一套变换；正方形输出框、框外遮罩、拖动／缩放和转换后像素预览共同呈现结果。
- 裁剪操作停留在窗口临时状态，“确定”才提交尺寸与像素；取消不修改原画布。导入和再创作各作为一步编辑参与撤销。

转换继续使用 31 个不透明颜色加透明项，采样后匹配最近的 RGB 色板值；透明度不超过约 30% 时透明，其余映射为不透明色。双线性采样按透明度加权，避免透明像素中隐藏的 RGB 污染边缘颜色。原图现有的透明边距保留，不进行自动抠图。

## 数据与资源所有权

作品文档升至 v5，节点版本保持 2，Lua 运行库修订保持 5。新画布默认有效且独立；旧 `UsePixels=false` 只表示待转换的历史卡面，不能直接制作成品。

v1～v4 读取保留已有迁移链及旧稿备份。32×32 像素设计稿无损扩大为 64×64；旧外部卡面在打开编辑且可读取时转换为像素。转换失败或资源缺失时保留引用和草稿，允许保存／导出／修改，制作仍被阻挡。已生成的独立成品沿用原生标记 1／2，保留旧 32px 卡面解码支持。

`CustomCardImageSource` 只持有工作副本。游戏 Sprite 的顶点与 UV 用于恢复实际图像区域，包含图集裁剪和透明几何边界；GPU 回读支持不可读纹理，并恢复原渲染目标和颜色写入状态。缓存中的原 Sprite／纹理只借用，不销毁或修改。

文件导入保留约 8 MiB、宽高不超过 4096 的边界。当前宿主的图片解码同时包含 Span 和数组重载，.NET Framework 产品精确绑定经 Managed 反射核对的 `LoadImage(Texture2D, byte[], bool)`。实际文件解码已在隔离游戏验证，未额外发布框架或运行库 DLL。

## 验证

- 工坊专项：759 项断言通过，包括比例、透明补边、裁剪位移、拉伸、透明阈值、色板转换、旧 32px 迁移、旧外部卡面待处理状态和成品旧数据读取。
- AuraTools 全行为及拥有内容检查：2364 项断言通过，配置、协议和资源内容检查通过；未选择无关模型集成或媒体资源维护。
- Unity：113 个截图场景及交互通过，覆盖四种窗口尺寸、不可读图集取样、半透明回读、素材浏览不改稿、再创作与导入的撤销、裁剪取消／确认／中断销毁、资源释放和缩略图边框。
- [Unity 报告](../../output/unity/custom-cards/captures/report.json)的 [52 个生产源文件哈希](../../output/unity/custom-cards/production-source-hashes.json)与最终源文件一致。
- [隔离实机报告](../../output/game-acceptance/workshop-canvas-20260926/workshop/report.json)中 `canvasArtwork=true`：实际游戏素材转换、真实 PNG 文件解码、裁剪取消／确认、阶级选项映射、旧卡面自动转换均通过。
- 实机实际制作了一张临时卡牌，回读其压缩 RawData，确认完整携带已确认的 128px 画布；修改设计稿后成品保持独立。临时卡牌随后清理，仓库数量恢复。原用户存档未改变，无未处理异常。
- 已查看实际游戏的 `native-artwork-recreation.png`、`native-crop-preview.png`，以及窄窗口裁剪和缩略图截图。

主产品编译零警告、零错误，通过唯一发布事务更新仓库包，事务 ID `7f3964a6ba4948c3ad87014c34908ecf`。AuraTools Entry SHA256：`782C6C03144E1E388C8C7EE3AEA77D1D130708CEF97FFDB2BA4C16C622BFAC11`，与实机加载文件完全一致。

本次为定向验证与开发包发布，游戏验收使用隔离安装与存档副本；没有进行其他领域的 comprehensive 发布认证或完整战斗／联机验收。

## 实现入口

- [像素转换与迁移](../../AuraToolsExp-Dev/Features/CustomCards/CardBlueprintImage.cs)
- [图像读取与所有权](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardImageSource.cs)
- [裁剪预览窗口](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardCropDialog.cs)
- [游戏素材浏览](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardArtworkBrowser.cs)
- [画布与工作区](../../AuraToolsExp-Dev/Features/CustomCards/CustomCardWorkshop.cs)
- [图像行为验证](../../AuraToolsExp-Dev.Tests/CustomCardImageBehaviorTests.cs)
