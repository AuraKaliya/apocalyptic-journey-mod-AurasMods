using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Presentation;
using AuraTools.Opening;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static Dictionary<string,StudioPart> OpeningModel(OpeningPage page,Action<string,string> send,out StudioPart root)
        {
            var map=new Dictionary<string,StudioPart>();
            StudioPart Add(string key,string kind,string text="",string resource="",string role="Standard")
            {
                var part=new StudioPart{Key=key,Kind=kind,Text=text,Resource=resource,Role=role,Enabled=true,
                    AccessibleName=text,Children=Array.Empty<StudioPart>()};
                map.Add(key,part);
                return part;
            }
            root=Add("Window","Column",resource:"gui.workspace");
            root.Layout="Editor";root.DetailBackText=page.Hint;
            var heading=Add("HeadingBar","Row",resource:"gui.detail-header");
            var header=new List<StudioPart>();
            if(page.Back!="")header.Add(Add("Back","Button",page.Back));
            var title=Add("PageTitle","Text",page.Title,"settings.heading");
            if(page.Context!="")
            {
                var line=Add("Context","Row",resource:"detail.inventory-title");
                line.Children=new[]{title,Add("ModeName","Text",page.Context),Add("Feature","Text",page.Feature)};
                header.Add(line);
            }
            else header.Add(title);
            header.Add(Add("Close","Button",page.Close));
            heading.Children=header.ToArray();
            var body=Add("Inventory","Column",resource:"gui.inventory");
            body.Children=page.Cells.Select(cell=>
            {
                string resource=cell.Style switch
                {
                    "Section"=>"settings.section",
                    "Row" or "Line" or "Slot" or "Mini" or "Card" or "Relic" or "Bench" or "Link" or "Entry" or "Preset" or "Preview"
                        when cell.Kind=="Button"=>"detail.link",
                    _=>""
                };
                var item=Add(cell.Key,cell.Kind,cell.Text,resource,cell.Role);
                item.Placement=cell;item.Selected=cell.Selected;item.Enabled=cell.Enabled;
                if(!string.IsNullOrEmpty(cell.Prompt))item.AccessibleName=cell.Prompt;
                item.Dispatch=send;
                return item;
            }).ToArray();
            var footer=Add("CommandBar","Row",resource:"detail.inventory-actions");
            var commands=new List<StudioPart>{Add("PageStatus","Text",page.Status,"detail.status")};
            if(page.Save!="")commands.Add(Add("Save","Button",page.Save));
            if(page.Apply!="")commands.Add(Add("Apply","Button",page.Apply,role:"Primary"));
            footer.Children=commands.ToArray();
            root.Children=new[]{heading,body,footer};
            return map;
        }

        sealed partial class Showcase
        {
            OpeningSession settingsOpening,opening;
            OpeningEditor presenter;
            bool leaveOpening;
            string openingFocus="";
            void EnterOpening(string name)
            {
                // Gallery examples are independent. Reopening the gear uses this simulated player's saved draft.
                if(!gallery&&settingsOpening==null)
                {
                    settingsOpening=ExampleSession();
                    settingsOpening.Applied=null;
                }
                opening=gallery?ExampleSession():settingsOpening;
                opening.Draft=opening.Saved.Copy();
                opening.Dirty=false;opening.Notice="";
                if(!gallery&&switches.TryGetValue(ModuleToggle("gameplay/start"),out bool enabled))opening.Enabled=enabled;
                leaveOpening=false;
                opening.Return=()=>leaveOpening=true;
                presenter=ExampleEditor(opening,name);
            }
            void SendOpening(string key,string value="")
            {
                if(!OpeningSample(detail))return;
                if(key.StartsWith("Role.",StringComparison.Ordinal)||key is "Plans" or "NextStart"||nodes.ContainsKey("ScopeBar")&&key is ("Cards" or "Relics"))
                    openingFocus=key;
                var inspected=key is "Back" or "Close"&&sample.TryGetValue("Art",out var art)&&art.Placement?.Inspecting==true
                    ?art.Placement.Art:null;
                presenter.Invoke(key,value);
                if(leaveOpening)
                {
                    detail="";
                    opening=null;presenter=null;leaveOpening=false;openingFocus="";
                    Draw();
                    if(Application.isPlaying&&!gallery&&nodes.TryGetValue(StartRoute,out var gear))gear.GetComponent<Button>().Select();
                    return;
                }
                Draw();
                if(Application.isPlaying&&inspected!=null)
                {
                    var previous=sample.Values.FirstOrDefault(x=>x.Placement?.Style=="Card"&&x.Placement.Art==inspected);
                    if(previous!=null&&nodes.TryGetValue(previous.Key,out var card))card.GetComponent<Button>().Select();
                }
                if(nodes.ContainsKey("ScopeBar")&&openingFocus.Length!=0)
                {
                    if(Application.isPlaying&&nodes.TryGetValue(openingFocus,out var focus))focus.GetComponent<Button>().Select();
                    openingFocus="";
                }
            }
            void DrawOpening(string name,RectTransform host,bool live,RectTransform retained=null,string keep="")
            {
                var editor=live?presenter:ExampleEditor(ExampleSession(),name);
                editor.CompactCards=Aura.Core.Api.GUI.InventoryCell.Compact(Screen.width,Screen.height);
                sample=OpeningModel(editor.Render(),live?SendOpening:null,out var model);
                // The retained preview stage owns each decoded icon once, even during typing and reordering.
                var screen=DrawModel(library,staging,lifetime,name,model,sample,nodes,out _);
                Anchor(screen,0,0,1,1,14,14,-14,-14);
                Skin(screen.gameObject,host,false);
                if(!live)return;
                foreach(var item in sample.Values)
                {
                    string key=item.Key;
                    var target=nodes[key];
                    if(item.Kind=="Button")
                    {
                        Bind(target,()=>SendOpening(key)).interactable=item.Enabled;
                    }
                    else if(item.Kind=="Search")
                    {
                        if(retained&&key==keep)
                        {
                            retained.SetParent(target.parent,false);
                            retained.SetSiblingIndex(target.GetSiblingIndex());
                            nodes[key]=retained;
                            Object.DestroyImmediate(target.gameObject);
                        }
                        else SearchField(target,item.Text,value=>RefreshOpeningSearch(key,value));
                    }
                    else if(item.Kind=="Input")
                    {
                        var input=Input(target,item.Text);
                        input.onValueChanged.AddListener(text=>presenter.Invoke(key,text));
                    }
                    else if(item.Kind=="ConfirmedInput")
                    {
                        var input=Input(target,item.Text);
                        input.textComponent.alignment=TextAnchor.MiddleCenter;
                        input.contentType=InputField.ContentType.IntegerNumber;
                        input.onSubmit.AddListener(text=>SendOpening(key,text));
                        input.onEndEdit.AddListener(_=>input.SetTextWithoutNotify(item.Text));
                    }
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
            }

            // InputField dispatches synchronously. Keep its object, IME composition and caret alive
            // while replacing only the preview tree in this editor scene.
            void RefreshOpeningSearch(string key,string value)
            {
                var retained=nodes[key];
                retained.SetParent(content,false);
                var previous=nodes["Window"];
                nodes.Clear();
                presenter.Invoke(key,value);
                DrawOpening(detail,content,true,retained,key);
                Object.DestroyImmediate(previous.gameObject);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
