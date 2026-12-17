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
                ToolCardSurface.Panel(role,layout,panel.GetComponent<Image>(),Theme(library));
                return panel;
            }
            RectTransform Glyph(Transform parent,string name,string role,bool selected=false,string text="")
            {
                var button=Add(parent,"TextButton",name);
                var label=button.Find("Label").GetComponent<TMP_Text>();
                label.text=text;
                label.color=Gold;
                ToolCardSurface.Symbol(button.GetComponent<Image>(),label,role,selected,Theme(library));
                return button;
            }
            void Caption(Transform parent,string name,string caption,bool hint)
            {
                var go=Add(parent,"Label",name,hint?22:27);
                var text=go.GetComponent<TMP_Text>();
                text.text=caption;
                text.alignment=TextAlignmentOptions.MidlineLeft;
                text.margin=Vector4.zero;
                text.fontSize=hint?18:23;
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
                bool fold=snapshot?view.ContainsKey("Fold/"+key):group.items.Length>(toggle?1:0)+(entry?1:0);
                bool open=fold&&(snapshot?view["Fold/"+key].Selected:id=="refresh");
                if(snapshot&&(slots.Length!=3||fold!=view["Identity/"+key].Children.Any(c=>c.Resource=="tool.disclosure")||
                    slots.Any(c=>c.Resource=="tool.disclosure")||entry&&slots[0].Resource!=(toggle?"tool.gear":fold?"tool.entry":"tool.launch")))
                    throw new InvalidDataException("Tool action placed outside its own region: "+key);
                bool enabled=snapshot?slots[1].Selected:id=="random"||id=="meal";
                string iconId=snapshot?view["Emblem/"+key].Resource:group.icon;
                var card=Panel(list,id,"tool.card",true);
                var head=Panel(card,"Header","tool.header");
                var identity=Panel(head,"Identity","tool.identity");
                var actions=Panel(head,"ToolActions","tool.actions");
                ToolCardSurface.Cell("tool.card",head.gameObject,0);
                ToolCardSurface.Cell("tool.header",identity.gameObject,0,fold);
                ToolCardSurface.Cell("tool.header",actions.gameObject,1);
                var icon=Rect("Icon",identity);
                var graphic=icon.gameObject.AddComponent<Image>();
                if(!SetIcon(icon,iconId,temporary))throw new InvalidDataException(iconId);
                graphic.preserveAspect=true;
                graphic.color=Color.white;
                ToolCardSurface.Cell("tool.identity",icon.gameObject,0);
                var copy=Add(identity,"Column","Caption");
                var layout=copy.GetComponent<VerticalLayoutGroup>();
                layout.spacing=3;
                layout.padding=new RectOffset(0,4,1,1);
                copy.GetComponent<Image>().color=Color.clear;
                ToolCardSurface.Cell("tool.identity",copy.gameObject,1);
                Caption(copy,"Title",snapshot?view["ModuleTitle/"+key+"/Title"].Text:group.title,false);
                string summary=snapshot?(view.TryGetValue("ModuleTitle/"+key+"/Hint",out var hint)?hint.Text:""):
                    id=="refresh"?"已设为 每次奖励 1 次":id=="meal"?"每批最多 64 份":"";
                if(!open&&summary.Length!=0)Caption(copy,"Summary",summary,true);
                if(fold)
                {
                    var disclosure=Glyph(identity,"Disclosure","tool.disclosure",open);
                    ToolCardSurface.Cell("tool.identity",disclosure.gameObject,2);
                }
                var action=entry?Glyph(actions,"Entry",toggle?"tool.gear":fold?"tool.entry":"tool.launch",false,
                    snapshot?slots[0].Text:toggle?"设置":"进入"):Rect("NoEntry",actions);
                var slider=toggle?Add(actions,"Switch","Toggle"):Rect("NoSwitch",actions);
                if(toggle&&enabled)
                {
                    var knob=(RectTransform)slider.Find("Track/Travel/Handle");
                    knob.anchorMin=knob.anchorMax=new Vector2(1,.5f);
                    knob.anchoredPosition=Vector2.zero;
                    knob.Find("Gem").GetComponent<Image>().color=GemOn;
                }
                slider.gameObject.SetActive(toggle);
                action.gameObject.SetActive(entry);
                bool restore=snapshot?slots[2].Resource=="tool.restore":id=="start";
                var reset=restore?Glyph(actions,"Reset","tool.restore"):Rect("NoReset",actions);
                reset.gameObject.SetActive(restore);
                ToolCardSurface.Cell("tool.actions",action.gameObject,0);
                ToolCardSurface.Cell("tool.actions",slider.gameObject,1);
                ToolCardSurface.Cell("tool.actions",reset.gameObject,2);
                if(open)
                {
                    var field=snapshot?view["Details/"+key].Children.Single().Children:null;
                    if(snapshot && (field.Length<2 || field[1].Resource!="gui.stepper" ||
                        field[1].Children.Length!=4 || field[1].Children[1].Kind!="ConfirmedInput" ||
                        field.Skip(2).Any(node=>node.Resource!="tool.restore")))
                        throw new InvalidDataException("Expected a refresh stepper with an unlimited option.");
                    var details=Panel(card,"Details","tool.details",true);
                    ToolCardSurface.Cell("tool.card",details.gameObject,1);
                    var row=Add(details,"Row","Limit");
                    row.GetComponent<Image>().color=Color.clear;
                    var fields=row.GetComponent<HorizontalLayoutGroup>();
                    fields.padding=new RectOffset(12,12,6,6);
                    fields.spacing=8;
                    fields.childForceExpandWidth=fields.childForceExpandHeight=false;
                    fields.childAlignment=TextAnchor.MiddleLeft;
                    var name=Add(row,"Column","Name");
                    name.GetComponent<Image>().color=Color.clear;
                    name.GetComponent<LayoutElement>().flexibleWidth=3;
                    var captionLayout=name.GetComponent<VerticalLayoutGroup>();
                    captionLayout.padding=new RectOffset(0,4,1,1);
                    captionLayout.spacing=3;
                    Caption(name,"Title",snapshot?field[0].Children[0].Text:"每次奖励刷新次数",false);
                    var stepper=Add(row,"Row","Stepper");
                    stepper.GetComponent<Image>().color=Color.clear;
                    var size=stepper.GetComponent<LayoutElement>();
                    size.minWidth=size.preferredWidth=324;
                    size.flexibleWidth=0;
                    var cells=stepper.GetComponent<HorizontalLayoutGroup>();
                    cells.padding=new RectOffset();
                    cells.spacing=0;
                    cells.childForceExpandHeight=cells.childForceExpandWidth=false;
                    cells.childAlignment=TextAnchor.MiddleLeft;
                    var samples=new[]{"−","1","＋","不限"};
                    for(int i=0;i<samples.Length;i++)
                    {
                        var value=snapshot?field[1].Children[i]:null;
                        string caption=snapshot?value.Text:samples[i];
                        var part=i==1?Add(stepper,"InputField","Number1"):Glyph(stepper,"Number"+i,
                            i==0?"tool.decrease":i==2?"tool.increase":"tool.limit",snapshot&&value.Selected,caption);
                        DetailLayout.NumberCell(part.GetComponent<LayoutElement>(),i);
                        if(i==1)
                        {
                            part.GetComponent<TMP_InputField>().enabled=false;
                            part.Find("Viewport/Hint").gameObject.SetActive(false);
                        }
                        var text=part.Find(i==1?"Viewport/Value":"Label").GetComponent<TMP_Text>();
                        text.text=caption;
                        text.fontSize=20;
                        text.color=snapshot&&!value.Enabled?Color.gray:Gold;
                        if(i!=1&&(snapshot?!value.Enabled:i==0))
                            part.Find("ToolGlyph").GetComponent<Graphic>().canvasRenderer.SetColor(new Color(.55f,.55f,.58f,.72f));
                    }
                    if(snapshot&&field.Length==3)Glyph(row,"Restore","tool.restore");
                }
            }
            var exit=Add(body,"Label","Escape",31).GetComponent<TMP_Text>();
            exit.text=snapshot?view["ReturnHint"].Text:"Esc  关闭设置";
            exit.fontSize=22;
        }

        static void CheckToolCards(Transform page)
        {
            var list=page.Find("Content/Options").GetComponent<ScrollRect>().content;
            float X(Transform target)=>list.InverseTransformPoint(target.position).x;
            float Left(RectTransform rect)=>list.InverseTransformPoint(rect.TransformPoint(rect.rect.min)).x;
            float rightColumn=X(list.Find("random/Header/ToolActions/Toggle"));
            foreach(RectTransform card in list)
            {
                var head=(RectTransform)card.Find("Header");
                var info=(RectTransform)head.Find("Identity");
                var actions=(RectTransform)head.Find("ToolActions");
                Inside(head,info);
                Inside(head,actions);
                float start=head.InverseTransformPoint(actions.TransformPoint(actions.rect.min)).x;
                float end=head.InverseTransformPoint(info.TransformPoint(info.rect.max)).x;
                if(start-end<8||card.Find("Fillet")||actions.Find("CommandTrim")||actions.GetComponent<Image>().color.a>0)
                    throw new InvalidDataException("Card has a nested frame or overlapping actions: "+card.name);
                var fold=(RectTransform)info.Find("Disclosure");
                if((fold!=null)!=(card.name is "refresh" or "meal"))
                    throw new InvalidDataException("Disclosure on a tool with no secondary fields, or missing disclosure: "+card.name);
                if(fold)
                {
                    Inside(info,fold);
                    if(!fold.Find("ToolGlyph")||!fold.GetComponent<Image>().raycastTarget||
                        !fold.GetComponent<LayoutElement>().ignoreLayout||(fold.rect.size-info.rect.size).sqrMagnitude>1)
                        throw new InvalidDataException("Partial disclosure area: "+card.name);
                    var title=info.Find("Caption/Title").GetComponentInChildren<Text>();
                    var glyph=fold.Find("ToolGlyph");
                    float gap=X(glyph)-Left(title.rectTransform)-title.preferredWidth;
                    float offset=title.rectTransform.InverseTransformPoint(glyph.position).y-title.rectTransform.rect.center.y;
                    if(gap<10||gap>26||Mathf.Abs(offset)>1)
                        throw new InvalidDataException($"Disclosure detached from title: {card.name} ({gap}, {offset})");
                }
                var entry=(RectTransform)actions.GetChild(0);
                var toggle=(RectTransform)actions.GetChild(1);
                if(toggle.gameObject.activeSelf)
                {
                    Inside(actions,toggle);
                    var track=(RectTransform)toggle.Find("Track");
                    if(toggle.rect.width!=108||track.rect.size!=new Vector2(92,44)||track.localScale!=Vector3.one||!toggle.Find("Track/Travel/Handle/Gem"))
                        throw new InvalidDataException("Missing or oversized switch: "+card.name);
                    if(Mathf.Abs(X(toggle)-rightColumn)>.5f)
                        throw new InvalidDataException("Switch column drifted: "+card.name);
                    var reset=(RectTransform)actions.GetChild(2);
                    if(reset.gameObject.activeSelf)
                    {
                        Inside(actions,reset);
                        if(X(reset)+reset.rect.width*.5f>Left(entry.gameObject.activeSelf?entry:toggle))
                            throw new InvalidDataException("Reset overlaps a primary control: "+card.name);
                    }
                    if(entry.gameObject.activeSelf&&X(entry)+entry.rect.width*.5f>Left(toggle))
                        throw new InvalidDataException("Settings must precede the switch: "+card.name);
                }
                if(entry.gameObject.activeSelf)
                {
                    Inside(actions,entry);
                    var label=entry.Find("Label");
                    if(!entry.Find("ToolGlyph")||entry.Find("CommandTrim")||entry.rect.height<40||
                        label.gameObject.activeSelf==toggle.gameObject.activeSelf)
                        throw new InvalidDataException("Missing gear or wrong entry affordance: "+card.name);
                    if(label.gameObject.activeSelf)
                    {
                        var text=label.GetComponentInChildren<Text>();
                        if(!text||text.preferredWidth>text.rectTransform.rect.width+1)
                            throw new InvalidDataException("Tool entry caption clipped: "+card.name);
                    }
                }
                if(!head.Find("Identity/Icon").GetComponent<Image>().sprite||head.Find("Identity/Caption").GetComponent<RectTransform>().rect.width<210)
                    throw new InvalidDataException("Missing tool art or unusable caption: "+card.name);
            }
            var details=(RectTransform)list.Find("refresh/Details");
            Inside((RectTransform)details.parent,details);
            var heading=list.Find("refresh/Header/Identity/Caption/Title").GetComponentInChildren<Text>();
            var parameter=details.Find("Limit/Name/Title").GetComponentInChildren<Text>();
            if(Mathf.Abs(Left(heading.rectTransform)-Left(parameter.rectTransform))>.5f)
                throw new InvalidDataException("The refresh field does not align with its module title.");
            var controls=(RectTransform)details.Find("Limit/Stepper");
            if(controls.childCount!=4||!controls.GetChild(1).GetComponent<TMP_InputField>())
                throw new InvalidDataException("Missing refresh controls.");
            foreach(RectTransform cell in controls)Inside(controls,cell);
        }
    }
}
