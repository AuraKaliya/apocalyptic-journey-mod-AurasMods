using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using UnityEngine.EventSystems;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static void VerifyOpeningSheet(string name,RectTransform body,Dictionary<string,RectTransform> views,Action<bool,string> require)
        {
            require(body.GetComponent<InventoryLayout>(),"missing inventory layout");
            require(views.ContainsKey("PageTitle")&&views.ContainsKey("Close")&&views.ContainsKey("Apply")==(name!="CustomStartDetail"),"wrong window commands");
            require(views.ContainsKey("Back")==(name!=StartOverview),"header return path");
            // Resolve the actual post-layout bounds. A valid tree alone would not detect clipping.
            var corners=new Vector3[4];
            Rect Bounds(RectTransform item)
            {
                item.GetWorldCorners(corners);
                var low=body.InverseTransformPoint(corners[0]);
                var high=body.InverseTransformPoint(corners[2]);
                return UnityEngine.Rect.MinMaxRect(low.x,low.y,high.x,high.y);
            }
            foreach(var item in views.Values.Where(v=>v!=body&&v.IsChildOf(body)))
            {
                var r=Bounds(item);
                require(r.width>0&&r.height>0&&r.xMin>=body.rect.xMin-2&&r.xMax<=body.rect.xMax+2&&
                    r.yMin>=body.rect.yMin-2&&r.yMax<=body.rect.yMax+2,item.name+" outside page "+r+" in "+body.rect);
            }
            void Grid(string key,int count,int columns)
            {
                for(int i=0;i<count;i++)
                {
                    var item=views[key+i];
                    var bounds=Bounds(item);
                    if(i%columns!=0)require(bounds.xMin>=Bounds(views[key+(i-1)]).xMax-1,key+i+" crossed a column");
                    if(i>=columns)require(bounds.yMax<=Bounds(views[key+(i-columns)]).yMin+1,key+i+" crossed a row");
                    if(key=="Plan.")continue;
                    require(item.GetComponentsInChildren<Image>().Any(image=>image.sprite&&image.sprite.name.Contains("/")),
                        item.name+" has no bound illustration");
                }
                require(!views.ContainsKey(key+count),"unexpected "+key+" count");
            }
            switch(name)
            {
                case StartOverview:Grid("Role.",4,1);require(views.ContainsKey("NextStart"),"no applied summary");break;
                case "CustomStartCards":
                    int cols=views.ContainsKey("Pick.8")?5:4;
                    Grid("Pick.",cols*2,cols);Grid("Move.",7,1);
                    VerifyRebinding(views["Pick.0"],require);
                    if(cols==5)MeasureCollection(views,require);
                    break;
                case "CustomStartDetail":
                    require(views["Art"].GetComponent<CardDisplay>()&&views["Art"].Find("InventoryArt").GetComponent<Image>().sprite&&
                        views.ContainsKey("Description")&&views.ContainsKey("Keywords")&&!views.ContainsKey("Save")&&!views.ContainsKey("Pick.0"),"card inspection surface");break;
                case "CustomStartRelics":
                    Grid("Pick.",18,6);Grid("Slot.",6,3);Grid("Reserve.",1,1);
                    require(views.ContainsKey("Preview")&&!views.ContainsKey("Inspect")&&!views["Preview"].GetComponent<Button>(),
                        "the relic preview must be passive");
                    require(!views.TryGetValue("CatalogInfo",out var info)||!Bounds(info).Overlaps(Bounds(views["Description"])),
                        "paging crosses the selected relic text");
                    break;
                case "CustomStartPresets":Grid("Plan.",3,1);Grid("Role.",3,1);break;
            }
        }

        static void VerifyRebinding(RectTransform sample,Action<bool,string> require)
        {
            // Exercise the production layout with real image/text children, independently of the gallery presenter.
            var test=new GameObject("OpeningLeaseProbe",typeof(RectTransform));
            try
            {
                RectTransform Tile(string name)
                {
                    var child=new GameObject(name,typeof(RectTransform));
                    child.transform.SetParent(test.transform,false);
                    return (RectTransform)child.transform;
                }
                var original=sample.GetComponent<InventoryPosition>().Data;
                var tile=Tile("Card");
                tile.gameObject.AddComponent<TMPro.TextMeshProUGUI>().font=sample.Find("Title").GetComponent<TMPro.TMP_Text>().font;
                InventoryLayout.Bind(tile,original,null,null);
                InventoryLayout.Illustrate(tile,sample.Find("InventoryArt").GetComponent<Image>().sprite);
                var picture=tile.Find("InventoryArt").GetComponent<Image>();
                var sprite=picture.sprite;
                var title=tile.Find("Title").GetComponent<TMPro.TMP_Text>();
                var count=tile.Find("Count").GetComponent<TMPro.TMP_Text>();
                int children=tile.childCount;
                require(original!=null&&sprite,"missing bound sample");
                for(int i=1;i<=100;i++)
                {
                    var cell=new InventoryCell{Key=original.Key,Style="Card",Kind="Button",Text=original.Text,
                        W=original.W,H=original.H,Art=original.Art,ArtKind="Card",Rank=original.Rank,
                        Badge="×"+i,Selected=i%2==0,Cost=original.Cost,Tag=original.Tag,Note=original.Note};
                    InventoryLayout.PatchTile(tile,cell);
                    require(count.text==cell.Badge&&picture.sprite==sprite&&tile.childCount==children&&
                        tile.Find("Title").GetComponent<TMPro.TMP_Text>()==title,"quantity recreated a tile");
                }
                InventoryLayout.ClearTile(tile);
                require(!picture.sprite&&count.text==""&&title.text=="","returned tile kept art or text");
                for(int i=0;i<50;i++)
                {
                    var next=new InventoryCell{Style="Card",Kind="Button",Key="Pick.0",Text="候选"+i,Rank=i%3+1,
                        Tag=i%2==0?"保留":"",Cost="0",W=196,H=296,Art="id"+i,ArtKind="Card"};
                    InventoryLayout.PatchTile(tile,next);
                    require(title.text==next.Text&&tile.Find("Tag").GetComponent<TMPro.TMP_Text>().text==next.Tag&&
                        !tile.Find("Quantity").GetComponent<Image>().enabled&&tile.childCount==children,"slot retained old state");
                }
                long generation=1;
                int writes=0;
                InventoryDrag Drag(string key)
                {
                    var rect=Tile(key);
                    InventoryLayout.Bind(rect,new InventoryCell{Key=key,Style="Line",DragGroup="Deck",W=300,H=64},null,
                        (_,__)=>writes++,()=>generation);
                    return rect.GetComponent<InventoryDrag>();
                }
                var from=Drag("A");var to=Drag("B");
                var data=new PointerEventData(null){pointerId=9,pointerDrag=from.gameObject};
                from.OnPointerDown(data);generation++;from.OnBeginDrag(data);to.OnDrop(data);
                require(writes==0,"an old press dragged the new card");
                from.OnPointerDown(data);from.OnBeginDrag(data);generation++;to.OnDrop(data);from.OnEndDrag(data);
                require(writes==0,"an old drag reached another generation");
                from.OnPointerDown(data);from.OnBeginDrag(data);to.OnDrop(data);to.OnDrop(data);
                require(writes==1,"drop lost or duplicated");
                Debug.Log("[CoreCommon] Reused card children for 100 badge changes and 50 bindings. Stale drag rejected.");
            }
            finally {UnityEngine.Object.DestroyImmediate(test);}
        }

        sealed partial class Showcase
        {
            void CheckOpening(Action<string> click,Action<string> paint,Action<bool,string> require)
            {
                click("Category/gameplay");
                var toggle=sample["Actions/gameplay/start"].Children[1].Key;
                if(switches[ModuleToggle("gameplay/start")])click(toggle);
                click(toggle);
                require(nodes["ModuleTitle/gameplay/start/Hint"].GetComponentInChildren<Text>().text.Contains("游戏默认"),"no loadout warning");
                paint("SettingsShowcase-OpeningDefault");
                click(toggle);
                click(StartRoute);
                require(!opening.Enabled&&opening.Draft.PerRole&&opening.Saved.Global.Cards.Count==15,
                    "gear must remain editable while disabled");
                paint("SettingsShowcase-Detail-Opening");
                var applyText=nodes["Apply"].GetComponentsInChildren<Text>(true).First(label=>label.text==sample["Apply"].Text);
                require(applyText.rectTransform.rect.width+1>=applyText.preferredWidth,"primary opening action is clipped");
                click("Global");
                require(!nodes.ContainsKey("Role.0")&&opening.Draft.Roles.Count==3,"global mode destroyed roles");
                click("ByRole");
                click("Role.0");
                var search=nodes["Search"].GetComponentInChildren<InputField>();
                search.text="未匹配名称";
                require(search&&nodes.ContainsKey("NoMatches")&&!nodes.ContainsKey("Pick.0"),"empty opening search");
                search.text="白曜";
                require(search&&sample["Total"].Text.Contains("19")&&sample["Count"].Text.Contains("17"),"opening search or deck count");
                bool compact=presenter.CompactCards;
                require(nodes.ContainsKey("Pick.7")&&nodes.ContainsKey("Pick.9")==!compact,"wrong opening page capacity");
                click("CatalogNext");
                require(!nodes.ContainsKey("Pick.9")&&nodes.ContainsKey(compact?"Pick.7":"Pick.8"),"opening second page");
                if(compact)
                {
                    click("CatalogNext");
                    require(!nodes.ContainsKey("Pick.3")&&nodes.ContainsKey("Pick.2"),"opening last page");
                    click("CatalogPrev");
                }
                click("CatalogPrev");
                string first=sample["Move.0"].Placement.Art;
                string target=sample.Values.First(row=>row.Key.StartsWith("Pick.",StringComparison.Ordinal)&&row.Placement.Art==first).Key;
                SendOpening(target,InventoryCell.InspectAction);
                require(nodes.ContainsKey("Inspector")&&sample["Art"].Placement.Art==first&&
                    opening.Draft.Get("Wuna").Cards.Count==17,"inspection changed deck");
                click("Back");
                require(sample[target].Placement.Art==first&&sample[target].Placement.Selected,"lost inspected card");
                click(target);
                click("Plus.0");
                require(opening.Draft.Get("Wuna").Cards.Count==19&&opening.Saved.Get("Wuna").Cards.Count==17,"isolated deck draft");
                click("Minus.0");
                nodes["Count.0"].GetComponentInChildren<InputField>().onSubmit.Invoke("3");
                require(opening.Draft.Get("Wuna").Cards.Count==17,"quantity confirmation");
                click("BaseDeck");click("Cancel");
                require(opening.Draft.Get("Wuna").Cards.Count==17,"cancelled replacement changed deck");
                click("Relics");
                var current=sample["Preview"].Placement.Art;
                var hover=nodes["Pick.1"].GetComponent<InventoryHighlight>();
                hover.OnPointerEnter(null);
                require(sample["Preview"].Placement.Art==current,"a pointer replaced the selected relic");
                hover.OnPointerExit(null);
                string chosen=sample.Values.First(p=>p.Key.StartsWith("Pick.",StringComparison.Ordinal)&&p.Placement.Badge!="").Key;
                click(chosen);click(chosen);
                require(!nodes.ContainsKey("Inspector")&&sample["Preview"].Placement.Art==sample[chosen].Placement.Art,
                    "reselecting a relic must keep the current page");
                paint("SettingsShowcase-OpeningRelics");
                click("Swap");click("Slot.0");
                var list=opening.Draft.Get("Wuna").Relics;
                require(list.Count==7&&list[0]=="blazing_crown_heart"&&list[6]=="morning_shard","equipment and reserve exchange");
                click("Drop.1");
                require(sample["Slot.5"].Placement.Art=="morning_shard"&&!nodes.ContainsKey("Reserve.0"),"reserve did not fill a vacant slot");
                click("Back");
                click("Role.3");click("Plus.0");
                require(opening.Draft.Get("Olimya").Cards.Count==16&&opening.Draft.Global.Cards.Count==15,"inheritance lost source cards");
                click("Back");click("Save");
                require(!opening.Dirty&&opening.Applied==null&&opening.Saved.Get("Olimya").Cards.Count==16,
                    "saving a draft affected the applied plan");
                click("Plans");click("Plan.1");
                require(sample["Name"].Text=="星谱回响","preset preview");
                click("Rename");click("Cancel");
                click("Store");
                nodes["PresetName"].GetComponentInChildren<InputField>().text="春日旅途";
                click("Confirm");
                require(opening.Presets.Any(item=>item.Name=="春日旅途"),"simulated preset creation");
                click("Apply");
                require(opening.Dirty&&opening.Applied==null&&nodes.ContainsKey("ScopeBar"),"loading a preset should only enter the editor");
                click("Apply");
                require(opening.Applied.PerRole&&!opening.Dirty&&!opening.Enabled,"disabled plan apply changed the switch");
                click("Close");
                require(detail==""&&category=="gameplay"&&nodes.ContainsKey(StartRoute),"opening return target");
                click(toggle);click(StartRoute);
                require(opening.Enabled&&opening.Draft.Get("Olimya").Cards.Count==16,"reopened simulated draft");
                click("Global");click("Close");
                require(nodes.ContainsKey("Discard")&&nodes.ContainsKey("Keep"),"missing unsaved guard");
                paint("SettingsShowcase-OpeningExit");
                click("Cancel");click("Close");click("ApplyExit");
                require(detail==""&&category=="gameplay"&&!settingsOpening.Applied.PerRole,"apply did not return");
                click(StartRoute);
                require(sample["NextStart"].Text.Contains("全局配置"),"applied scope not shown");
                click("ByRole");click("Close");click("Discard");click(StartRoute);
                require(!opening.Dirty&&!opening.Unapplied&&!opening.Draft.PerRole,"discard made applied plan stale");
                click("ByRole");click("Close");click("Keep");
                require(settingsOpening.Saved.PerRole&&!settingsOpening.Applied.PerRole,"saving changed the next run");
                click(StartRoute);click("Global");click("Close");click("Discard");
                require(detail==""&&category=="gameplay"&&settingsOpening.Saved.PerRole,"discard overwrote the draft");
                click(StartRoute);click("Global");click("Save");
                require(!opening.Dirty&&!opening.Unapplied,"saving the applied plan should clear the draft warning");
                click("Cards");click("Plus.0");click("Back");click("Plans");
                nodes["SearchPlan"].GetComponentInChildren<InputField>().text="星谱回响";
                click("Plan.0");click("Apply");click("Discard");
                require(opening.Dirty&&opening.Draft.PerRole&&opening.Draft.Global.Cards.SequenceEqual(opening.Saved.Global.Cards),
                    "single-role load restored discarded global edits");
                click("Close");click("Discard");click(toggle);
                Debug.Log("[CoreCommon] Opening gear, search, quantities, inheritance, equipment, draft, presets and return passed.");
            }
        }
    }
}
