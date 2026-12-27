using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using Aura.Gui.Preview;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            readonly Dictionary<string,RectTransform> nodes=new();
            readonly Dictionary<string,bool> switches=new();
            readonly Dictionary<string,float> offsets=new();
            readonly HashSet<string> foldedOpen=new();
            readonly HashSet<string> searchOpen=new(),searchShut=new();
            Dictionary<string,StudioPart> sample;
            int refresh=1,meal=64;
            string PositionKey=>query.Length>0?"search":category;
            void ResetDirectory()
            {
                category=gallery?"gameplay":"all";
                query="";
                offsets.Clear();foldedOpen.Clear();searchOpen.Clear();searchShut.Clear();
                if(gallery)foldedOpen.Add("gameplay/refresh");
            }

            static void Enable(Button button,bool enabled)
            {
                button.interactable=enabled;
                if(!button.TryGetComponent<CanvasGroup>(out var group))group=button.gameObject.AddComponent<CanvasGroup>();
                group.alpha=enabled?1f:.42f;
            }

            string ModuleToggle(string id)=>sample["Actions/"+id].Children[1].Key.Split('@')[0];
            string Mode(string id,string initial)=>segments.TryGetValue(id,out var value)?value:initial;
            readonly Dictionary<string,string> segments=new();

            static bool Exists(string file)=>File.Exists(Path.Combine(Output,file+".json"));
            readonly HashSet<string> searchOnly=new();
            // Dedicated editors have no disclosure on the home screen. Populate the
            // temporary search rows from the same registered test player's search.
            void AttachSearchFields()
            {
                searchOnly.Clear();
                if(!Exists("SettingsSearchFields"))return;
                var found=ReadModel("SettingsSearchFields",out _);
                void Register(StudioPart part)
                {
                    sample.Add(part.Key,part);
                    foreach(var child in part.Children)Register(child);
                }
                foreach(var body in found.Values.Where(n=>n.Key.StartsWith("Details/media/",StringComparison.Ordinal)||
                    n.Key is "Details/records/data" or "Details/system/logs"))
                {
                    string id=body.Key.Substring(8);
                    if(sample.ContainsKey(body.Key)||!sample.TryGetValue("Module/"+id,out var card))continue;
                    if(id=="system/logs"&&Exists("Settings-session"))
                    {
                        var session=ReadModel("Settings-session",out _);
                        var tools=session["LogSheet/session"].Children.Where(c=>c.Resource=="settings.row"&&!found.ContainsKey(c.Key));
                        body.Children=body.Children.Concat(tools).ToArray();
                    }
                    var fold=found["Fold/"+id];
                    var identity=sample["Identity/"+id];
                    Register(body);Register(fold);
                    card.Children=card.Children.Append(body).ToArray();
                    identity.Children=identity.Children.Append(fold).ToArray();
                    searchOnly.Add(id);
                }
            }
            RectTransform Tree(string file,Transform parent)
            {
                sample=ReadModel(file,out var model);
                const string start="ModuleTitle/gameplay/start";
                if(file=="SettingsFields"&&sample.TryGetValue(start,out var caption)&&!sample.ContainsKey(start+"/Hint"))
                {
                    var hint=new StudioPart{Key=start+"/Hint",Kind="Text",Resource="settings.hint",Text=" ",Enabled=true,Children=Array.Empty<StudioPart>()};
                    caption.Children=caption.Children.Append(hint).ToArray();
                    sample.Add(hint.Key,hint);
                }
                PrepareExamples(file,sample,illustration);
                if(sample.ContainsKey("FieldPreview"))
                {
                    sample["Field/Intensity"].Fraction=fieldStrength;
                    sample["FieldChoices"].Text=!FieldFlag("Enabled")?"场地预览 · 战斗中已关闭场地表现":
                        !FieldFlag("Background")?"场地预览 · 战斗中保留原背景":"场地预览";
                }
                if(file=="RoleOverview"&&!currentOriginal)
                {
                    sample["RoleImage/HeroBeta"].Example=PortraitPath("PaletteLab/Alternate");
                    sample["RoleSelection/HeroBeta/Title"].Text="当前　夏日清凉";
                }
                if(file=="SettingsFields")AttachSearchFields();
                else if(sample.ContainsKey("LogGroupsPanel")&&switches.TryGetValue("Toggle/Core/Diagnostics.Enabled",out bool on)&&
                    !on&&Exists("Settings-logs-disabled"))
                {
                    var disabled=ReadModel("Settings-logs-disabled",out var heading);
                    foreach(var pair in disabled)sample[pair.Key]=pair.Value;
                    model.Children[0]=heading;
                }
                var screen=DrawModel(library,staging,pageAssets,file,model,sample,nodes,out _);
                if(!string.IsNullOrEmpty(model.Layout))Anchor(screen,0,0,1,1,14,14,-14,-14);
                Skin(screen.gameObject,parent);
                return screen;
            }

            // These are transient clones. Convert them before Awake tries to import the host's TMP resources.
            static void RemoveHostText(GameObject go)
            {
                foreach(var field in go.GetComponentsInChildren<TMP_InputField>(true))UnityEngine.Object.DestroyImmediate(field);
                foreach(var label in go.GetComponentsInChildren<TMP_Text>(true))UnityEngine.Object.DestroyImmediate(label);
            }
            void Skin(GameObject go,Transform parent,bool nativeGuide=true)
            {
                PreviewText(go,pageAssets,font,library);
                RemoveHostText(go);
                go.transform.SetParent(parent,false);
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)go.transform);
                if(nativeGuide)ApplyGuide(go,pageAssets);
            }

            void DrawDirectory(Transform slot)
            {
                if(!Exists("SettingsFields"))
                {
                    var example=Rect("Example",staging);
                    Anchor(example,0,0,1,1);
                    ToolCardGuide(library,example,pageAssets);
                    Skin(example.gameObject,slot);
                    TextAt(Box(slot,"Source",0,-410,920,34),"只读样张 · 运行 unity-studio 后可查看完整目录",20);
                    return;
                }
                Tree("SettingsFields",slot);
                foreach(var node in sample.Values)
                {
                    if(node.Kind!="Button")continue;
                    var target=nodes[node.Key];
                    string key=node.Key;
                    if(node.Role=="Category")
                    {
                        string id=key.Substring(9);
                        Bind(target,()=>
                        {
                            Remember();
                            category=id;query="";
                            searchOpen.Clear();searchShut.Clear();
                            nodes["DirectorySearch"].Find("Viewport").GetComponent<InputField>().SetTextWithoutNotify("");
                            nodes["DirectorySearch"].Find("Clear").gameObject.SetActive(false);
                            Filter(true);
                        });
                    }
                    else if(node.Role=="Switch")
                    {
                        string id=key.Split('@')[0];
                        if(!switches.ContainsKey(id))switches[id]=node.Selected;
                        SetSwitch(target,switches[id]);
                        Enable(Bind(target,()=>{switches[id]=!switches[id];SetSwitch(target,switches[id]);RefreshNumbers();}),node.Enabled);
                    }
                    else if(key.StartsWith("Fold/",StringComparison.Ordinal))
                    {
                        string id=key.Substring(5);
                        Bind(target,()=>
                        {
                            if(query.Length==0){if(!foldedOpen.Remove(id))foldedOpen.Add(id);}
                            else if(nodes["Details/"+id].gameObject.activeSelf){searchOpen.Remove(id);searchShut.Add(id);}
                            else {searchShut.Remove(id);searchOpen.Add(id);}
                            Filter(false);
                        });
                    }
                    else if(key.StartsWith("Open/",StringComparison.Ordinal))
                        Enable(Bind(target,()=>OpenEntry(key)),node.Enabled);
                }
                WireNumber("RefreshLimit",true);
                WireNumber("FeastLimit",false);
                WireFormFields(true);
                RefreshNumbers();
                SearchField(nodes["DirectorySearch"],query,value=>
                {
                    Remember();query=value;searchOpen.Clear();searchShut.Clear();
                    offsets.Remove("search");Filter(true);
                });
                Filter(true);
            }

            void Remember()
            {
                if(nodes.TryGetValue("CategoryItems/all",out var owner)&&owner)
                    offsets[PositionKey]=owner.GetComponent<ScrollRect>().verticalNormalizedPosition;
            }

            static void SetSwitch(Transform root,bool state)
            {
                if(root.TryGetComponent<CommonSkin>(out var skin)){skin.Paint(state,false,false,false,false);return;}
                var handle=(RectTransform)root.Find("Track/Travel/Handle");
                handle.anchorMin=handle.anchorMax=new Vector2(state?1:0,.5f);
                handle.anchoredPosition=Vector2.zero;
                handle.Find("Gem").GetComponent<Image>().color=state?GemOn:new Color32(101,87,113,255);
            }

            void Caption(string key,string text)
            {
                if(!nodes.TryGetValue(key,out var target))return;
                var copy=target.GetComponentInChildren<Text>(true);
                if(copy)
                {
                    copy.text=text;
                    if(target.TryGetComponent<CommonSkin>(out var skin))skin.UpdateTitle(copy.preferredWidth);
                }
            }
            static InputField Input(Transform root,string initial)
            {
                var field=root.Find("Viewport");
                var label=field.Find("Value").GetComponentInChildren<Text>(true);
                label.gameObject.SetActive(true);
                label.alignment=root.parent.TryGetComponent<DetailStepper>(out _)?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
                label.color=new Color32(238,228,211,255);
                if(!field.TryGetComponent<Image>(out var hit))hit=field.gameObject.AddComponent<Image>();
                hit.color=Color.clear;hit.raycastTarget=true;
                var input=field.gameObject.AddComponent<InputField>();
                if(root.TryGetComponent<CommonSkin>(out var skin))field.gameObject.AddComponent<ShowcaseFeedback>().Link(skin,input);
                input.transition=Selectable.Transition.None;
                input.targetGraphic=hit;input.textComponent=label;
                input.placeholder=field.Find("Hint").GetComponentInChildren<Text>(true);
                input.caretColor=Gold;input.customCaretColor=true;
                input.SetTextWithoutNotify(initial);
                input.ForceLabelUpdate();
                return input;
            }
            void SearchField(Transform target,string initial,Action<string> filter)
            {
                var input=Input(target,initial);
                var clear=target.Find("Clear");
                var cross=clear.GetComponentInChildren<Text>(true);
                if(!clear.TryGetComponent<CommonSkin>(out _))
                {
                    if(!cross)cross=TextAt(clear,"×",24);
                    cross.text="×";
                }
                Bind(clear,()=>{input.text="";input.ActivateInputField();});
                clear.gameObject.SetActive(initial.Length!=0);
                input.onValueChanged.AddListener(value=>{clear.gameObject.SetActive(value.Length!=0);filter(value);});
            }

            void Filter(bool restore)
            {
                if(!nodes.TryGetValue("CategoryItems/all",out var table))return;
                var scroll=table.GetComponent<ScrollRect>();
                float before=scroll.verticalNormalizedPosition;
                bool searching=query.Length>0;
                bool Matches(string text)=>text!=null&&text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                Caption("ReturnHint",searching?"Esc  返回":sample["ReturnHint"].Text);
                var matches=new HashSet<string>();
                foreach(var c in directory.categories)
                {
                    HighlightCategory(nodes["Category/"+c.id],!searching&&category==c.id);
                    if(nodes.TryGetValue("Section/"+c.id,out var title))title.gameObject.SetActive(!searching&&category=="all");
                }
                Caption("PageTitle",searching?"搜索结果":directory.categories.First(c=>c.id==category).title);
                int count=0;
                foreach(var row in sample.Values.Where(s=>s.Resource=="tool.card"))
                {
                    string id=row.Key.Substring("Module/".Length);
                    var parts=id.Split('/');
                    var band=directory.categories.FirstOrDefault(c=>c.id==parts[0]);
                    var group=band?.groups.FirstOrDefault(g=>g.id==parts[1]);
                    var extras=group?.items.Select(t=>t.terms)??Enumerable.Empty<string>();
                    bool FieldHit(StudioPart node)=>Matches(node.Text)||Matches(node.AccessibleName)||node.Children.Any(FieldHit);
                    bool titleHit=Matches(sample["ModuleTitle/"+id].Text)||Matches(band?.title);
                    bool transient=searchOnly.Contains(id);
                    bool secondary=false;
                    if(searching&&sample.TryGetValue("Details/"+id,out var fields))
                    {
                        bool retention=false,logRetention=false;
                        foreach(var field in fields.Children)
                        {
                            if(field.Key is "RetentionWarning" or "LogRetentionWarning")continue;
                            bool match=FieldHit(field)||Matches(field.Key)||FormMatch(field,Matches);
                            if(transient)nodes[field.Key].gameObject.SetActive(match);
                            if(match&&field.Key.StartsWith("Row/field:Core/Records.Max",StringComparison.Ordinal))retention=true;
                            if(match&&id=="system/logs"&&Forms.Fields.Any(f=>!string.IsNullOrEmpty(f.LogWarning)&&field.Key=="Row/field:"+f.Key))
                                logRetention=true;
                            secondary|=match;
                        }
                        if(id=="records/data"&&nodes.TryGetValue("RetentionWarning",out var warning))warning.gameObject.SetActive(retention);
                        if(id=="system/logs"&&nodes.TryGetValue("LogRetentionWarning",out var logWarning))logWarning.gameObject.SetActive(logRetention);
                        secondary=!titleHit&&(secondary||!transient&&extras.Any(Matches));
                    }
                    bool hint=nodes.TryGetValue("ModuleTitle/"+id+"/Hint",out var hintNode)&&
                        Matches(hintNode.GetComponentInChildren<Text>(true)?.text);
                    bool show=searching?(titleHit||hint||secondary||extras.Any(Matches)):
                        category=="all"||parts[0]==category;
                    if(show){count++;matches.Add(parts[0]);}
                    nodes[row.Key].gameObject.SetActive(show);
                    if(!nodes.TryGetValue("Details/"+id,out var panel))continue;
                    if(transient)nodes["Fold/"+id].gameObject.SetActive(secondary);
                    bool expanded=searching?(secondary||searchOpen.Contains(id))&&!searchShut.Contains(id):foldedOpen.Contains(id);
                    if(transient&&!secondary)expanded=false;
                    panel.gameObject.SetActive(expanded);
                    if(nodes.TryGetValue("ModuleTitle/"+id+"/Hint",out var summary))
                        summary.gameObject.SetActive(!expanded);
                    ToolCardSurface.Point(nodes["Fold/"+id].Find("ToolGlyph").GetComponent<Graphic>(),expanded);
                }
                if(searching)
                    foreach(var c in directory.categories)
                        if(nodes.TryGetValue("Section/"+c.id,out var header))header.gameObject.SetActive(matches.Contains(c.id));
                if(!nodes.TryGetValue("NoResults",out var empty))
                {
                    empty=nodes["NoResults"]=Box(scroll.content,"NoResults",0,0,0,64);
                    empty.gameObject.AddComponent<LayoutElement>().preferredHeight=64;
                    TextAt(empty,"没有匹配的功能",22);
                }
                empty.gameObject.SetActive(count==0);
                scroll.StopMovement();
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
                scroll.verticalNormalizedPosition=restore?(offsets.TryGetValue(PositionKey,out float saved)?saved:1):before;
            }

            void WireNumber(string name,bool reroll)
            {
                var row=nodes["Stepper/AuraTools/Tools."+name];
                WireValue(row,reroll?refresh:meal,reroll?0:1,reroll?999:128,reroll?row.GetChild(3):null,n=>
                {
                    if(reroll)refresh=n;
                    else meal=n;
                    RefreshNumbers();
                });
            }
            void RefreshNumbers()
            {
                Caption("ModuleTitle/media/scenery/Hint",!FieldFlag("Enabled")?"仅显示场地徽章":
                    fieldStrength==0?(FieldFlag("Background")?"场地背景 · 光效关闭":"仅显示场地徽章"):
                    (FieldFlag("Background")?"场地背景":"仅环境光效")+(FieldFlag("ReducedMotion")?" · 减少动态":""));
                const string key="ModuleTitle/gameplay/start/Hint";
                if(nodes.TryGetValue(key,out var status))
                {
                    bool active=switches[ModuleToggle("gameplay/start")];
                    var applied=settingsOpening?.Applied;
                    string summary=applied==null?(active?"尚无生效方案，下次使用游戏默认":""):
                        (active?"":"已设为")+(applied.PerRole?"按角色配置":"全局配置");
                    Caption(key,summary);
                    status.gameObject.SetActive(summary.Length!=0);
                }
                foreach(var id in new[]{"records/data","system/logs"})
                {
                    if(!sample.ContainsKey("Actions/"+id))continue;
                    bool enabled=switches[ModuleToggle(id)];
                    string level=Mode("Core/Records.Detail","详细");
                    string hint=id=="records/data"?(enabled?"下场战斗 · "+level:"已设为"+level+"，开启后从下场战斗起记录"):
                        (enabled?"":"已设为")+Mode("Core/Diagnostics.Mode","标准");
                    Caption("ModuleTitle/"+id+"/Hint",hint);
                }
                foreach(bool reroll in new[]{true,false})
                {
                    var group=reroll?"refresh":"meal";
                    int current=reroll?refresh:meal;
                    bool active=switches[ModuleToggle("gameplay/"+group)];
                    string caption=reroll?(refresh==0?"不限次数":"每次奖励 "+refresh+" 次"):"每批最多 "+meal+" 份";
                    Caption("ModuleTitle/gameplay/"+group+"/Hint",(active?"":"已设为")+caption);
                }
            }
        }
    }
}
