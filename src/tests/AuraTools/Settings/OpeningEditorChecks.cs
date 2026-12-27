using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using AuraTools.Opening;

namespace Aura.Content.Tests;

// Runs the shared presenter with no Unity dependencies or simulated persistence.
internal static class OpeningEditorChecks
{
    internal static void Run()
    {
        Paging();
        Departure();
        var s=new OpeningSession{Enabled=false};
        var plan=s.Draft;plan.PerRole=true;
        plan.Global.CardsMode=plan.Global.RelicsMode="replace";
        plan.Global.Cards=new(){"a","b","a"};
        plan.Global.Relics=new(){"1","bad","1","2","3","4","5","6","7"};
        s.Roles.Add(new Entry{Id="hero",Name="魔女"});
        s.Cards.Add(new Entry{Id="a",Name="星火",Description="灼烧",Tags="白曜",Cost="0",Tier=1});
        s.Cards.Add(new Entry{Id="b",Name="星",Cost="3",Tier=2});
        for(int i=1;i<=7;i++)s.Relics.Add(new Entry{Id=i.ToString(),Name="遗物"+i});
        s.BaseDeck.AddRange(Enumerable.Repeat("a",11));
        s.Saved=plan.Copy();
        s.Presets.Add(new Plan{Name="方案"});
        var e=new OpeningEditor(s);
        string last="";
        s.Command=(cmd,_,_,_)=>{last=cmd;if(cmd=="load")s.Notice="conflict";};
        void Must(bool valid,string message){if(!valid)throw new InvalidOperationException("Opening editor: "+message);}
        OpeningPage Page()
        {
            var p=e.Render();
            Must(p.Cells.Select(c=>c.Key).Distinct().Count()==p.Cells.Count,"duplicate key");
            Must(p.Cells.All(c=>c.X>=0&&c.Y>=0&&c.X+c.W<=1680&&c.Y+c.H<=826),"sheet overflow");
            return p;
        }
        void Click(string key,string value="")
        {
            var p=Page();
            Must(p.Cells.Any(c=>c.Enabled&&c.Key==key)||key is "Back" or "Close"||
                key=="Apply"&&p.Apply!=""||key=="Save"&&p.Save!="","missing action "+key);
            e.Invoke(key,value);
        }
        bool Has(string key)=>Page().Cells.Any(c=>c.Key==key);
        string Art(string key)=>Page().Cells.Single(c=>c.Key==key).Art;
        Click("Cards");
        Click("Search","星");
        Must(Art("Pick.0")=="b","exact title should precede a prefix");
        Click("Search","");
        Click("Filter");
        var costs=e.FilterValues("cost").ToArray();
        Must(costs.Length==3&&costs[0].Selected,"costs not enumerated");
        costs.Last().Apply();
        Must(Has("FilterDone")&&e.FilterValues("cost").Last().Selected,"choosing a cost left the filter panel");
        Click("FilterDone");
        Must(Has("Pick.0")&&!Has("Pick.1"),"cost filter ignored");
        e.FilterValues("cost").First().Apply();
        Must(!Has("Mode.inherit")&&Has("BaseDeck"),"global has no parent");
        Click("Back");Click("Role.0");Click("Search","灼烧");
        Must(Page().Escape=="Search"&&Has("Pick.0")&&!Has("Pick.1"),"description search and keyboard return");
        Click("Pick.0");
        var local=plan.Get("hero");
        Must(local.Cards.SequenceEqual(new[]{"a","b","a","a"})&&plan.Global.Cards.Count==3,"inheritance copy and order");
        Click("Count.0","149");Click("Count.1","2");
        Must(local.Cards.Count==150&&s.Dirty,"card capacity");
        Click("Count.0","2");Click("Move.1","Move.0");
        Must(local.Cards.SequenceEqual(new[]{"b","a","a"}),"merged group drag");
        Click("Mode.inherit");Click("Pick.0");Click("Cancel");
        Must(local.CardsMode=="inherit"&&local.Cards[0]=="b","declining first edit cannot erase a dormant list");
        Must(Has("StoredList")&&!Has("RestoreList"),"A redundant action obscured the retained list.");
        Click("Mode.replace");
        Click("Mode.empty");Click("Confirm");Must(Has("StoredList")&&local.Cards.Count==3,"Empty mode discarded custom cards.");
        Click("Mode.replace");
        Must(local.Cards[0]=="b"&&local.RelicsMode=="inherit","dormant list");
        Click("BaseDeck");Click("Cancel");Must(local.Cards.Count==3,"cancel replacement");
        Click("BaseDeck");Click("Confirm");Must(local.Cards.Count==11,"base deck");
        Click("CopyGlobal");Click("Confirm");Must(local.Cards.SequenceEqual(plan.Global.Cards),"global copy");
        Click("Relics");Must(Art("Slot.5")=="6"&&Art("Reserve.0")=="7","valid equipment positions");
        Click("Pick.1");Click("Pick.1");
        Must(Has("Preview")&&!Has("Inspect")&&!Has("Inspector")&&Art("Preview")=="2"&&
            Page().Cells.Single(c=>c.Key=="Preview").Kind=="Text","reselecting a relic must stay on the inventory");
        Click("Swap");Click("Slot.0");
        Must(Art("Slot.0")=="7"&&Art("Reserve.0")=="1"&&plan.Global.Relics[0]=="1","swap retained duplicate");
        Click("Drop.1");Must(!Has("Reserve.0")&&Art("Slot.5")=="1","promotion");
        Click("Clean");Click("Cancel");Must(local.Relics.Contains("bad"),"cancel cleanup");
        Click("Clean");Click("Confirm");Must(local.Relics.Count==6&&!local.Relics.Contains("bad"),"explicit cleanup");
        Click("Back");Click("Plans");Click("Apply");Click("Discard");
        Must(last=="load"&&s.Draft==plan&&s.Dirty,"failed merge must retain changes");
        Click("Back");
        plan.Missing["Career/hero"]="来源变化";Click("Role.0");Click("Confirm");
        Must(last=="accept"&&!plan.Missing.ContainsKey("Career/hero"),"changed character source");
        local.Cards=Enumerable.Repeat("a",150).ToList();plan.Missing["Card/a"]="来源变化";
        Click("Pick.0");Click("Confirm");Must(!plan.Missing.ContainsKey("Card/a")&&local.Cards.Count==150,"repair at capacity");
        s.Ready=false;
        Must(Has("NotReady")&&!Has("Clean")&&!Has("Clear")&&Page().Apply=="","unverified inventory was exposed");
        s.Ready=true;
        s.Presets.Clear();
        for(int n=0;n<5;n++)s.Presets.Add(new Plan{Name="预设"+n});
        var fetched=new HashSet<string>();
        s.ReadPreview=placeholder=>{
            fetched.Add(placeholder.Name);
            var result=placeholder.Copy();
            result.Global.CardsMode="replace";result.Global.Cards=new(){"a"};
            return result;
        };
        e.SelectPreset("预设4");
        Must(fetched.SetEquals(new[]{"预设3","预设4"}),"read only the page containing the target");
        e.ShowImport(new Plan{Name="导入预览"});
        Click("Plan.0");
        Must(fetched.Count==5&&Art("CardsArt0")=="a","returning from import cannot show an unloaded preset");
        foreach(string language in new[]{"zh-Hans","en","zh-Hant","ja"})
        {
            s.Language=language;
            foreach(string page in new[]{"Overview","Cards","Relics","Presets"})
            {
                e.Open(page,page is "Cards" or "Relics"?"hero":"");
                Must(Page().Title!="","missing page title");
            }
        }
        Console.WriteLine("pass opening editor modes, search, count, order, identity, recovery and held choices");
    }
    private static void Paging()
    {
        static void Require(bool ok,string subject)
        {if(!ok)throw new InvalidOperationException("Opening collection: "+subject);}
        var s=new OpeningSession();
        s.Draft.Global.CardsMode="replace";
        for(int i=0;i<31;i++)s.Cards.Add(new Entry{Id="k"+i,Name="候选"+i,Cost="1",Tier=1});
        var sample=s.Cards[0];
        sample.Curse=true;sample.Summary="短句";sample.Description="正面全文";
        sample.OtherFace="背面全文";sample.Explanation="词条释义";sample.Tags="保留";
        var editor=new OpeningEditor(s);
        OpeningPage Act(string key,string value="")
        {
            editor.Invoke(key,value);
            return editor.Render();
        }
        editor.Render();
        var first=Act("Cards");
        Require(first.AdjacentCards.SequenceEqual(s.Cards.Skip(10).Take(10).Select(c=>c.Id)),"prefetch first neighbour");
        var detail=Act("Pick.0",InventoryCell.InspectAction);
        var large=detail.Cells.Single(c=>c.Style=="Large");
        Require(large.Inspecting&&large.Note=="短句"&&large.Curse&&detail.Save==""&&detail.Apply==""&&
            !detail.Cells.Any(c=>c.Style=="Card")&&detail.Cells.Single(c=>c.Key=="Keywords").Text=="词条释义"&&
            detail.Cells.Single(c=>c.Key=="Description").Text.Contains("正面全文")&&
            detail.Cells.Single(c=>c.Key=="Description").Text.Contains("背面全文"),"inspector lost the full card");
        Require(Act("Back").Cells.Single(c=>c.Key=="Pick.0").Selected&&!s.Dirty&&s.Draft.Global.Cards.Count==0,
            "inspection affected the deck or lost its selection");
        editor.CompactCards=InventoryCell.Compact(1280,720);
        var compact=editor.Render();
        Require(compact.Cells.Count(c=>c.Style=="Card")==8&&compact.AdjacentCards.First()=="k8","compact page");
        editor.CompactCards=InventoryCell.Compact(1600,900);
        Require(editor.Render().Cells.Count(c=>c.Style=="Card")==10,"regular page");
        foreach(string query in new[]{"短句","背面全文"})
            Require(Act("Search",query).Cells.Single(c=>c.Style=="Card").Art=="k0","visible card text missing in search");
        Act("Search","");
        for(int i=0;i<50;i++)
        {
            var page=Act("CatalogNext");
            Require(page.Cells.Single(c=>c.Key=="Pick.0").Art=="k10"&&page.AdjacentCards.First()=="k20","forward");
            page=Act("CatalogNext");
            Require(page.AdjacentCards.SequenceEqual(new[]{"k30"}),"one-item tail");
            page=Act("CatalogPrev");
            Require(page.AdjacentCards.First()=="k0","direction reversal");
            Act("CatalogPrev");
        }
        for(int i=1;i<=100;i++)
        {
            var added=Act("Pick.0");
            Require(added.Cells.Single(c=>c.Key=="Pick.0").Badge=="×"+i&&
                added.Cells.Single(c=>c.Key=="Count.0").Text==i.ToString()&&
                added.Cells.Count(c=>c.Style=="Card")==10,"quantity or visible range");
        }
        for(int i=0;i<30;i++)
        {
            Require(Act("Search","候选30").AdjacentCards.Count==0,"stale prediction while filtering");
            Require(Act("Search","").AdjacentCards.Count==10,"reset prediction");
        }
        s.Cards.RemoveAt(0);
        editor.Reindex();
        Require(editor.Render().Cells.Single(c=>c.Key=="Pick.0").Art=="k1","cached removed source");
        var interval=CollectionRange.Rows(2000,5,200,600,400);
        Require(interval.First==10&&interval.End==30,"overscan");
        Require(CollectionRange.Rows(3,5,200,0,400).Count==3&&CollectionRange.Page(0,4,10).Count==0,"short and empty collections");
        Require(CollectionRange.Slots(int.MaxValue,int.MaxValue-2,10).Count==2,"overflow");
    }

