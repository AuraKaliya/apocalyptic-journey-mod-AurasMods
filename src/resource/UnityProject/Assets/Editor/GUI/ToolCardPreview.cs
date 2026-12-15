using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // PreviewComponents works without a test run. PreviewStudio uses only the isolated
        // player's rendered settings tree, including the live category order and active controls.
        static void ToolCardGuide(Library library, Transform canvas, List<Object> temporary, bool snapshot=false)
        {
            var menu = snapshot ? null : Menu();
            var section = snapshot ? null : menu.categories.Single(c => c.id == "gameplay");
            Dictionary<string,StudioPart> view=null;
            if(snapshot)
            {
                var parts=JsonUtility.FromJson<StudioSample>(File.ReadAllText(Path.Combine(Output,"ToolCards.json"))).Items;
                view=parts.ToDictionary(p=>p.Key);
                foreach(var part in parts)part.Children=part.ChildKeys.Select(k=>view[k]).ToArray();
                if(!view["Category/gameplay"].Selected || !view["Fold/gameplay/refresh"].Selected)
                    throw new InvalidDataException("Expected the gameplay page with refresh settings expanded.");
            }
            IEnumerable<(string id,string label,string icon,bool selected)> Categories()
            {
                if(snapshot)
                {
                    foreach(var item in view["Rail"].Children.Where(c=>c.Role=="Category"))
                        yield return (item.Key.Substring("Category/".Length),item.Text,
                            item.Resource.Substring("settings.category/".Length),item.Selected);
                    yield break;
                }
                foreach(var item in menu.categories)
                    yield return (item.id,item.title+"  "+(item.id=="all"?menu.categories.Sum(c=>c.groups.Length):item.groups.Length),
                        item.icon,item==section);
            }
            var samples = new Dictionary<string, string>
            {
                ["start"]="设置开局卡牌与遗物", ["random"]="随机选择职业与使魔", ["cards"]="设计效果蓝图与绘制卡面",
                ["refresh"]="每次战斗奖励可刷新 1 次", ["meal"]="一次最多享用 64 份食物", ["vault"]="从冒险地图快捷打开保险箱"
            };
            RectTransform Add(Transform parent, string id, string name, int height=0)
            {
                var go=Object.Instantiate(library.Prefab(id),parent,false);
                go.name=name;
                var size=go.GetComponent<LayoutElement>();
                size.minWidth=size.preferredWidth=0;
                size.flexibleWidth=1;
                if(height>0)size.minHeight=size.preferredHeight=height;
                go.SetActive(true);
                return (RectTransform)go.transform;
            }
            RectTransform Panel(Transform parent, string name, string role, bool vertical=false)
            {
                var panel=Add(parent,vertical?"Column":"Row",name);
                var layout=panel.GetComponent<HorizontalOrVerticalLayoutGroup>();
                ToolCardSurface.Panel(role,layout,panel.GetComponent<Image>());
                return panel;
            }
            void Caption(Transform parent,string name,string caption,bool hint)
            {
                var go=Add(parent,"Label",name,hint?22:27);
                var text=go.GetComponent<TMP_Text>();
                text.text=caption;
                text.alignment=TextAlignmentOptions.MidlineLeft;
                text.margin=new Vector4(3,0,3,0);
                text.fontSize=hint?19:23;
                text.color=hint?new Color(.8f,.78f,.82f):Gold;
            }
            var page=Rect("ToolCards",canvas);
            page.sizeDelta=new Vector2(962,874);
            var rail=Add(page,"Column","Rail");
            var body=Add(page,"Column","Content");
            Anchor(rail,.018f,.02f,.265f,.975f);
            Anchor(body,.28f,.02f,.982f,.975f);
            foreach(var column in new[]{rail,body})
            {
                var layout=column.GetComponent<VerticalLayoutGroup>();
                layout.padding=new RectOffset(16,16,16,16);
                layout.spacing=8;
            }
            Add(rail,"Heading","Heading",56).Find("Label").GetComponent<TMP_Text>().text=snapshot?view["CategoriesTitle"].Text:"工具分类";
            foreach(var category in Categories())
            {
                var tab=Add(rail,"Tab","Category-"+category.id,52);
                var label=tab.Find("Label").GetComponent<TMP_Text>();
                label.text=category.label;
                label.color=category.selected?new Color(1,.91f,.65f):new Color(.865f,.82f,.85f);
                label.margin=new Vector4(41,4,6,4);
                label.fontSize=22;
                tab.GetComponent<Image>().color=new Color(.085f,.072f,.18f,.88f);
                tab.Find("Selection").gameObject.SetActive(category.selected);
                tab.Find("Frame").GetComponent<CanvasGroup>().alpha=category.selected?1:.54f;
                if(!SetIcon(tab.Find("Icon"),category.icon,temporary))throw new InvalidDataException(category.icon);
            }
            Add(body,"Heading","Heading",56).Find("Label").GetComponent<TMP_Text>().text=snapshot?view["PageTitle"].Text:section.title;
            var search=Add(body,"SearchBox","Search",52);
            SetIcon(search.Find("Icon"),"search",temporary);
            search.Find("Viewport/Hint").GetComponent<TMP_Text>().text=snapshot?view["DirectorySearch"].AccessibleName:"搜索全部分类";
            var scroll=Add(body,"Scroll","Options");
            scroll.GetComponent<Image>().color=new Color(.023f,.02f,.105f,.57f);
            var list=scroll.GetComponent<ScrollRect>().content;
            var stack=list.GetComponent<VerticalLayoutGroup>();
            stack.padding=new RectOffset(4,4,4,6);
            stack.spacing=8;
            var ids=snapshot?view["CategoryItems/gameplay"].Children.Select(c=>c.Key.Substring("Module/gameplay/".Length)):
                section.groups.Select(g=>g.id);
            foreach(var id in ids)
            {
                var group=snapshot?null:section.groups.Single(g=>g.id==id);
                string key="gameplay/"+id;
                var slots=snapshot?view["Actions/"+key].Children:null;
                bool toggle=snapshot?slots[1].Role=="Switch":!string.IsNullOrEmpty(group.toggle);
                bool entry=snapshot?slots[0].Kind=="Button":!string.IsNullOrEmpty(group.entry);
                bool open=snapshot?slots[2].Selected:id=="refresh";
                bool fold=snapshot?slots[2].Resource=="tool.disclosure":group.items.Length>(toggle?1:0)+(entry?1:0);
                bool enabled=snapshot?slots[1].Selected:id=="random"||id=="meal";
                string iconId=snapshot?view["Emblem/"+key].Resource:group.icon;
                var card=Panel(list,id,"tool.card",true);
                var head=Panel(card,"Header","tool.header");
                var identity=Panel(head,"Identity","tool.identity");
                var actions=Panel(head,"ToolActions","tool.actions");
                ToolCardSurface.Cell("tool.card",head.gameObject,0);
                ToolCardSurface.Cell("tool.header",identity.gameObject,0);
                ToolCardSurface.Cell("tool.header",actions.gameObject,1,(toggle?1:0)+(entry?1:0));
                var icon=Rect("Icon",identity);
                var graphic=icon.gameObject.AddComponent<Image>();
                if(!SetIcon(icon,iconId,temporary))throw new InvalidDataException(iconId);
                graphic.preserveAspect=true;
                graphic.color=ToolCardSurface.Ivory;
                ToolCardSurface.Cell("tool.identity",icon.gameObject,0);
                var copy=Add(identity,"Column","Caption");
                var layout=copy.GetComponent<VerticalLayoutGroup>();
                layout.spacing=3;
                layout.padding=new RectOffset(2,4,1,1);
                copy.GetComponent<Image>().color=Color.clear;
                ToolCardSurface.Cell("tool.identity",copy.gameObject,1);
                Caption(copy,"Title",snapshot?view["ModuleTitle/"+key+"/Title"].Text:group.title,false);
                Caption(copy,"Summary",snapshot?view["ModuleTitle/"+key+"/Hint"].Text:samples[id],true);
                var action=entry?Add(actions,"TextButton","Entry"):Panel(actions,"Gap","tool.slot",true);
                if(entry)
                {
                    var text=action.Find("Label").GetComponent<TMP_Text>();
                    text.text=snapshot?slots[0].Text:toggle?"设置":"进入";
                    StudioLayout.Command(action.GetComponent<Image>(),text,false);
                    text.color=Gold;
                }
                var slider=toggle?Add(actions,"Switch","Toggle"):Panel(actions,"Gap","tool.slot",true);
                if(toggle&&enabled)
                {
                    var knob=(RectTransform)slider.Find("Track/Travel/Handle");
                    knob.anchorMin=knob.anchorMax=new Vector2(1,.5f);
                    knob.anchoredPosition=Vector2.zero;
                    knob.Find("Gem").GetComponent<Image>().color=GemOn;
                }
                var arrow=Rect("Disclosure",actions);
                slider.gameObject.SetActive(toggle);
                action.gameObject.SetActive(entry);
                bool restore=snapshot&&slots[2].Resource=="tool.restore";
                if(fold||restore)ToolCardSurface.Symbol(arrow.gameObject.AddComponent<Image>(),restore,open);
                ToolCardSurface.Cell("tool.actions",action.gameObject,0);
                ToolCardSurface.Cell("tool.actions",slider.gameObject,1);
                ToolCardSurface.Cell("tool.actions",arrow.gameObject,2);
                if(open)
                {
                    var field=snapshot?view["Details/"+key].Children.Single().Children:null;
                    if(snapshot && (field.Length!=2 || field[1].Kind!="ConfirmedInput"))
                        throw new InvalidDataException("Expected a single numeric refresh field.");
                    var details=Panel(card,"Details","tool.details",true);
                    ToolCardSurface.Cell("tool.card",details.gameObject,1);
                    var row=Add(details,"Row","Limit");
                    row.GetComponent<Image>().color=Color.clear;
                    var fields=row.GetComponent<HorizontalLayoutGroup>();
                    fields.padding=new RectOffset(12,12,6,6);
                    fields.spacing=8;
                    var label=Add(row,"Label","Name",32);
                    label.GetComponent<LayoutElement>().flexibleWidth=3;
                    var name=label.GetComponent<TMP_Text>();
                    name.text=snapshot?field[0].Text:"刷新次数（0 为不限）";
                    name.fontSize=23;
                    name.color=Gold;
                    name.alignment=TextAlignmentOptions.MidlineLeft;
                    var edit=Add(row,"InputField","Edit",52);
                    edit.GetComponent<LayoutElement>().minWidth=80;
                    edit.GetComponent<TMP_InputField>().enabled=false;
                    edit.Find("Viewport/Value").GetComponent<TMP_Text>().text=snapshot?field[1].Text:"1";
                    edit.Find("Viewport/Hint").gameObject.SetActive(false);
                }
            }
            var exit=Add(body,"Label","Escape",31).GetComponent<TMP_Text>();
            exit.text=snapshot?view["ReturnHint"].Text:"Esc  关闭设置";
            exit.fontSize=22;
        }

        static void CheckToolCards(Transform page)
        {
            var list=page.Find("Content/Options").GetComponent<ScrollRect>().content;
            var reference=list.Find("start/Header/ToolActions");
            foreach(RectTransform card in list)
            {
                var head=card.Find("Header");
                var actions=head.Find("ToolActions");
                var command=actions.GetChild(1).gameObject.activeSelf?actions.GetChild(1):actions.GetChild(0);
                if(Mathf.Abs(command.position.x-reference.GetChild(1).position.x)>.5f||
                    Mathf.Abs(actions.GetChild(2).position.x-reference.GetChild(2).position.x)>.5f)
                    throw new InvalidDataException("Tool action columns drifted: "+card.name);
                var entry=(RectTransform)actions.GetChild(0);
                if(entry.gameObject.activeSelf)
                {
                    var label=entry.Find("Label").GetComponent<TMP_Text>();
                    if(!entry.Find("CommandTrim")||entry.rect.height<38||label.isTextTruncated||
                        label.preferredWidth>entry.rect.width-10)
                        throw new InvalidDataException("Tool entry caption or edge clipped: "+card.name);
                }
                if(!head.Find("Identity/Icon").GetComponent<Image>().sprite||head.Find("Identity/Caption").GetComponent<RectTransform>().rect.width<210)
                    throw new InvalidDataException("Missing tool art or unusable caption: "+card.name);
            }
            var details=(RectTransform)list.Find("refresh/Details");
            Inside((RectTransform)details.parent,details);
        }
    }
}
