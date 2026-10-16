# 千面诸我·归一：基准图提示词存档

工具：内置 `image_gen.imagegen`，未使用 CLI/API key。每个阶段是独立图像操作，阶段4使用纯尺寸变换。

## 阶段1：主题源图

输入：用户图1，另存为 `reference-composition.png`。

```text
Style-transfer / recomposition of the provided reference into the stage-1 source image for a square fantasy roguelike card illustration. Preserve the reference's essential action and composition: a close three-quarter face on the right, a hand raising an expressive mask on the left, one uncovered eye looking through the narrow gap, the mask ABOUT TO be worn and not yet touching the face. Create a new organic fantasy mask in warm bone white and deep garnet red with very restrained antique gold accents, an elegant dark-haired adult witch in muted smoky violet. Theme: 千面诸我·归一, a person assembling her best remembered selves and calmly choosing to become them. The character's face, raised hand and mask form a single clear, compact organic silhouette, isolated on absolutely pure solid black #000000. SQUARE 1:1 image, subject comfortably inside all four edges with continuous black margin. High-quality painterly fantasy illustration with convincing volume, nuanced eyes, deliberately composed drapery. This is the detailed first stage, not yet the coarse simplified final icon. No card/UI frame, no writing, no numbers, no glyphs, no diagrams, no rings, no geometric emblems, no decorative background or scenery, no glow in the black background. Only face, mask, hand, and a small area of collar/hair. The immediately readable story is the last instant before donning a mask, not a portrait of someone already wearing one.
```

## 阶段2：手绘简化

输入：阶段1源图。风格参考：项目技能的 `reference-ember-cloak-card.png` 与 `reference-stellar-overture-turn.png`。

```text
Edit IMAGE 1 into stage 2 of this SAME card illustration. IMAGE 1 is the edit target; IMAGES 2 and 3 are examples of the target hand-painted brush character and degree of organic simplification only, NOT references for subject, shapes or palette. Preserve the three-quarter face on the right, mask on left, hand raising it and uncovered eye: it is about to be worn, not already worn. REFRAME the entire existing face-hand-mask subject as one compact isolated silhouette occupying about 68% of the square canvas height, with a continuous pure #000000 black margin on ALL FOUR edges; eliminate cropped hair/collar touching the border. This remains one subject with the original pose, just fitted within the card canvas. Reduce the foreground to FIVE visually distinct painted color families: bone ivory for both skin and mask, deep garnet red, smoky violet, muted antique gold, and a darker violet shadow. Merge hair into a few large strokes; remove fine strands, engraved filigree, beads, tiny flowers, jewelry, and elaborate clothing. Keep ONE simple carved sweep on the mask. Paint with clearly visible dry, rough hand-painted strokes and expressive coarse edges, broad organic color masses. Reduce facial anatomy to an eye wedge, cheek plane, small mouth and nose suggestion. Preserve the narrow BLACK GAP between mask and face so the about-to-don action is unmistakable. No gradients in the black backdrop, no text, borders, emblems, vector lines, circles, polygons, stars, HUD, particles or scene. Square 1:1, no frame. Do not imitate the reference cloak or astrolabe shapes.
```

## 阶段3：粗化

输入：阶段2图；同一组项目笔触参考。

```text
Edit IMAGE 1 as the third and final coarse stylization stage of the SAME illustration. Supporting images 2 and 3 constrain rough hand-painted treatment only. Keep the composition, pose, three-quarter face, single raised hand and mask, the uncovered eye and black gap before the mask touches the face. DO NOT invent a different illustration. Reduce the picture drastically for a readable 256x256 card icon: FOUR foreground color families only: bone ivory (face and mask), garnet red, smoky violet, and a restrained muted old-gold accent. Merge almost all shading into these large painted masses; black is the surrounding negative space and the intentional gaps. Turn remaining details into large blunt dry-brush strokes. Remove thin hair strands, small flecks, intricate eyelids, fine facial shading and tiny surface scratches. Hair should read as three or four broad violet sweeps; face as a simple ivory cheek/jaw plane, a single dark eye wedge with one small highlight, short mouth stroke; hand as one clear bent-finger silhouette. Keep only one or two broad red swirls and a modest gold edge on the organic mask. Flat large color grouping with rough painted boundaries, NOT vector or cel-shaded precision. Main subject stays fully within the square; ALL FOUR outer borders must be absolutely pure black #000000 and no subject touches them. Pure black fills every area outside the subject, no near-black background gradients, grain, vignette or glow. No text, frame, UI, geometric symbols, rings, extra objects or particles. Final should clearly read 'a woman is about to put on a mask' even very small. Do not increase complexity for this being the series signature card.
```

## 阶段3追加：背景修正

首次缩放后发现28个边缘像素不为纯黑；返回阶段3进行实际图像编辑，没有在阶段4阈值抠除背景。

```text
Precise background correction of this finished coarse painted card illustration. Preserve the existing woman, mask, hand, expression, pose, rough brush marks, four foreground color families and their relative arrangement. Do NOT add detail or redesign. Scale the existing isolated subject down by about 15 percent within the SAME square composition, leaving a generous uninterrupted completely empty margin on every side. Replace ALL of the surrounding backdrop with a perfectly uniform opaque pure RGB (0,0,0), hexadecimal #000000, including the entire outer 15% border. This is a flat black cutout background: absolutely no grain, texture, noise, dark purple pixels, vignette, light spill, gradients or near-black tint anywhere outside the subject. The black portions of the negative spaces inside the silhouette should also be clean flat black. Maintain broad organic painterly forms and the narrow black gap between mask and face. Output a square PNG with fully opaque black background. It is a technical background cleanup before downsampling to 256x256, not a new artistic interpretation.
```

## 阶段4：纯尺寸变换

Windows System.Drawing，正方形原图整体缩放到256×256；HighQualityBicubic、HighQuality像素偏移与合成、SourceCopy，TileFlipXY边缘采样。无裁切、背景抠除、阈值归零、重绘、重着色或构图变更。最终图单独检查尺寸、不透明度和四条边是否纯黑。
