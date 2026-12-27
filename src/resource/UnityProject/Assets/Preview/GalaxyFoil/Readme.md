# 银河战力党卡牌母版

用 Unity 6000.0.46f1 打开本仓库的 `src/resource/UnityProject`。进入 [GalaxyFoil.unity](GalaxyFoil.unity)，或选择 **Aura → GUI → 银河战力党卡牌母版**。在 Game 视图按 16∶9 查看。此目录只用于编辑器审阅，不引用游戏存档，也不注册内容。

选中场景根节点 `GalaxyFoil`，可在检视器中切换 `Edition`、`Theme Frame`、`Surface Foil` 和预览角度。播放后将指针移入卡片即可倾转，点击固定当前角度，再点释放。按 Esc 恢复预览角度。按 1 查看项目原图与旧框，按 2 看立体精修，按 3 看满版异画。在两种新画稿上按 B 开关主题卡框，按 F 开关卡面箔光和框面反射。定格后切换可以保持同一角度。

|预制体|主题框饰|卡面光效|
|---|---|---|
|[星辰序曲·启](Prints/Overture.prefab)|[晨星 · 金色星仪与蓝珐琅琴弦](Ornaments/Overture.png)|星盘刻度、五线谱、金属切面反射|
|[炽冕崩落](Prints/Crown.prefab)|[日耀 · 断金冠刃与红宝石](Ornaments/Crown.png)|冠尖放射纹、裂面高光与红晶|
|[花海的月夜](Prints/Moonlit.prefab)|[辉月 · 银月、珍珠与五瓣花](Ornaments/Moonlit.png)|月相圈、珠光衣褶与水波|

## 调整卡框装饰

[Ornaments](Ornaments) 的每张透明图集包含侧饰、费用座、右上徽记、护角和底部横饰。两版画稿共享同一套饰件。上护角比下护角短，给牌名两侧的徽章留出空间。

选中 [Materials](Materials) 中对应的 `Frame.mat`。调节 `Clasp height` 改变侧饰高度，`Jewel luster` 控制宝石高光，`Iridescence` 控制边框虹彩。五组取样区域按图集左上角起算，四个值依次是左边距、上边距、宽、高，单位为原图像素。修改后可在场景定格倾斜角度，按 F 查看饰件底色。

## 修改画面

- 在 [Prints](Prints) 打开预制体。`Print` 下的 `Relief` 与 `FullArt` 是两份独立画稿，`ThemeFrame` 是框饰，`Lettering` 保留可编辑的费用、牌名、品质、说明和词条。满版图会覆盖部分框线，更换时将同一张图赋给 `FullArt` 和 `ThemeFrame` 的 Texture。
- [Materials](Materials) 的每张画稿都有独立材质。调整 Film、Emboss、Etching 可改变虹彩、浮雕和刻纹。Light origin 与 Two picked details 用左上为原点的归一化画稿坐标，后者的 XY 与 ZW 分别指定两个反光位置。框的金属色、珐琅色和虹彩强度在同名 Frame 材质中调节。
- 立体精修保留方图构图，以重绘和表面明暗模拟浅浮雕。满版画稿独立构图，下缘渐暗。高光随角度变化，文字层不受扫光影响。预览使用本机宋体、微软雅黑和 Times New Roman 等字体。《炽冕崩落》只展示伤害公式，未代入战斗数值。
- [Art](Art) 保存六张无字画稿，[Reference](Reference) 保存项目原图和旧框快照。[Sources.json](Sources.json) 记录来源、尺寸、摘要及内置 imagegen 生成六张画稿和三张饰件图集的提示词。对照页使用母版文字排版。