    private static void Departure()
    {
        var s=new OpeningSession{Enabled=true,Unapplied=true};
        s.Cards.Add(new Entry{Id="a",Name="卡牌"});
        s.Relics.Add(new Entry{Id="r",Name="遗物"});
        s.Draft.Global.CardsMode="replace";s.Draft.Global.Cards=Enumerable.Repeat("a",15).ToList();
        s.Saved=s.Draft.Copy();
        var editor=new OpeningEditor(s);
        string Next()=>editor.Render().Cells.Single(c=>c.Key=="NextStart").Text;
        void Click(string key,string value=""){editor.Render();editor.Invoke(key,value);}
        void Check(bool ok,string reason){if(!ok)throw new InvalidOperationException(reason);}
        bool returned=false,blocked=true;
        s.Command=(cmd,_,_,_)=>{
            if(cmd=="return"){returned=true;return;}
            if(cmd=="apply"&&blocked){s.Notice="无法应用";return;}
            if(cmd=="apply"){s.Applied=s.Draft.Copy();s.Unapplied=false;}
            if(cmd is "save" or "apply"){s.Saved=s.Draft.Copy();s.Dirty=false;editor.Saved(cmd=="apply");}
        };
        Check(Next().Contains("游戏默认")&&editor.Render().Apply=="应用到下次开局","enabled draft incorrectly appeared active");
        Click("Relics");Click("Pick.0","Inspect");
        Check(!s.Dirty&&s.Draft.Global.Relics.Count==0,"inspecting added a relic");
        Click("Pick.0");Click("Pick.0");Click("Pick.0");
        Check(s.Draft.Global.Relics.Count==1&&!editor.Render().Cells.Any(c=>c.Key=="Inspector"),"repeated relic selection");
        Click("Back");Click("Close");Click("ApplyExit");
        Check(!returned&&s.Dirty&&editor.Render().Cells.Any(c=>c.Key=="ApplyExit"),"failed apply discarded the draft");
        Click("Cancel");Click("Save");
        Check(!returned&&s.Applied==null&&Next().Contains("游戏默认"),"save only activated the loadout");
        Click("ByRole");Click("Close");blocked=false;Click("ApplyExit");
        Check(returned&&s.Applied!.PerRole&&s.Applied.Global.Cards.Count==15&&s.Applied.Global.Relics.Count==1,"apply and return did not persist");
        returned=false;Click("Global");Click("Close");Click("Keep");
        Check(returned&&Next().Contains("按角色配置")&&!s.Saved.PerRole,"saved draft leaked into next start summary");
    }
}
