using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Aura.Adventure.Tests;

internal static class ExpeditionSettlementChecks
{
    private static void Check(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
    private static RoleTable Player(string id="guest")
    {
        var role=(RoleTable)FormatterServices.GetUninitializedObject(typeof(RoleTable));
        role.Id=id;role.IsStarted=true;
        role.SpecialVarMap=new Dictionary<string,string>{{"Aura.Core.StartReused","0"}};
        role.VarsMap=OpeningBaseline.Names.ToDictionary(x=>x,_=>0);
        role.ChooseVars=new List<string>();role.ExtraordinaryBlessings=new ObservableCollection<string>();
        role.cardList=new ObservableCollection<DataConfig>();role.UnCardList=new ObservableCollection<DataConfig>();
        role.relicList=new ObservableCollection<DataConfig>();role.WithoutArmedRelicList=new ObservableCollection<DataConfig>();
        role.blessingConfigs=new ObservableCollection<DataConfig>();role.enchasedDict=new Dictionary<string,DataConfig>();
        role.OtherVarUpperBound=50;
        return role;
    }
    private static DataConfig Item(string instance,string definition)
    {
        var item=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
        item.data=new Dictionary<string,string>{{"Id",definition}};
        item.Vars=new Dictionary<string,string>{{"Id",definition},{"InstanceID",instance}};
        return item;
    }
    internal static void Run(ExpeditionChoices policy,string root)
    {
        foreach(int before in new[]{7,9,19})Threshold(before);
        foreach(int before in new[]{9,19})RejoinAfterDelivery(root,before);
        RejoinAfterDelivery(root,9,true);
        foreach(int limit in new[]{2,5,12})OpeningAndReload(limit);
        DeferredAwards(policy);
    }
    private static void Threshold(int before)
    {
        var role=Player();
        role.VarsMap["Strength"]=before;
        if(before>=10)role.ExtraordinaryBlessings.Add("blessing_101");
        var row=new ExpeditionDecision{Save="save",Mode="mode"};
        var step=new ExpeditionAssetStep{Kind=ExpeditionEffect.GiveOrigin,Definition="Strength",Amount=2,Id=OpeningOrder.Hash(before)};
        var grant=new ExpeditionGrant{Player=role.Id};
        var order=grant.ForScript(row,step,OpeningBaseline.Read(role),(_,id)=>id);
        var scope=new ScopeRef(ScopeKind.Adventure,"save",1,OwnerRef.System);
        var binding=new NativeModes.ExpeditionOpening(scope,role,order);
        Check(binding.Owns(scope,row.Save,role)&&!binding.Owns(scope,row.Save,Player())&&!binding.Owns(scope,"other",role)&&
            !binding.Owns(new ScopeRef(ScopeKind.Adventure,"save",2,OwnerRef.System),row.Save,role),"Threshold accepted a replacement player or run");
        // Simulate the native synchronous VarsCheck and its separate next-frame addition.
        var state=new OpeningNativeRole.Steps{Signature=order.Signature,OperationSuffix=order.OperationSuffix,Step=1,Began=true,
            Last=OpeningNativeRole.Actual(role,order),OriginStart=before,Receipts={OpeningNativeRole.StepKey(order,0)}};
        var original=role.ExtraordinaryBlessings.ToArray();
        role.VarsMap["Strength"]+=order.OriginAdds[0];
        string id=before>=19?"blessing_105":"blessing_101";
        if(before>=9)role.ExtraordinaryBlessings.Add(id);
        OpeningNativeRole.ObserveThresholds(role,order,state,original);
        state.Issued=true;state.Witness=OpeningNativeRole.Actual(role,order);OpeningNativeRole.Write(role,state);
        var immediate=OpeningNativeRole.Apply(role,order);
        if(before==7)
        {
            Check(immediate.IsSuccess&&!OpeningNativeRole.AwaitingChild(state)&&role.blessingConfigs.Count==0,"A non-threshold gain stalled");
            return;
        }
        Check(!immediate.IsSuccess&&OpeningNativeRole.AwaitingChild(OpeningNativeRole.Read(role,order))&&role.blessingConfigs.Count==0,
            "The initial call must wait for the original callback");
        var pending=(System.Runtime.CompilerServices.ConditionalWeakTable<RoleTable,HashSet<string>>)typeof(OpeningNativeRole)
            .GetField("Scheduled",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!.GetValue(null)!;
        Check(pending.TryGetValue(role,out var callbacks)&&callbacks.Count==1,"Missing original delivery registration");
        OpeningNativeRole.RetireCallbacks(role,order);
        Check(callbacks!.Count==0,"Rebinding the same role retained an unavailable delivery");
        OpeningNativeRole.ObserveThresholds(role,order,state,original);
        var closure=new object();OriginWriteJournal.Track(closure,binding);
        Check(!OriginWriteJournal.AllowDelay(closure,null,role,id)&&
            !OriginWriteJournal.AllowDelay(closure,new NativeModes.ExpeditionOpening(scope,role,order),role,id)&&
            OriginWriteJournal.AllowDelay(closure,binding,role,id)&&!OriginWriteJournal.AllowDelay(closure,binding,role,id),"Duplicate or stale delayed delivery");
        var blessing=Item("physical",id);role.blessingConfigs.Add(blessing);
        var receipt=OpeningNativeRole.BeginBlessing(role,order,blessing,id)??throw new InvalidDataException("Lost the delayed blessing");
        role.SpecialVarMap["ScriptCompleted"]="1";
        OpeningNativeRole.FinishBlessing(receipt,Player());
        Check(OpeningNativeRole.AwaitingChild(OpeningNativeRole.Read(role,order)),"A replacement player acknowledged a blessing");
        OpeningNativeRole.FinishBlessing(receipt,role);
        Check(OpeningNativeRole.BeginBlessing(role,order,blessing,id)==null&&
            !OpeningNativeRole.AwaitingChild(OpeningNativeRole.Read(role,order)),"Original receipt consumed twice");
        role.SpecialVarMap["Aura.Core.StartReused"]="1";
        Check(OpeningNativeRole.Apply(role,order).IsSuccess&&OpeningNativeRole.Apply(role,order).IsSuccess&&
            role.blessingConfigs.Count==1&&role.VarsMap["Strength"]==before+2,"Completed threshold failed to resume exactly once");
        Check(!OriginWriteJournal.AllowDelay(closure,null,role,id)&&!OriginWriteJournal.AllowDelay(closure,binding,role,id),
            "A late callback survived the original step");
    }
    // Unity's ScriptExecutor constructor requires a running player. Keep the game's
    // JSON fields and OnDeserialized hooks, bypass only construction in the offline runner.
    private sealed class OfflineBlessingResolver:DefaultContractResolver
    {
        protected override JsonObjectContract CreateObjectContract(Type type)
        {
            var contract=base.CreateObjectContract(type);
            if(type==typeof(DataConfig))contract.DefaultCreator=()=>FormatterServices.GetUninitializedObject(type);
            return contract;
        }
    }
    private static DataConfig StoredBlessing(string instance,string id)
    {
        var item=Item(instance,id);
        item.Vars["RawData"]=Convert.ToBase64String(GZip.CompressString(JsonConvert.SerializeObject(item.data)));
        foreach(string key in new[]{"DesVal1","DesVal2","DesVal3","DesVal4"})item.Vars[key]="";
        item.Vars["ThisCount"]="0";item.Vars["layersExperienced"]="0";
        return item;
    }
    private static void RejoinAfterDelivery(string root,int before,bool selected=false)
    {
        RoleTable Original()
        {
            var player=Player();player.VarsMap["Strength"]=before;
            if(before>=10)player.ExtraordinaryBlessings.Add("blessing_101");
            return player;
        }
        var role=Original();var row=new ExpeditionDecision{Save="save",Mode="mode"};
        var step=selected?new ExpeditionAssetStep{Kind=ExpeditionEffect.GiveBlessing,Definition="blessing_1",Instance="chosen",Id=OpeningOrder.Hash("selected")}:
            new ExpeditionAssetStep{Kind=ExpeditionEffect.GiveOrigin,Definition="Strength",Amount=2,Id=OpeningOrder.Hash(before)};
        var order=new ExpeditionGrant{Player=role.Id}.ForScript(row,step,OpeningBaseline.Read(role),(_,id)=>id);
        var journal=OriginWriteJournal.Open(root,order,"");
        var state=new OpeningNativeRole.Steps{Signature=order.Signature,OperationSuffix=order.OperationSuffix,Step=selected?5:1,Began=true,
            Last=OpeningNativeRole.Actual(role,order),OriginStart=selected?0:before};
        for(int i=0;i<state.Step;i++)state.Receipts.Add(OpeningNativeRole.StepKey(order,i));
        var markers=role.ExtraordinaryBlessings.ToArray();
        OpeningNativeRole.NativeBlessing? own=null;
        if(selected)
        {
            OpeningNativeRole.Write(role,state);
            journal.EnterBlessing(role,state,step.Instance);
            var chosen=StoredBlessing(step.Instance,step.Definition);role.blessingConfigs.Add(chosen);
            own=OpeningNativeRole.BeginBlessing(role,order,chosen,step.Definition)??throw new InvalidDataException("Missing selected blessing");
        }
        else journal.Enter(role,state,"Strength");
        role.VarsMap["Strength"]+=2;role.SpecialCount=1;
        if(!selected)journal.ObserveNotification(role,order);
        var id=before==9?"blessing_101":"blessing_105";
        role.ExtraordinaryBlessings.Add(id);
        if(own!=null)
        {
            OpeningNativeRole.FinishBlessing(own,role);
            journal.RecordChild(role,OpeningNativeRole.Read(role,order)!);
        }
        else
        {
            OpeningNativeRole.ObserveThresholds(role,order,state,markers);
            state.Issued=true;state.Witness=OpeningNativeRole.Actual(role,order);journal.Returned(role,state);OpeningNativeRole.Write(role,state);
        }
        Check(journal.StartChild(id),"Couldn't begin the authorized child");
        var restarted=OriginWriteJournal.Open(root,order,journal.Site);
        Check(!restarted.StartChild(id),"An already started child could be dispatched after reload");
        var item=StoredBlessing("original",id);
        role.blessingConfigs.Add(item);
        var receipt=OpeningNativeRole.BeginBlessing(role,order,item,id)!;
        OpeningNativeRole.FinishBlessing(receipt,role);
        journal.RecordChild(role,OpeningNativeRole.Read(role,order)!);
        var restored=Original();restored.SpecialVarMap["Aura.Core.StartReused"]="1";
        int observers=0;
        restored.blessingConfigs.CollectionChanged+=(_,_)=>observers++;
        restored.ExtraordinaryBlessings.CollectionChanged+=(_,_)=>observers++;
        var resumed=OriginWriteJournal.Open(root,order,journal.Site);
        step.Opening=order;step.Started=ExpeditionGrant.Fingerprint(Original());step.OriginSite=journal.Site;
        var grant=new ExpeditionGrant{Player=role.Id,Cursor=1,Steps={step}};
        row.OriginalRoles[role.Id]=step.Started;row.Approvals[role.Id]=new ExpeditionApproval{Plan=grant};
        var settings=JsonConvert.DefaultSettings;
        Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Unit> result;
        try
        {
            var resolver=new OfflineBlessingResolver();
            JsonConvert.DefaultSettings=()=>new JsonSerializerSettings{ContractResolver=resolver};
            result=OpeningNativeRole.Apply(restored,order,resumed);
            Check(result.IsSuccess,result.IsSuccess?"":result.Error.Message);
            step.Actual=NativeModes.StampGrantStep(restored,step.Id);
            var prior=Original();prior.blessingConfigs.CollectionChanged+=(_,_)=>observers++;
            Check(!NativeModes.RestoreScriptCheckpoint(root,row,grant,prior,(_,_)=>"changed")&&prior.blessingConfigs.Count==0,
                "Checkpoint recovery used another source revision");
            Check(NativeModes.RestoreScriptCheckpoint(root,row,grant,prior,(_,id)=>id)&&prior.blessingConfigs.Last().InstanceID=="original"&&
                !NativeModes.RestoreScriptCheckpoint(root,row,grant,prior,(_,id)=>id)&&observers==0,
                "Persisted cursor could not resume against the last host checkpoint exactly once");
        }
        finally{JsonConvert.DefaultSettings=settings;}
        Check(OpeningNativeRole.HasSeal(restored,order)&&observers==0&&
            restored.blessingConfigs.Count==(selected?2:1)&&restored.blessingConfigs.Last().InstanceID=="original"&&restored.VarsMap["Strength"]==before+2,
            "A stale host role repeated the native callback or lost the original physical blessing");
        var conflict=Original();conflict.SpecialVarMap["Changed"]="asset";
        Check(!OpeningNativeRole.Apply(conflict,order,resumed).IsSuccess&&conflict.blessingConfigs.Count==0,
            "Restoration overwrote another asset");
    }
    private static void OpeningAndReload(int capacity)
    {
        var role=Player();role.MaxAlCardCount=capacity;role.VarsMap["Wisdom"]=50;
        role.cardList.Add(Item("main","card_1"));role.CardTopCount=1;
        role.UnCardList.Add(Item("reserve","card_2"));
        var previous=OpeningBaseline.Read(role);
        string physical=NativeModes.PhysicalDigest(role,"");
        var oldHashes=OpeningBaseline.NativeDigests(role,null,null).ToArray();
        Check(oldHashes.Length==3&&oldHashes.Distinct().Count()==3,"Missing original launch-bit witnesses");
        previous.NativeState=oldHashes[capacity==5?2:1];
        var order=new OpeningOrder{Signature=OpeningOrder.Hash(capacity),Player=role.Id,ReplaceDeck=true,Before=previous,
            Cards=previous.Deck,OriginAdds=new int[4]};
        role.SpecialVarMap["Aura.Core.StartReused"]="1";
        Check(ExpeditionGrant.Fingerprint(role)==oldHashes[0]&&NativeModes.PhysicalDigest(role,"")==physical&&
            oldHashes.All(h=>ExpeditionGrant.Fingerprint(role,h)==h),"Only the reused-role flag changed");
        role.SpecialVarMap["GoldReceipt"]="changed";
        Check(!OpeningNativeRole.Apply(role,order).IsSuccess&&oldHashes.All(h=>ExpeditionGrant.Fingerprint(role,h)!=h),
            "A gameplay field was ignored along with the session bit");
        role.SpecialVarMap.Remove("GoldReceipt");
        role.cardList[0].Vars["InstanceID"]="other";
        Check(!OpeningNativeRole.Apply(role,order).IsSuccess,"A different card instance matched the original order");
        role.cardList[0].Vars["InstanceID"]="main";
        Check(OpeningNativeRole.Apply(role,order).IsSuccess&&role.UnCardList.Count==0&&role.MaxAlCardCount==capacity&&
            ExpeditionGrant.HasRoom(role),"Opening replacement lost the native reserve capacity");
        for(int i=0;i<capacity;i++)role.UnCardList.Add(Item("reserve"+i,"card_2"));
        Check(!ExpeditionGrant.HasRoom(role),"Wisdom overrode the native reserve limit");
        var snapshot=JObject.Parse(@"{'Money':12,'SpecialVarMap':{'Aura.Core.StartReused':'0'}}");
        var old=OpeningOrder.Hash(OpeningBaseline.Canonical(snapshot));
        snapshot["Money"]=13;
        Check(OpeningBaseline.RoleDigests(snapshot).Match(old)!=old,"A changed wallet was accepted");
    }
    private static void DeferredAwards(ExpeditionChoices policy)
    {
        var floor=new ExpeditionFloor{Save="save",Mode="abyss",Run="run",Floor=1};
        var book=ExpeditionChoiceBook.Empty(floor);
        string[] members={"host","guest","third"};
        var row=ExpeditionDecision.Create(floor,"floor","",policy.Hazards,3,0,new string('a',64),-1);
        book.Rows[row.Id]=row;
        row.Offers=new[]{"sacrifice","crack-cards","evolution"};
        foreach(int i in Enumerable.Range(0,3))Check(row.Change("pick",i,"",members,_=>true)=="","Cannot pick mandatory strategies");
        Check(row.Change("confirm",0,"",members,_=>true)=="","Mandatory sacrifice blocked");
        for(int space=0;space<=2;space++)
        {
            string actor=members[space];
            var approval=new ExpeditionApproval{Plan=new ExpeditionGrant{Order=row.Operation(actor),Player=actor}};
            row.Approvals[actor]=approval;
            row.OriginalRoles[actor]="original";
            var originalSteps=new JArray();
            for(int i=0;i<2;i++)
            {
                string id=OpeningOrder.Hash(new object[]{row.Operation(actor),i});
                var step=new ExpeditionAssetStep{Kind=ExpeditionEffect.GiveCards,Definition="card_1",Instance=new Guid(id.Substring(0,32)).ToString(),
                    Rule="source",Id=id};
                approval.Plan.Steps.Add(step);
                var before=new ExpeditionRoleState{DeckLimit=0,ReserveLimit=space};
                var after=new ExpeditionRoleState{DeckLimit=0,ReserveLimit=space};
                if(i>0&&space>0)before.Baseline.Reserve=new[]{new OpeningAsset{Instance=approval.Plan.Steps[0].Instance,Definition="card_1"}};
                after.Baseline.Reserve=before.Baseline.Reserve;
                approval.Last=before;
                if(i<space)
                {
                    Check(!approval.Observe(row,Player(actor),step,after,(_,_)=>""),"An empty slot was treated as delivery");
                    after.Baseline.Reserve=before.Baseline.Reserve.Append(new OpeningAsset{Instance=step.Instance,Definition=step.Definition}).ToArray();
                }
                Check(approval.Observe(row,Player(actor),step,after,(_,_)=>"")&&step.Native.Single()==(i<space?"reserve":"deferred"),
                    "Missing receipt for a physical or reserved card");
                approval.Observed.Add("step-"+i);
                originalSteps.Add(new JObject{["id"]=id,["kind"]=step.Kind.ToString(),["definition"]=step.Definition,["instance"]=step.Instance,
                    ["after"]=approval.Observed[i],["actual"]=new JArray(i<space?"reserve":"native-capacity")});
            }
            var priorSeal=new JObject{["operation"]=row.Operation(actor),["original"]="original",["missing"]=0,["steps"]=originalSteps};
            var checkpoint=new ExpeditionCheckpoint{Ordinal=2,Step=approval.Plan.Steps[1].Id};
            if(space==0)approval.Plan.Steps[0].Native=Array.Empty<string>();
            Check(approval.VerifyEnd(row,actor,priorSeal,checkpoint)&&approval.VerifyEnd(row,actor,priorSeal,checkpoint),
                "A saved overflow receipt must work before or after the host's checkpoint upgrade");
            if(space==0)
            {
                var step=approval.Plan.Steps[0];
                foreach(string claimed in new[]{"deck","reserve"})
                {
                    step.Native=new[]{claimed};
                    Check(!approval.VerifyEnd(row,actor,priorSeal,checkpoint),"A real delivery turned into a pending card");
                }
                step.Kind=ExpeditionEffect.GivePackCard;step.Native=Array.Empty<string>();
                originalSteps[0]["kind"]=step.Kind.ToString();
                Check(!approval.VerifyEnd(row,actor,priorSeal,checkpoint),"An unavailable personal pack became a pending sacrifice");
                step.Kind=ExpeditionEffect.GiveCards;step.Native=new[]{ExpeditionDeferredCard.Pending};
            }
            row.Proofs[actor]="proof";
            book.ReserveCards(row,actor,approval);book.ReserveCards(row,actor,approval);
            Check(book.DeferredFor(actor).Length==2-space,"A reserved card was lost or duplicated");
        }
        row.SharedApplied=true;
        var restored=ExpeditionChoiceBook.Read(book.Encode(),floor);
        Check(restored.Deferred!.Count==3&&restored.DeferredFor("other").Length==0&&
            ExpeditionProgress.Read(restored,floor,members,true,7,2).Stage=="map","Reserved cards blocked map access or crossed ownership");
        var local=restored.DeferredFor("guest");var card=local.Single();var role=Player();
        Check(card.Plan(role,false,out _)==DeferredCardAction.NoSpace,"No room");
        Check(card.Decide(role.Id,null,false,true,true)==DeferredCardAction.GiveDeck&&
            card.Decide(role.Id,null,true,true,true)==DeferredCardAction.AwaitReceipt,"Deck priority or existing receipt");
        bool Reject(string owner,string id)
        {
            try{card.Decide(owner,id,false,true,true);return false;}
            catch(InvalidOperationException){return true;}
        }
        Check(Reject("other",card.Definition)&&Reject(role.Id,"wrong"),"A foreign or conflicting physical card was eligible");
        role.MaxAlCardCount=1;
        Check(card.Plan(role,false,out _)==DeferredCardAction.GiveReserve,"Free slot did not unlock the original card");
        role.UnCardList.Add(Item(card.Instance,card.Definition));role.MaxAlCardCount=2;
        Check(card.Plan(role,false,out var held)==DeferredCardAction.RecordOwnership&&held==role.UnCardList[0],"A repeated snapshot duplicated an existing card");
        role.UnCardList.Clear();
        Check(card.Plan(role,true,out _)==DeferredCardAction.AwaitReceipt,"A legitimately removed card was reissued");
        var plain=new ModeExpedition(3,7,5).WithChoices(policy);
        Check(plain.CardRules==null&&NativeModes.TracksExpeditionCards(plain),"A provider without affix rules lost its physical card ledger");
        var physical=Item(card.Instance,card.Definition);
        role.UnCardList.Add(physical);
        var entered=NativeModes.CardMark.Observed(physical);
        string lifeKey=NativeModes.LifeKey("owner",card.Instance);
        JObject Disk()=>new JObject{["roleTable"]=new JObject{[role.Id]=JObject.FromObject(role)}};
        Check(entered.RecordMove(null,false)&&card.Received(entered)&&!NativeModes.CardMark.Observed(physical).RecordMove(entered,false),
            "Repeated appearance must not count as a second insertion");
        role.SpecialVarMap[lifeKey]=JsonConvert.SerializeObject(entered);
        Check(NativeModes.CardMarksOnDisk(Disk(),role,null,new[]{entered},"owner")&&!physical.Vars.ContainsKey("Tag"),
            "Receipt-only delivery required or injected a gameplay tag");
        role.UnCardList.Clear();
        var sold=NativeModes.CardMark.Observed(physical);
        Check(!NativeModes.CardMarksOnDisk(Disk(),role,null,new[]{entered},"owner")&&sold.RecordMove(entered,true)&&sold.Life==2,
            "A sale on the first frame must supersede the initial physical receipt");
        role.SpecialVarMap[lifeKey]=JsonConvert.SerializeObject(sold);
        var reloaded=JsonConvert.DeserializeObject<NativeModes.CardMark>(role.SpecialVarMap[lifeKey])!;
        Check(NativeModes.CardMarksOnDisk(Disk(),role,null,new[]{reloaded},"owner")&&card.Received(reloaded)&&card.Plan(role,true,out _)==DeferredCardAction.AwaitReceipt,
            "A sold card disappeared from the durable history or was delivered on reload");
        var claims=JArray.Parse(@"[
            {'member':'host','floor':1,'state':'DeferredAtExit','last':1},
            {'member':'guest','floor':1,'state':'DeferredAtExit','last':1},
            {'member':'host','floor':1,'state':'DeferredAtExit','last':1},
            {'member':'third','floor':1,'state':'OfflineDeferred','last':1},
            {'member':'third','floor':2,'state':'NeedsReconciliation','last':3}]");
        var entries=AdventureModeService.DescribeExitClaims(claims,"host",new Dictionary<string,string>()).ToArray();
        Check(entries.Length==4&&entries[0].Member=="本人"&&entries[0].Progress=="待领 2 张"&&
            entries[1].Member=="成员 1"&&entries[1].Progress=="待领 1 张"&&!entries[1].Status.Contains("离线")&&
            entries[2].Status.Contains("离线")&&entries[2].Member==entries[3].Member&&entries[3].Progress=="已核 3 步",
            "Departure history mixed up owner, online member, offline claims or card counts");
        var edited=restored.ForEdit();edited.Deferred!.RemoveAll(c=>c.Member=="guest");
        Check(restored.DeferredFor("guest").Length==1&&edited.DeferredFor("guest").Length==0,"Failed save changed the original queue");
        var consent=new ExpeditionDeferredConsent();
        string Key(string generation,int level,ExpeditionDeferredCard[] items)=>consent.Key(generation,floor.Run,1,level,"guest",items);
        consent.Set("room",floor.Run,1,0,"guest",local,true);
        Check(consent.Allowed("guest",Key("room",0,local))&&!consent.Allowed("host",Key("room",0,local))&&
            !consent.Allowed("guest",Key("room",1,local))&&!consent.Allowed("guest",Key("other",0,local))&&
            !consent.Allowed("guest",Key("room",0,restored.DeferredFor("host"))),"Consent leaked across members, nodes or receipts");
        consent.Set("room",floor.Run,1,0,"guest",local,false);
        Check(!consent.Allowed("guest",Key("room",0,local)),"Withdrawal did not restore the departure gate");
    }
}
