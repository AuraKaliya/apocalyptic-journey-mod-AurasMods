"""Expand editable art concepts into prompts. Does not call a model or edit images."""
import csv
import json
from pathlib import Path

root = Path(__file__).resolve().parent
repo = root.parents[4]
spec = json.loads((root / "concepts.json").read_text(encoding="utf-8"))
with (repo / "Terrias/Text/Card/thousand_selves.csv").open(encoding="utf-8-sig", newline="") as file:
    live = {row["Id"].lstrip("*"): row for row in csv.DictReader(file) if row["Id"] != "唯一标识"}
assert len(spec["cards"]) == 13
assert {card["id"] for card in spec["cards"]} == set(live) - {"staff"}
prompt_dir = root / "prompts"
prompt_dir.mkdir(exist_ok=True)

book = [
    "# 千面诸我：面具、少女、木偶卡面提示词", "",
    "状态：第一版提示词提案，尚未生成本轮新图，尚无获批系列基准。读取第三轮开发后的实际Data/Text效果，覆盖13张构筑卡。衍生【诸我·法杖敲头】继续按已确认要求复用原生图像。", "",
    "## 三种主体的关系", "", spec["visual_premise"], "", spec["identity"], "",
    "单卡保持一个主要动作、一处焦点；少女与木偶可以只呈现头肩、侧脸或手部。各卡通过构图和动作区分，避免机械重复同一持面姿势。", "",
    "## 配色与风格", "", spec["palette"], "",
    "继承项目样图的手绘色块、粗糙笔触、有机轮廓与简化程度。样图中的深蓝底、星轨、球体或几何形状不作为新卡内容。四周纯黑；最终256×256；无文字、边框或UI；不按稀有度提高复杂度。", "",
    "## 模型与执行边界", "",
    "用户指定GPT-Image2.5，并已确认使用已登录的Edge网页ChatGPT绘图，不走API密钥路线。提示词与三个实际图像阶段保持不变。待网页可操作后，检查可见的图像生成入口；不把在提示词中写模型名称当作实际选型证据。", "",
    "官方依据：[ChatGPT Images 2.5](https://openai.com/index/introducing-chatgpt-images-2-5/)、[图像提示词指南](https://developers.openai.com/api/docs/guides/image-prompting)。API型号Sunburst仅保留作资料参考，不代表本轮实际调用。", "",
    "当前接入情况：本会话浏览器工具只列出Codex内置浏览器，Edge未连接；内置浏览器也未登录ChatGPT。没有提交生成任务。接入Edge后先绘制归一基准，再进行系列评审。可在消息输入框通过@选择Edge或目标标签页；[官方浏览器扩展指南](https://learn.chatgpt.com/docs/chrome-extension)说明了连接与设置入口。", "",
    "## 主题总览", "", "| 卡牌 | 当前效果 | 主题 | 主要画面区别 |", "| --- | --- | --- | --- |",
]
jobs = []
for card in spec["cards"]:
    row = live[card["id"]]
    book.append(f"| {row['Name']} | {row['Description']} | {card['theme']} | {card['focus']} |")
    stage1 = "\n\n".join([
        "以下卡名和机制仅供理解，不要把文字或数字画进图中。\n" + spec["global_stage1"],
        "卡名：" + row["Name"] + "\n效果：" + row["Description"],
        "本系列人物约定：" + spec["identity"], spec["palette"],
        "本卡主题：" + card["theme"], "构图：" + card["composition"],
        "具体画面：" + card["scene"], "必须一眼读出：" + card["must_read"],
        "本卡特别避免：" + card["avoid"],
    ])
    if card["id"] == "unity":
        stage1 += "\n\n原图只作为脸与面具近距离并置、即将戴上的动作和取景参考，重新设计为本系列人物，不复制原图服饰细节、背景或其他装饰。木偶作为新增主体融入同一轮廓组。"
    preservation = "\n\n本卡必须保留：" + card["must_read"] + "\n本卡避免：" + card["avoid"]
    stages = {"stage1": stage1, "stage2": spec["global_stage2"] + preservation,
              "stage3": spec["global_stage3"] + preservation}
    files = {}
    for stage, prompt in stages.items():
        path = prompt_dir / f"{card['id']}-{stage}.txt"
        path.write_text(prompt + "\n", encoding="utf-8")
        files[stage] = path.relative_to(repo).as_posix()
    out = (root / card["id"]).relative_to(repo).as_posix()
    jobs.append({
        "id": card["id"], "name": row["Name"], "current_effect": row["Description"],
        "theme": card["theme"], "requested_model": spec["requested_model"],
        "api_model": spec["recommended_api_model"], "status": "prompt-ready", "prompt_files": files,
        "image_steps": [
            {"stage": 1, "operation": "generate", "output": out + "/01-theme-source.png"},
            {"stage": 2, "operation": "edit-stage1", "output": out + "/02-painted-4-6.png"},
            {"stage": 3, "operation": "edit-stage2", "output": out + "/03-coarse-3-5.png"},
            {"stage": 4, "operation": "resize-only", "size": [256, 256], "output": out + "/04-final-256.png"},
        ],
    })

