# 剧情与旅途角色

先查[场景契约](../../../../src/Core/Public/Presentation/ScenePresentation.cs)、[Core 选择与挂载](../../../../src/Core/Presentation/Media/Scenes/ScenePortraits.cs)和[旅途角色登记](../../../../src/Mods/Terrias/Presentation/TravelPortraits.cs)。查当前工作树的实际进度。有些分支不含旅途模块，这时以存在的接点为准。

- 声明具体对象和场景槽位。核对提供者、固定资源版本、对话或使魔用途。使魔按本次选中对象取形象。先确认对话框、发言侧、裁切、安全区和切换时机，再选角色原稿。与备战同名的角色可使用不同的动作和画布。
- 本机工作区为 `相关资源工程/live2D制作/Travel`。看[制作入口](../../../../tools/Build/TravelPortraits/Export.ps1)和[工程构建](../../../../tools/Build/TravelPortraits/Export.kt)后再决定是否重建。先核对已有手改和覆盖目标。旅途示例使用单图集、海报与待机，附加形变需要相应的混合形状参数类型。
- [当前检查器](../../../../tools/Verification/Test-TravelPortraits.py)查九个对象、海报与画布、实际形变和 6 秒循环。传 `--root src/resource/Terrias/Resources/Travel --core <游戏原生库路径>`。只有对应对象才检查 `ParamAttentionX`、`ParamAttentionY` 和 `ParamOffer`。这些名称及采样数量只适用于此路径。
- 回到场景检查首次显示、连续换人、失焦、取消、关闭和重开。检查输入是否由可见角色处理，上一位的临时动作与迟到加载是否影响下一位。换形象失败时记录实际保留的画面。数值验证之外，实际文字遮挡、触控位置和返回焦点需要游戏内确认。
