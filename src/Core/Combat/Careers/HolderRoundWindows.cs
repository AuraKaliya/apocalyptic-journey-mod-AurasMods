using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HolderWindow
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;internal object Epoch=null!;internal FightUnit Turn=null!;internal FightUI Page=null!;
        internal StatusManager Actor=null!;internal int Batch;internal bool Player;
    }
    private sealed class OriginalOpponent
    {
        internal StatusManager Body=null!;internal int Birth;internal string Owner="";
        internal readonly Dictionary<string,(int Stacks,string Input,string Output)> Stacks=new();
    }
    private sealed class HolderFrame
    {
        internal HolderWindow Window=null!;internal int Birth;internal string Id="",Owner="";
        internal bool Authority,Retired,Scheduled,Started,Finished;
        internal readonly Dictionary<string,RoundConversion> Rules=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,(string Required,string Input,string Output)> Terms=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,(string Source,string Pulse)> Source=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,OriginalOpponent> Targets=new(StringComparer.Ordinal);
    }
    [ThreadStatic] private static HolderWindow? enteredHolder,runningHolder;
    private readonly Dictionary<(ScopeRef Scope,string Id),HolderFrame> holderFrames=new();
    private readonly ConditionalWeakTable<FightUnit,Dictionary<string,int>> holderPersonalEpochs=new();
    private readonly Dictionary<(ScopeRef Scope,string Player,int Birth,int Batch),int> holderPersonalSequence=new();
    private HolderWindow? OpenHolderWindow(FightManager? fight,FightUnit? turn,StatusManager? actor,bool player,bool pendingPeer=false)
    {
        if(holderRules.Count==0||fight==null||fight.IsFake||FightUI.IsReset||turn==null||actor==null||!Living(fight,actor)||
            !ReferenceEquals(fight,FightManager.Instance)||!ReferenceEquals(turn,NativeTurn.GetValue(fight))||
            cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||UIManager.Instance?.GetUI<FightUI>("FightUI") is not FightUI page)return null;
        int batch=(int)ConsumedBatch.GetValue(fight);
        if(player)
        {
            if(turn is not Fight_PlayerTurn||fight.fightType!=FightType.Player)return null;
        }
        else if(batch<1||actor.fatherObject is not OtherObj||!fight.ActionQueue.Contains(actor.fatherObject)||
            fight.fightType is FightType.None or FightType.Win or FightType.Loss or FightType.Escape||!pendingPeer&&fight.fightType==FightType.Player)return null;
        return new HolderWindow{Scope=scope,Fight=fight,Epoch=fight.TempVarsMap,Turn=turn,Page=page,Actor=actor,Batch=batch,Player=player};
    }
    private bool HolderWindowLive(HolderWindow w)=>cards.Current.Equals(w.Scope)&&scopes.IsLive(w.Scope)&&
        ReferenceEquals(w.Fight,FightManager.Instance)&&!w.Fight.IsFake&&!FightUI.IsReset&&ReferenceEquals(w.Epoch,w.Fight.TempVarsMap)&&
        ReferenceEquals(w.Page,UIManager.Instance?.GetUI<FightUI>("FightUI"))&&ReferenceEquals(w.Turn,NativeTurn.GetValue(w.Fight))&&
        Living(w.Fight,w.Actor)&&(int)ConsumedBatch.GetValue(w.Fight)==w.Batch;
    [ThreadStatic] private static Fight_PlayerTurn? enteringPlayerTurn;
    private static void ArmHolderPlayer(Fight_PlayerTurn __instance,out (HolderWindow?,Fight_PlayerTurn?) __state)
    {
        __state=(enteredHolder,enteringPlayerTurn);
        enteringPlayerTurn=__instance;
        enteredHolder=CareerScriptBridge.Current?.OpenHolderWindow(FightManager.Instance,__instance,FightPlayer.Instance?.Status as StatusManager,true);
    }
    private static void RestoreHolderPlayer((HolderWindow?,Fight_PlayerTurn?) __state)
        =>(enteredHolder,enteringPlayerTurn)=__state;
    private static void BindHolderTip(ref Action? __1)
    {
        if(enteringPlayerTurn is not {} turn||__1 is not Action expected)return;
        var w=enteredHolder;
        enteredHolder=null;
        enteringPlayerTurn=null;
        // 其它规则可能已包装提示回调。由当前 Init 确定原回合，不依赖委托的 Target。
        if(w!=null)__1=()=>{var old=runningHolder;runningHolder=w;try{expected();}finally{runningHolder=old;}};
        if(CareerScriptBridge.Current is {} host)__1=host.AwaitOpening(turn,__1);
    }
    private void WitnessRemoteHolder(ScopeRef scope,StatusManager actor)
    {
        var f=FightManager.Instance;
        if(f!=null&&OpenHolderWindow(f,NativeTurn.GetValue(f) as FightUnit,actor,true) is HolderWindow w&&w.Scope.Equals(scope))
            CaptureHolderRound(w,true,true);
    }
    private string HolderBuffSource(string id,StatusManager body)
    {
        string data=HealingBonusSource(id,body);if(data.Length==0||RoundStatusPublication==null)return "";
        var actual=body.GetBuff(id)?.buffConfig;
        if(actual!=null)
        {
            var cached=GameConfigManager.Instance.DataConfigCache[id];var compiled=cached.scriptExecutor?.ScriptDict;
            var script=actual.dataConfig?.scriptExecutor?.ScriptDict;
            if(compiled==null||script==null||script.Count!=compiled.Count||compiled.Any(p=>!script.TryGetValue(p.Key,out var handler)||!Equals(p.Value,handler)))return "";
        }
        return RankHash(data,RoundStatusPublication(id));
    }
    private string GlobalHolderSource(string id)
    {
        string data=HealingBonusSource(id);
        return data.Length==0||RoundStatusPublication==null?"":RankHash(data,RoundStatusPublication(id));
    }
    private IEnumerable<StatusManager> OriginalOpponents(StatusManager actor)
    {
        var reader=actor.MirrorSc;var old=reader.Object.ToArray();var status=reader.status;var target=reader.Target;var source=reader.Self;
        try
        {
            reader.Self=actor;reader.status=null;
            return reader.SetStatus("AllTarget").OfType<StatusManager>().Where(b=>!ReferenceEquals(actor,b)&&
                (actor.fatherObject is Enemy||ConvertedOpponent?.Invoke(b)!=true)).Distinct().ToArray();
        }
        finally{reader.Object.Clear();reader.Object.AddRange(old);reader.status=status;reader.Target=target;reader.Self=source;}
    }
    private HolderFrame? CaptureHolderRound(HolderWindow w,bool authoritative,bool scheduled)
    {
        try
        {
            if(!HolderWindowLive(w))return null;
            int birth=OriginalBodyBirth(w.Scope,w.Actor);var actor=w.Actor.InstanceId;var owner=FieldOwner(w.Actor);
            if(birth<=0||owner==null)return null;
            int marker=1;
            if(w.Player)
            {
                var entries=holderPersonalEpochs.GetOrCreateValue(w.Turn);
                if(!entries.TryGetValue(actor,out marker))
                {var key=(w.Scope,actor,birth,w.Batch);holderPersonalSequence.TryGetValue(key,out int previous);entries.Add(actor,marker=previous+1);holderPersonalSequence[key]=marker;}
            }
            string id=RankHash("holder-round-v1",w.Player?"player":"unit",actor,birth,w.Batch,marker);
            if(holderFrames.TryGetValue((w.Scope,id),out var existing))
            {
                if(authoritative)existing.Authority=true;
                if(scheduled&&!existing.Scheduled){existing.Window=w;existing.Scheduled=true;RetirePrevious(existing);}
                return existing;
            }
            var frame=new HolderFrame{Window=w,Id=id,Owner=owner,Birth=birth,Authority=authoritative,Scheduled=scheduled};
            holderFrames.Add((w.Scope,id),frame);
            if(scheduled)RetirePrevious(frame);
            foreach(var rule in holderRules.Values)frame.Rules[rule.Signature]=rule;
            foreach(var body in OriginalOpponents(w.Actor))
            {
                if(!Living(w.Fight,body)||FieldOwner(body) is not string subject)continue;
                int targetBirth=OriginalBodyBirth(w.Scope,body);if(targetBirth<1)continue;
                frame.Targets[body.InstanceId]=new OriginalOpponent{Body=body,Birth=targetBirth,Owner=subject};
            }
            foreach(var pair in frame.Rules)
            {
                var spec=pair.Value.Spec;
                try
                {
                    var terms=(Required:GlobalHolderSource(spec.RequiredStatus),Input:GlobalHolderSource(spec.ReadStatus),Output:GlobalHolderSource(spec.GrantedStatus));
                    if(terms.Required.Length==0||terms.Input.Length==0||terms.Output.Length==0)continue;
                    frame.Terms[pair.Key]=terms;
                }
                catch(Exception error){RankWarn(w.Scope,"holder rule "+spec.Id+" "+error.GetType().Name);}
            }
            return frame;
        }
        catch(Exception error){RankWarn(w.Scope,"holder-round "+error.GetType().Name);return null;}
    }
    private void RetirePrevious(HolderFrame frame)
    {
        foreach(var prior in holderFrames.Values.Where(x=>!ReferenceEquals(x,frame)&&x.Scheduled&&x.Window.Scope.Equals(frame.Window.Scope)&&
            (!frame.Window.Player&&!x.Window.Player||ReferenceEquals(x.Window.Actor,frame.Window.Actor))))prior.Retired=true;
    }
}
