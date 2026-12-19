using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Shop;
using Newtonsoft.Json.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;

namespace Aura.Economy.Tests;

internal static class MarketPageChecks
{
    internal static void Run()
    {
        static void Check(bool valid,string message)
        {
            if(!valid)throw new InvalidOperationException(message);
        }
        for(int slots=1;slots<=24;slots++)
        {
            int pages=MarketPage.PageCount(slots,MarketPage.Columns);
            var visible=Enumerable.Range(0,pages).SelectMany(page=>
                Enumerable.Range(0,slots).Skip(page*MarketPage.Columns).Take(MarketPage.Columns));
            Check(visible.SequenceEqual(Enumerable.Range(0,slots)),"Stock paging skipped or repeated a slot.");
        }
        static MarketSheet.Lot Copy(string id,int section=0,string cost="1",string rune="双生")=>
            new(){Identity=id,Section=section,Cost=cost,Name="回转",Enchant=rune,Rarity="2"};
        var sale=new MarketSheet{Visit="visit"};
        sale.Backpack.AddRange(new[]{Copy("a"),Copy("b"),Copy("c",cost:"0",rune:"相片"),
            Copy("reserve",1),Copy("worn",3),Copy("keep",3),Copy("other",2)});
        sale.Organize();
        var cursor=new MarketCursor();
        cursor.Bind(sale);
        Check(cursor.Tab==0&&cursor.List[0].Identity=="c"&&cursor.List[0].Cost=="0"&&
            cursor.List[1].Badge=="·1"&&cursor.List[2].Badge=="·2"&&cursor.List[0].Badge==""&&
            sale.Sections[3].Select(x=>x.Identity).SequenceEqual(new[]{"worn","keep"}),"Zero, copies, ordering or equipment.");
        cursor.Select("b");cursor.Hover="c";
        Check(cursor.Showing?.Enchant=="相片"&&cursor.Locked?.Identity=="b","Hover changed locked copy.");
        cursor.Select("b",true);
        Check(cursor.Back()&&!cursor.Menu&&cursor.Pin=="b"&&cursor.Back()&&cursor.Locked==null&&!cursor.Back(),"Back must dismiss one layer.");
        cursor.Offsets[0]=79;cursor.Switch(1);cursor.Offsets[1]=158;cursor.Switch(0);
        sale.Received="reserve";cursor.Bind(sale);
        Check(cursor.Tab==0&&cursor.Offsets[0]==79&&cursor.Reveal()&&cursor.Tab==1&&cursor.Pin=="reserve","Premature tab switch or reveal failed.");
        sale.Received="worn";cursor.Bind(sale);
        Check(cursor.Reveal()&&cursor.Tab==1&&cursor.Locked?.Section==3,"Auto-equipped receipt jumped to warehouse.");
        sale.Backpack.RemoveAll(x=>x.Identity=="worn");sale.Organize();cursor.Bind(sale);
        Check(cursor.Locked==null&&!cursor.Reveal(),"Stale receipt selected adjacent equipment.");
        cursor.Bind(new MarketSheet{Visit="next"});
        Check(cursor.Tab==0&&cursor.Offsets.All(n=>n==0),"Another visit inherited local focus.");
        var offline=new PersonalMarketService.Visit{Player="owner",Room="room",Membership=1,HiddenOffline=true};
        var resumed=offline.Rebind(2);
        Check(offline.Dismissed&&!resumed.Dismissed&&resumed.Membership==2&&resumed.Lease!=offline.Lease,
            "Dismissing a disconnected panel prevented the unsubmitted visit from resuming.");
        Check(!new PersonalMarketService.Visit().FinishCurtain(offline)&&resumed.FinishCurtain(offline)&&
            !resumed.Rebind(3).FinishCurtain(offline),"The curtain was lost on a roster change, replayed or closed another map.");
        resumed.Left=true;
        Check(resumed.Rebind(3).Dismissed,"A roster change reopened an already submitted visit.");
        var vars=new Dictionary<string,string>{{"TotalExCost","1"},{"ExCost","-2"},{"OnceExCost","1"}};
        Check(PersonalMarketService.HeldCost("1",vars)=="1","Per-instance cost offsets.");
        vars["OnceExCost"]="-2";
        Check(PersonalMarketService.HeldCost("1",vars)=="0","Negative card cost.");
        var arrival=new MarketArrival();
        var owner=new object();
        var restored=new object();
        Check(!arrival.Ready("one",owner,10,true)&&!arrival.Ready("one",owner,11,false)&&arrival.Ready("one",owner,12,false),
            "Native auto-equip was acknowledged too early.");
        Check(!arrival.Ready("one",restored,12,false)&&!arrival.Ready("one",restored,13,false)&&arrival.Ready("one",restored,14,false),
            "A reconnected role inherited the previous holder's acknowledgement.");
        Check(!arrival.Ready("one",restored,14,true)&&!arrival.Ready("two",restored,18,false)&&arrival.Same("two"),
            "New delivery did not restart the wait.");
        arrival.Reset();
        Check(!arrival.Same("two")&&!arrival.Ready("two",restored,20,false),"A new visit reused a pending acknowledgement.");
        var order=new MarketOrder{Kind="relic",Instance="held",Definition="relic",State="Delivering"};
        var disk=JObject.Parse("{cardList:[],UnCardList:[],relicList:[{Vars:{InstanceID:'held',Id:'relic'}}],WithoutArmedRelicList:[]}");
        bool Blocked(string location)
        {
            try{order.OnDisk(disk,location);return false;}catch(InvalidDataException){return true;}
        }
        Check(!order.AcquiredOnDisk(disk),"A remote reservation was mistaken for an acquisition.");
        disk["relicOwnSc"]=JObject.Parse("{held:true}");
        Check(!order.AcquiredOnDisk(disk),"Missing relic definition acquisition.");
        disk["relicGets"]=JObject.Parse("{relic:true}");
        Check(order.AcquiredOnDisk(disk),"Both original acquisition records must be recognized.");
        // A past copy left the definition in relicGets. Only this instance
        // can establish acquisition, including a room save before auto-equip.
        var purchase=new MarketOrder{Id="again",Definition="relic",Kind="relic",Instance="new",State="Delivered"};
        foreach(string kind in new[]{"card","relic"})
        {
            var receipt=new MarketOrder{Kind=kind,State="Delivered"};
            Check(receipt.MayRestore(true,false)&&!receipt.MayRestore(false,false)&&!receipt.MayRestore(true,true),
                "A delayed delivery could recreate a receipted item after transfer or sale.");
            receipt.State="Observed";
            Check(receipt.MayRestore(true,false)&&!receipt.MayRestore(true,true),"Restoration lost the original receipt boundary.");
            receipt.State="Paid";
            Check(!receipt.MayRestore(true,false),"Payment alone cannot restore an item.");
        }
        Check(!new MarketOrder{Kind="refresh",State="Delivered"}.MayRestore(true,false),"Refresh has no physical delivery.");
        HostRelicLevel();
        var settled=new MarketSale{Id="sold",Action="sell-relic",GoldProof="credited",State="Crediting"};
        var stamps=new Dictionary<string,string>{{settled.MovedField,"sold"},{settled.PaidField,"credited"}};
        Check(!settled.OwnerSettled(stamps),"Local payment hid the outstanding host acknowledgement.");
        settled.State="Completed";
        Check(settled.OwnerSettled(stamps),"A verified sale kept polling the native save.");
        stamps[settled.PaidField]="another";
        Check(!settled.OwnerSettled(stamps),"A mismatched credit skipped recovery.");
        stamps.Remove(settled.PaidField);settled.Action="unequip";
        Check(settled.OwnerSettled(stamps),"Unequipping incorrectly required a gold receipt.");
        stamps.Clear();
        Check(!settled.OwnerSettled(stamps),"A missing movement receipt skipped recovery.");
        var marks=new Dictionary<string,string>();
        bool Got()=>purchase.AcquiredOnDisk(disk);
        Check(!Got(),"A sold copy counted as the new acquisition.");
        purchase.AcquireOnce(marks,Got,()=>disk["relicOwnSc"]!["new"]=true);
        Check(Got()&&marks.Count==1&&marks[purchase.Field]==purchase.Id,
            "A scene save before auto-equip could lose the initialized copy.");
        purchase.Id="interrupted";purchase.Instance="another";
        int calls=0;
        try{purchase.AcquireOnce(marks,Got,()=>{calls++;throw new InvalidOperationException("native");});}
        catch(InvalidOperationException e) when(e.Message=="native"){}
        try{purchase.AcquireOnce(marks,Got,()=>calls++);}catch(UncertainMarketDelivery){}
        Check(calls==1&&!marks.ContainsKey(purchase.Field),"Interrupted native acquisition repeated or stamped.");
        Check(Blocked("relicList"),"A new item must first enter reserve.");
        Check(order.OnDisk(disk,"relicList",recoveringEquipment:true),"Proved original auto-equipment could not resume.");
        order.State="NeedsReview";
        Check(Blocked("relicList"),"Uncertain delivery bypassed reserve review.");
        order.State="Delivered";
        for(int attempt=0;attempt<2;attempt++)
        {
            try
            {
                order.Observe(()=>{
                    if(attempt==0)throw new IOException("unavailable");
                    order.OnDisk(disk,"WithoutArmedRelicList");
                });
            }
            catch(Exception e)when(e is IOException or InvalidDataException){}
            Check(order.State=="Delivered","Failed final readback signalled observed.");
        }
        order.Observe(()=>Check(order.OnDisk(disk,"relicList"),"delivery missing"));
        Check(order.State=="Observed","Reconciled order stayed pending.");
        Check(order.OnDisk(disk,"relicList")&&Blocked("WithoutArmedRelicList"),"Final location was not proved.");
        ((JArray)disk["WithoutArmedRelicList"]!).Add(disk["relicList"]![0]!.DeepClone());
        Check(Blocked("relicList"),"Duplicate delivery accepted.");
        var shop=new MarketPage{Title="次元商店"};
        var blocked=shop.Command("Sold","本局已购",false);
        var refresh=shop.Command("Refresh","刷新  1");
        var node=shop.Publish();
        Check(MarketPage.TryGet(node,out var snapshot)&&ReferenceEquals(snapshot,shop)&&
            !MarketPage.TryGet(new ViewComponent(node.Key,ComponentKind.Column),out _),
            "A component name was mistaken for a market instance.");
        Check(node.Children.Single(c=>c.Key==blocked.Key).Enabled==false&&!blocked.Enabled&&
            node.Children.Single(c=>c.Key==refresh.Key).Enabled&&refresh.Enabled&&
            node.Children.Single(c=>c.Key=="Close").Text=="离开商店","Displayed controls lost their input state.");
        var asking=new MarketPage();
        asking.Command("Buy","8");
        asking.Command("SaleItem","出售");
        asking.Confirm=asking.Command("SaleYes","确认出售");
        var modal=asking.Publish();
        Check(modal.Children.Select(c=>c.Key).SequenceEqual(new[]{"Close","SaleYes"})&&
            modal.Children.First().Text=="取消","A covered stock or inventory control can still transact.");
        const float center=-15,title=115.7f,lowerExtent=4.81f*10*.5f;
        float height=MapArtworkBounds.BuildingHeight(center,title,lowerExtent);
        Check(height>190&&center+height/2<=title-lowerExtent-7.99f&&
            MapArtworkBounds.BuildingHeight(center,200,lowerExtent)==238,
            "The opaque building image covers the native title or exceeds the native card.");
        Console.WriteLine("market view: paged stock, physical copies, cost, comparison, equipment, receipts, snapshot identity, disabled prices, modal isolation, map ribbon clearance");
    }

