using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Combat.Careers;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class EndWindow
    {
        internal FightManager Fight=null!;internal FightUnit Turn=null!;internal FightUI Screen=null!;
        internal StatusManager Body=null!;internal ScopeRef Scope;internal string Event="";internal int Batch;
    }
    private sealed class PeerEnd
    {
        public string Id="",Actor="",Target="",Room="",Seat="";
        public int Birth,Round;public long Members;
    }
    private sealed class OwnerEnd
    {
        internal string Room="";internal long Members;
        internal readonly List<(RoundBuff Held,int Stacks)> Effects=new();
    }
    private static readonly System.Reflection.FieldInfo ConsumedBatch=AccessTools.Field(typeof(FightManager),"lastConsumedActionIntentBatchRevision")
        ??throw new MissingFieldException(typeof(FightManager).Name,"lastConsumedActionIntentBatchRevision");
    private readonly Dictionary<(ScopeRef Scope,string Target,int Birth,int Batch),OwnerEnd> ownerEnds=new();
    private int deliveringStacks;
    private const string EndPatches="Aura.Core.OriginalRoundEnds";
    private Harmony? endPatches;
    private IDisposable? endProjection;
    private EndWindow? endWindow;
    private readonly ConditionalWeakTable<FightUnit,HashSet<(StatusManager Body,string Rule)>> endedTurns=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),PeerEnd> peerEnds=new();
    private readonly HashSet<(ScopeRef Scope,string Id)> receivedEnds=new();
    private RoundBuff? deliveringRound;
    private static string EndRule(RoundRule r)=>RankHash(r.Provider,r.Career,r.Buff,r.Version,string.Join("/",r.Grants));
    private static string EndIdentity(PeerEnd e)=>RankHash(e.Room,e.Members.ToString(),e.Seat,e.Actor,e.Target,e.Birth.ToString(),e.Round.ToString());
    private void AttachRoundEnds()
    {
        var h=new Harmony(EndPatches);
        try
        {
            h.Patch(AccessTools.Method(typeof(FightUI),"TurnBtn"),postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(OriginalPlayerEnd)));
            h.Patch(AccessTools.Method(typeof(FightManager),nameof(FightManager.DoAction),new[]{typeof(FightObject)}),
                postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(OriginalOtherEnd)));
            h.Patch(AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)}),
                prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(SendingRoundEnd)));
            h.Patch(AccessTools.Method(typeof(OtherObj),nameof(OtherObj.EndRound)),prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(FreezeOwnerEnd)));
            network.Ticked+=JoinRoundEnds;
            endProjection=network.RegisterMemberProjection("Combat.OriginalHolderEnd.v1",PublishRoundEnds,ReceiveRoundEnds);
            endPatches=h;
        }
        catch{h.UnpatchAll(EndPatches);throw;}
    }
    private void CloseRoundEnds(){network.Ticked-=JoinRoundEnds;ownerEnds.Clear();endPatches?.UnpatchAll(EndPatches);endProjection?.Dispose();peerEnds.Clear();receivedEnds.Clear();}
    private void ForgetRoundEnds(ScopeRef scope)
    {
        foreach(var key in peerEnds.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())peerEnds.Remove(key);
        receivedEnds.RemoveWhere(k=>k.Scope.Equals(scope));
        foreach(var key in ownerEnds.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ownerEnds.Remove(key);
    }
    private EndWindow? OriginalEnd(FightManager? fight,FightUI? ui,StatusManager? body)
    {
        if(fight==null||fight.IsFake||ui==null||body==null||cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||
            !ReferenceEquals(fight,FightManager.Instance)||!ReferenceEquals(ui,UIManager.Instance?.GetUI<FightUI>("FightUI"))||
            NativeTurn.GetValue(fight) is not FightUnit turn||!Living(fight,body))return null;
        return new EndWindow{Fight=fight,Screen=ui,Scope=scope,Turn=turn,Body=body,Event="EndRound"+body.InstanceId};
    }
    private bool OriginalEndLive(EndWindow w)=>scopes.IsLive(w.Scope)&&cards.Current.Equals(w.Scope)&&!w.Fight.IsFake&&
        ReferenceEquals(w.Fight,FightManager.Instance)&&ReferenceEquals(NativeTurn.GetValue(w.Fight),w.Turn)&&
        ReferenceEquals(w.Screen,UIManager.Instance?.GetUI<FightUI>("FightUI"))&&Living(w.Fight,w.Body);
    private static void OriginalPlayerEnd(FightUI __instance,ref IEnumerator __result)
    {
        var service=CareerScriptBridge.Current;
        if(service?.OriginalEnd(FightManager.Instance,__instance,FightPlayer.Instance?.Status as StatusManager) is EndWindow w&&w.Turn is Fight_PlayerTurn)
            __result=service.DuringRoundEnd(__result,w);
    }
    private static void OriginalOtherEnd(FightManager __instance,FightObject __0,ref IEnumerator __result)
    {
        var service=CareerScriptBridge.Current;
        if(service!=null&&__0 is OtherObj&&service.OriginalEnd(__instance,UIManager.Instance?.GetUI<FightUI>("FightUI"),__0.Status as StatusManager) is EndWindow w)
        {
            w.Batch=(int)ConsumedBatch.GetValue(__instance);
            __result=service.DuringRoundEnd(__result,w);
        }
    }
    private IEnumerator DuringRoundEnd(IEnumerator original,EndWindow w)
    {
        try
        {
            while(true)
            {
                var previous=endWindow;
                try{endWindow=OriginalEndLive(w)?w:null;if(endWindow!=null)GazeNativeEnding(w);if(!original.MoveNext())yield break;}
                finally{endWindow=previous;}
                yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private bool OwnRoundEnd(RoundBuff bound)
    {
        if(ReferenceEquals(deliveringRound,bound))return true;
        var w=endWindow;
        return w!=null&&(IsFieldAuthority||w.Body.fatherObject is FightPlayer)&&OriginalEndLive(w)&&ReferenceEquals(w.Body,bound.Unit)&&endedTurns.GetOrCreateValue(w.Turn).Add((w.Body,EndRule(bound.Rule)));
    }
    private static void SendingRoundEnd(string __0,bool __1)
    {
        var service=CareerScriptBridge.Current;var w=service?.endWindow;
        if(!__1&&service!=null&&w!=null&&w.Event==__0&&service.OriginalEndLive(w)&&w.Body.fatherObject is FightPlayer)
            service.EndGazeTurn(w.Scope,w.Body,w.Turn);
        if(__1||service==null||w==null||w.Event!=__0||!service.OriginalEndLive(w)||!service.IsFieldAuthority||
            w.Body.fatherObject is not Partner||service.FieldOwner(w.Body) is not string actor||actor==service.scopes.LocalPlayer.Id)return;
        try
        {
            var room=service.network.CurrentMembership;var slot=service.FieldSlot(w.Scope);
            service.ObserveFieldBody(w.Body);var birth=service.fieldBodies[(w.Scope,w.Body.InstanceId)].Birth;
            if(w.Batch<=0||!service.roundRules.Values.Any(r=>r.Grants.Length>0))return;
            var fact=new PeerEnd{Actor=actor,Target=w.Body.InstanceId,Seat=slot.Nonce,Birth=birth,Round=w.Batch,Members=room.Generation,Room=room.RoomId};
            fact.Id=EndIdentity(fact);
            if(!service.peerEnds.TryAdd((w.Scope,fact.Id),fact))return;
            service.network.ProjectionsChanged();
        }
        catch(Exception e){Diag.For(service.log, "buff.original-round-pending")?.Write(("reason", e.GetBaseException()));}
    }
    private IReadOnlyDictionary<string,string> PublishRoundEnds(ScopeRef scope,string member)
    {
        var m=network.CurrentMembership;var rows=new Dictionary<string,string>();
        if(scope.Kind!=ScopeKind.Battle||!m.IsHost)return rows;
        foreach(var p in peerEnds.Where(x=>x.Key.Scope.Equals(scope)&&x.Value.Actor==member&&x.Value.Room==m.RoomId&&x.Value.Members==m.Generation))
            rows[p.Key.Id]=JsonConvert.SerializeObject(p.Value);
        return rows;
    }
    private static void FreezeOwnerEnd(OtherObj __instance)
    {
        var service=CareerScriptBridge.Current;var w=service?.endWindow;
        if(service==null||service.IsFieldAuthority||w==null||w.Batch<=0||__instance is not Partner||!service.OriginalEndLive(w)||
            !ReferenceEquals(__instance.Status,w.Body)||!service.IsLocalBuffOwner(w.Body))return;
        var room=service.network.CurrentMembership;if(!room.Connected)return;
        service.ObserveFieldBody(w.Body);
        var key=(w.Scope,w.Body.InstanceId,service.fieldBodies[(w.Scope,w.Body.InstanceId)].Birth,w.Batch);
        if(service.ownerEnds.ContainsKey(key))return;
        var observation=new OwnerEnd{Room=room.RoomId,Members=room.Generation};
        foreach(var rule in service.roundRules.Values.Where(r=>r.Grants.Length>0))
        {
            var item=w.Body.GetBuff(rule.Buff);
            if(item?.scriptExecutor is not ScriptExecutor script||!ReferenceEquals(script.Self,w.Body)||item.buffConfig?.Level is not int count||count<=0)continue;
            service.ObserveRoundBuff(script,CareerMoment.BuffApplied);
            if(service.roundBuffs.TryGetValue(script,out var original))observation.Effects.Add((original,count));
        }
        service.ownerEnds.Add(key,observation);service.JoinRoundEnds();
    }
    private void ReceiveRoundEnds(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        var m=network.CurrentMembership;
        if(scope.Kind!=ScopeKind.Battle||!m.Connected||m.IsHost||!scopes.IsLive(scope))return;
        foreach(var p in delta.Where(x=>x.Value!=null))
        {
            var e=JsonConvert.DeserializeObject<PeerEnd>(p.Value!);
            if(e==null||e.Id!=p.Key||e.Id!=EndIdentity(e)||e.Room!=m.RoomId||e.Members!=m.Generation||e.Actor!=m.LocalMember||
                !Guid.TryParseExact(e.Seat,"N",out _)||!ValidId(e.Target)||e.Birth<1||e.Round<1||receivedEnds.Contains((scope,p.Key)))continue;
            peerEnds[(scope,p.Key)]=e;
        }
        JoinRoundEnds();
    }
    private void JoinRoundEnds()
    {
        var m=network.CurrentMembership;
        if(!m.Connected||m.IsHost||cards.Current is not ScopeRef scope||!fieldSlots.TryGetValue(scope,out var slot)||
            FightManager.Instance is not FightManager fight||fight.IsFake)return;
        foreach(var p in peerEnds.Where(s=>s.Key.Scope.Equals(scope)).ToArray())
        {
            var e=p.Value;
            if(e.Seat!=slot.Nonce||e.Room!=m.RoomId||e.Members!=m.Generation||e.Actor!=m.LocalMember||
                !ownerEnds.TryGetValue((scope,e.Target,e.Birth,e.Round),out var seen)||seen.Room!=e.Room||seen.Members!=e.Members)continue;
            peerEnds.Remove(p.Key);
            if(!receivedEnds.Add(p.Key))continue;
            foreach(var source in seen.Effects)
            {
                var held=source.Held;
                if(!fight.statuses.TryGetValue(e.Target,out var body)||!ReferenceEquals(body,held.Unit)||!Living(fight,body)||
                    !IsLocalBuffOwner(body)||!ReferenceEquals(body.GetBuff(held.Rule.Buff)?.scriptExecutor,held.Script))
                {Diag.For(log, "buff.original-round-closed")?.Write(("operation", e.Id), ("unit", e.Target));continue;}
                var previous=deliveringRound;int oldStacks=deliveringStacks;
                try{deliveringRound=held;deliveringStacks=source.Stacks;ConsumeRoundBuff(held);}
                finally{deliveringRound=previous;deliveringStacks=oldStacks;}
            }
        }
    }
}
