using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Companions.Tests;

internal static partial class InitialRosterChecks
{
    private static void CheckWarehouse(RoundServices world,ICoreSession session,string repository,ICompanionCollectionApi collection,
        string slime,string cat,string[] flowers,WarehouseDraw payment)
    {
        const string rule="Terrias/SpiritForm",flower="Terrias/TenacityFlower",plume="Terrias/TenacityPlume";
        var dev=Read(session.GetService<ICompanionDevelopmentApi>());
        var ranks=Read(session.GetService<ICompanionAscensionApi>());
        var carry=Read(session.GetService<ICompanionCarryApi>());
        var gear=Read(session.GetService<ICompanionEquipmentApi>());
        var wish=Read(session.GetService<ICompanionEquipmentDrawApi>());
        var file=Read(world.Collections.RosterFile(world.Scopes.LocalPlayer));
        var book=world.Views.Archives.Pages["Terrias/Spirits"].Book!;
        var frames=new JArray();
        CompanionCarryRoster Team()=>Read(carry.GetRoster(Collection,null));
        EquipmentInventory Store()=>Read(gear.GetInventory(Collection));
        CompanionLoadout Profile(string id)=>Read(dev.PreviewLoadout(Collection,id,rule));
        long Revision()=>Team().Revision.Value;
        var start=Revision();
        foreach(var spec in new[]{"Terrias/Vitality","Terrias/Strength"})
            Check(!dev.Train(Collection,cat,Profile(cat).IndividualRevision,spec,"attempt-"+spec).IsSuccess,"retired training rejected "+spec);
        foreach(var spec in new[]{flower,plume})
            Check(!dev.GrantEquipment(Collection,spec,"grant-"+spec).IsSuccess&&!gear.GrantEquipment(Collection,spec,"graded-"+spec,2).IsSuccess,
                "both retired grant paths rejected "+spec);
        Check(Revision()==start&&Store().Items.Count==15,"retired operations write no items or receipts");

        // Load old values without relying on the retired write APIs to manufacture a sample.
        string oldFlower=AtomicFileStore.Key("legacy-flower"),oldPlume=AtomicFileStore.Key("legacy-plume");
        Read(file.Reserve(Collection,int.MaxValue,"second","same-species","enemy_10001",Team().Revision));
        var birth=Read(file.ReadDevelopment(Collection,d=>Result<JObject>.Success((JObject)d.Individuals[slime]!["birth"]!.DeepClone())));
        var original=file.BirthInventory;
        file.BirthInventory=(_,_,_)=>birth;
        try{Read(file.Confirm(Collection,"second","same-species","enemy_10001"));}
        finally{file.BirthInventory=original;}
        string donor=Read(collection.GetCollection(Collection)).Individuals.Single(v=>v.OriginalCapture=="second").Id;
        var baseCat=Profile(cat);
        Read(file.ChangeDevelopment(Collection,"Fixture","Warehouse","sample","existing",new JArray(),d=>{
            var person=(JObject)d.Individuals[cat]!;
            person["training"]=new JObject{["Terrias/Vitality"]=3,["Terrias/Strength"]=2};
            void OldItem(string id,string spec,string slot)
            {
                d.Items[id]=new JObject{["rule"]=spec,["origin"]="old/"+slot,["level"]=1,["revision"]=1,
                    ["material"]="Terrias/Essence",["grade"]=1,["wearer"]=cat};
                person["equipment"]![slot]=id;
            }
            OldItem(oldFlower,flower,"flower");OldItem(oldPlume,plume,"plume");
            d.Materials["Terrias/Essence"]=120;
            d.Individuals[donor]!["originalForm"]=d.Individuals[slime]!["originalForm"]!.DeepClone();
            return Result<(string,long,long)>.Success((cat,d.Revision,d.Revision+1));
        }));
        var legacy=Profile(cat);
        Check(legacy.Attributes.Health==baseCat.Attributes.Health+6+8+10&&legacy.Attributes.Attack==baseCat.Attributes.Attack+2+2,
            "old training, originals and fixed two-piece bonus still affect battle");
        CheckWarehouseDeployment(world,legacy);
        Read(dev.Equip(Collection,donor,Profile(donor).IndividualRevision,flowers[1],"wear-donor"));
        Read(carry.SetRoster(Collection,null,Team().Revision,new string?[]{slime,cat,null,null,null,null},"seed-team"));
        ViewHost.Instance Screen()=>Read(world.Views.Mount(world.Views.Visible(ViewSurface.Overlay).Single(v=>v.Id.LocalId=="SpiritWarehouse"),world.Scopes.Root));
        string Text(string path)=>Screen().Root.Panel?.Parts.LastOrDefault(p=>p.Type==PanelSheet.Kind.Text&&p.Path==path).Value??"";
        void Press(string key,string? value=null)
        {
            var frame=Screen();
            if(!frame.Components.TryGetValue(key,out var control)||!control.Enabled)
                throw new InvalidOperationException("Missing "+key+" on "+Text("Empty/Hint")+" "+Text("Footer/Hint")+" "+string.Join(",",frame.Components.Keys));
            Read(world.Views.Input(frame,key,value));
        }
        void Capture(string name)
        {
            var screen=Screen();var panel=screen.Root.Panel!;
            Check(panel.Bundle=="spiritwarehouse.bundle"&&panel.Parts.Count<1024&&
                !panel.Parts.Any(p=>p.Value.Contains("捕获赠礼")||p.Value.Contains("能力训练")||
                    p.Type==PanelSheet.Kind.Button&&p.Path.Contains("Element")),"warehouse "+name+" "+panel.Parts.Count);
            frames.Add(new JObject{["name"]=name,["prefab"]=panel.Prefab,["parts"]=JArray.FromObject(panel.Parts),
                ["poses"]=JArray.FromObject(screen.Root.PanelPortraits!.Select(p=>new{key=p.Key,subject=p.Value.Subject,
                    animated=p.Value.Motion==AppearanceMotion.Frames}))});
        }
        Read(book.OpenPanel!());Capture("Collection");
        Check(book.PanelVisible!()&&Text("Stage/Name").StartsWith("普拉提黏黏")&&Text("Collection/Index/Count")=="59 只","keeper opens personal warehouse");
        var stale=Screen();
        Press("Search","猫猫");Capture("Search");
        Check(Text("Stage/Name")=="使魔猫猫"&&!world.Views.Input(stale,"First").IsSuccess,"filter selects matching identity and retires old actions");
        Press("Search","无匹配");Capture("Empty");Press("ResetFilter");
        Press("Filter");Capture("Filters");Press("Option1");Press("CancelSheet");Press("CancelSheet");
        Press("GridNext");Press("GridPrevious");Press("Mate1");
        Press("Abilities");Capture("Abilities");Press("Equipment");Capture("Equipment");
        Press("Section1");Capture("Growth");
        Press("MemberLock");Press("CancelSheet");Check(!Read(ranks.GetAscension(Collection,rule,cat)).Locked,"cancelled lock");
        Press("MemberLock");Press("Confirm");Check(Read(ranks.GetAscension(Collection,rule,cat)).Locked,"lock confirmed");
        Press("Mate0");Press("Merge");Press("Donor0");Capture("Ascension");Press("ReviewMerge");Capture("Confirm");
        long before=Revision();Press("Back");
        Check(before==Revision()&&Store().Items.Single(x=>x.Equipment.Id==flowers[1]).Equipment.EquippedBy==donor,"merge cancellation preserves donor and item");
        Press("ReviewMerge");Press("Confirm");
        Check(!Read(collection.GetCollection(Collection)).Individuals.Any(i=>i.Id==donor)&&
            Store().Items.Single(x=>x.Equipment.Id==flowers[1]).Equipment.EquippedBy==null,"confirmed merge returns originals and consumes only the selected material");
        Press("Increase0");Capture("Allocation");
        var initial=Read(ranks.GetAscension(Collection,rule,slime));
        var expected=Read(((ICompanionGrowthPreviewApi)ranks).PreviewGrowth(Collection,rule,slime,initial.IndividualRevision,new CompanionOrigins(1,0,0,0),Array.Empty<string>()));
        Press("ApplyPoints");
        Check(Profile(slime).Growth!.Origins.Magic==expected.Growth!.Origins.Magic&&Read(ranks.GetAscension(Collection,rule,slime)).Allocation.Magic==1,
            "proposed origin allocation matches saved battle stats");
        Press("Section3");Press("Seat1","Seat0");Capture("Formation");
        Check(Team().Slots[0]==slime,"drag only previews");Press("Place");
        Check(Team().Slots[0]==cat&&Team().Slots[1]==slime,"confirmed default swap");
        Press("Section2");Capture("Vault");Press("FindGear","昭武翎羽");Press("FilterGear");Press("Option2");
        Capture("Fixed");Press("GearLock");Press("Confirm");Press("Enhance");Press("Confirm");
        Check(Store().Items.Single(x=>x.Equipment.Id==oldPlume) is {Locked:true,Equipment.Level:2}&&
            Profile(cat).Attributes.Attack==legacy.Attributes.Attack+2,"old fixed equipment still locks and upgrades without new grants");
        Press("Batch");Press("Relic0");Press("Batch");Capture("Protected");
        Check(!Screen().Components.ContainsKey("Confirm"),"batch refuses protected equipment");Press("Back");Press("Back");
        Press("Equip");Capture("Wearers");Press(Screen().Components["Option0"].Enabled?"Option0":"Option1");Capture("Transfer");Press("Back");Press("Back");
        Press("Presets");Press("Extra");Press("Relic0");Press("Batch");Press("PresetName","林间晨露");Capture("SavePreset");Press("Confirm");Press("Confirm");
        Check(Store().Presets["林间晨露"].Single()==oldPlume,"preset saves the physical item");
        var settings=(IEquipmentPresetPreviewApi)gear;
        var projected=Read(settings.PreviewPreset(Collection,rule,cat,"林间晨露",Store().Revision));
        Check(projected.Equipment.Count==1&&Profile(cat).Equipment.Count==2&&
            !settings.PreviewPreset(Collection,rule,slime,"林间晨露",Store().Revision).IsSuccess,
            "preview removes omitted slots on a copy and refuses someone else's item");
        Press("ClearFindGear");Press("FilterGear");Press("Option0");
        Press("Wishes");Capture("Wishes");
        var state=Read(wish.GetState("Terrias/ArtifactWishes"));
        Press("Option1");Press("Target0");Press("CancelSheet");Press("Target0");Press("Confirm");
        var next=Read(wish.GetState("Terrias/ArtifactWishes"));
        Check(next.Pool!=state.Pool&&next.RarityPity==state.RarityPity&&next.Truth==state.Truth&&Store().Items.Count==17,"changing target preserves pity and spends nothing");
        payment.Items=flowers.Take(10).ToArray();
        Press("Confirm");Capture("ConfirmWish");Press("Back");
        Check(payment.Calls==0,"cancel spends nothing");
        Press("Confirm");var current=Screen();Press("Confirm");Capture("Opening");
        Check(payment.Calls==1&&!world.Views.Input(current,"Confirm").IsSuccess&&
            Screen().Root.Panel!.Parts.Any(p=>p.Type==PanelSheet.Kind.Movie),"one draw and no second submission during opening");
        Press("Close");Capture("WishResults");
        Check(Screen().Root.Panel!.Parts.Count(p=>p.Type==PanelSheet.Kind.Reveal)==10,"ten receipt cards after skip");
        Press("Back");Press("Wishes");Press("Extra");Press("Close");
        Check(payment.Calls==1,"return and review never submit another draw");
        Press("Section3");Press("Mate0");Press("Seat2");
        var outdated=Screen();
        Read(carry.SetRoster(Collection,null,Team().Revision,new string?[6],"external-team"));
        var accepted=world.Views.Input(outdated,"Place");
        Check(Team().Slots.All(x=>x==null)&&(!accepted.IsSuccess||Text("Footer/Hint").Contains("更新")),
            "a stale swap cannot overwrite a changed team "+Text("Footer/Hint")+" "+Team().Slots.Count(x=>x!=null));
        Press("Back");Check(!book.PanelVisible!(),"closing releases the house entry");
        Read(book.OpenPanel!());Screen();
        world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,"warehouse-run");
        Check(!book.PanelVisible!(),"entering adventure dismisses the warehouse");
        string folder=Directory.CreateDirectory(Path.Combine(repository,"build","gui","SpiritWarehouseLive")).FullName;
        File.WriteAllText(Path.Combine(folder,"views.json"),new JObject{["frames"]=frames}.ToString(Formatting.None));
    }

    // No native wallet debits in a UI test. The catalog, target selection and inventory are real.
    private sealed class WarehouseDraw:ICompanionEquipmentDrawApi
    {
        private readonly ICompanionEquipmentDrawApi inner;
        internal int Calls;
        internal string[] Items=Array.Empty<string>();
        private EquipmentDrawReceipt? completed;
        internal WarehouseDraw(ICompanionEquipmentDrawApi source)=>inner=source;
        public Result<EquipmentDrawRegistration> Register(EquipmentDrawDefinition table)=>inner.Register(table);
        public Result<EquipmentDrawRegistration> Update(EquipmentDrawRegistration original,EquipmentDrawDefinition table)=>inner.Update(original,table);
        public Result<Unit> Withdraw(EquipmentDrawRegistration original)=>inner.Withdraw(original);
        public Result<EquipmentDrawState> GetState(string catalog)
        {
            var read=inner.GetState(catalog);
            if(read.IsSuccess){read.Value.Truth=640-Calls*read.Value.Cost;read.Value.LastCompleted=completed?.Intent;}
            return read;
        }
        public Result<CompanionDevelopmentReceipt> SelectTarget(string catalog,string pool,string set,Revision expected,string intent)
            =>inner.SelectTarget(catalog,pool,set,expected,intent);
        public Result<EquipmentDrawReceipt> Draw(string catalog,Revision expected,string intent)
        {
            var state=Read(GetState(catalog));
            Check(state.Revision.Equals(expected)&&Items.Length==state.Count,"draw uses current revision and table");
            Calls++;
            completed=new EquipmentDrawReceipt(intent,"warehouse-owner",state.Pool,state.Target,"Complete",state.Cost,state.Truth,
                state.Truth-state.Cost,Items,"");
            return Result<EquipmentDrawReceipt>.Success(completed);
        }
        public Result<EquipmentDrawReceipt> GetReceipt(string collection,string intent)=>completed?.Intent==intent?
            Result<EquipmentDrawReceipt>.Success(completed):inner.GetReceipt(collection,intent);
        public Result<EquipmentDrawReceipt> Recover(string collection,string intent)=>throw new NotSupportedException();
        public Result<IReadOnlyList<EquipmentStatRoll>> GetStats(string collection,string item)=>inner.GetStats(collection,item);
    }
    private static void CheckWarehouseDeployment(RoundServices world,CompanionLoadout profile)
    {
        var service=world.Projections;var type=service.GetType();
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        object Unwrap(object result)
        {
            var t=result.GetType();
            if(!(bool)t.GetProperty("IsSuccess")!.GetValue(result)!)throw new InvalidOperationException(t.GetProperty("Error")!.GetValue(result)!.ToString());
            return t.GetProperty("Value")!.GetValue(result)!;
        }
        var native=type.GetField("native",flags)!;
        var saved=native.GetValue(service);
        try
        {
            native.SetValue(service,Activator.CreateInstance(typeof(CompanionProjectionChecks).GetNestedType("Host",BindingFlags.NonPublic)!,true));
            var frozen=Unwrap(type.GetMethod("FrozenRequest",flags)!.Invoke(service,new object?[]{profile,null})!);
            Unwrap(type.GetMethod("ValidateLoadout",flags)!.Invoke(service,new[]{world.Scopes.Root,profile.Owner,frozen,false})!);
            Check(true,"old training and equipment pass host deployment verification");
        }
        finally{native.SetValue(service,saved);}
    }
}