    private static void HostRelicLevel()
    {
        var stored=JObject.Parse("{Id:'host',cardList:[],UnCardList:[],relicList:[{Vars:{Id:'sun',InstanceID:'one',layersExperienced:'4',other:'a'}}],WithoutArmedRelicList:[],enchasedDict:{}}");
        var old=stored.DeepClone();
        var live=new Dictionary<string,string>{{"Id","sun"},{"InstanceID","one"},{"layersExperienced","5"},{"other","a"}};
        var sale=new MarketSale{Player="host",Location="relicList",Physical="one",Definition="sun",ItemProof=MarketSale.Contents(live)};
        static void Reject(Action read)
        {
            try{read();}catch(InvalidDataException){return;}
            throw new InvalidOperationException("An unrelated change passed the host relic level check.");
        }
        foreach(string kind in new[]{"sell-relic","unequip"})
        {
            sale.Action=kind;
            if(!sale.NeedsHostLevelSync(stored,true)||!JToken.DeepEquals(stored,old))
                throw new InvalidOperationException("A host's first equipped relic quote lost the native level step or mutated the snapshot.");
            Reject(()=>sale.NeedsHostLevelSync(stored,false));
            Reject(()=>sale.DiskShape(stored,false));
            var copy=(JObject)stored.DeepClone();
            var vars=copy["relicList"]![0]!["Vars"]!;
            vars["layersExperienced"]="3";
            Reject(()=>sale.NeedsHostLevelSync(copy,true));
            vars["layersExperienced"]="4";vars["other"]="b";
            Reject(()=>sale.NeedsHostLevelSync(copy,true));
            vars["other"]="a";copy["enchasedDict"]!["one"]=JObject.Parse("{Vars:{Id:'rune'}}");
            Reject(()=>sale.NeedsHostLevelSync(copy,true));
            copy["enchasedDict"]=new JObject();vars["layersExperienced"]="5";
            if(sale.NeedsHostLevelSync(copy,true))throw new InvalidOperationException("Exact relic requested another write.");
            sale.DiskShape(copy,false);
        }
        sale.Action="sell-relic";sale.Location="WithoutArmedRelicList";
        stored[sale.Location]=stored["relicList"]!.DeepClone();stored["relicList"]=new JArray();
        Reject(()=>sale.NeedsHostLevelSync(stored,true));
    }
}