book += ["", "## 第一阶段：逐卡主题提示词", "",
         "调用时，将下方共同约束与对应卡牌段落拼接。prompts目录中的每份stage1.txt已经完整拼接，可以直接使用。",
         "", "### 共同约束", "", spec["global_stage1"], "", "人物和配色统一使用上文约定。"]
for card in spec["cards"]:
    book += ["", "### " + live[card["id"]]["Name"] + "｜" + card["theme"], "",
             "当前效果：" + live[card["id"]]["Description"], "", "构图：" + card["composition"], "",
             card["scene"], "", "必须保留：" + card["must_read"], "", "避免：" + card["avoid"]]
book += [
    "", "## 第二阶段：编辑主题源图，手绘简化", "", spec["global_stage2"], "",
    "输入必须包含本卡阶段1实际产物与项目风格参考；系列基准获批后，也必须加入获批基准。不能用新的文字生成替代对上阶段图像的编辑。", "",
    "## 第三阶段：编辑阶段2，粗化成最终画风", "", spec["global_stage3"], "",
    "以本卡阶段2实际图像作为编辑目标，保留must_read。背景若未达到纯黑，在这个阶段修正；不得在最终缩放时暗中抠图、换底或裁切。", "",
    "## 第四阶段与基准评审", "",
    "仅将通过第三阶段检查的正方形图等比例高质量缩小到256×256，不裁切、不重绘、不改色。先完成【归一】的四阶段并查看最终图，记录硬门槛、反向分析和评分。通过评审并获得用户明确批准后，才绘制其他12张。", "",
    '该顺序来自项目[卡面技能](../../../.codex/skills/terrias-card-art-style/SKILL.md)的要求：“Stop and wait for explicit approval before drawing the rest of the series.” 先前unity目录的候选并未获批，而且没有木偶主体，因此保留作历史参考，不作为本轮已批准基准。', "",
    "## 衍生牌", "", spec["derived_card"]["art_policy"], "",
    "生成完成后还需单独安装获批资源并验证Data引用。本提示词阶段不改游戏卡牌效果、不替换现有资源。", "",
]
book_path = repo / "docs/Terrias/design/24-千面诸我面具少女木偶卡面提示词.md"
book_path.write_text("\n".join(book), encoding="utf-8")
(root / "prompts.json").write_text(json.dumps({
    "schema_version": 1, "status": spec["execution_status"], "benchmark_id": "unity",
    "execution_channel": spec["execution_channel"], "preferred_browser": spec["preferred_browser"],
    "benchmark_approved": False, "source": "Terrias/Text/Card/thousand_selves.csv",
    "style_references": spec["style_references"], "composition_reference": spec["composition_reference"],
    "jobs": jobs, "derived_card": spec["derived_card"],
}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
print(json.dumps({"cards": len(jobs), "prompt_files": len(list(prompt_dir.glob("*.txt"))),
                  "book": str(book_path), "images_generated": 0}, ensure_ascii=False))
