using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Rewards;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class BoxRule
    {
        internal FamiliarVictoryBlessingRule Spec=null!;
        internal string Signature="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private sealed class BoxTerms
    {
        public FamiliarVictoryBlessingRule Rule=null!;
        public string Signature="";
        public string[] Traits=Array.Empty<string>();
    }
    private CheckedCardRewardService? originalPrizes;
    private readonly Dictionary<(string Plan,string Kind),BoxRule> victoryBlessingRules=new();
    private readonly Dictionary<ScopeRef,BoxRule[]> boxSources=new();
    internal void ConfigureVictoryPrizes(CheckedCardRewardService service)=>originalPrizes=service;

    private void OpenBoxRules(ScopeChange change)
    {
        if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle&&change.Source=="Fight_Start.Init"&&
            FightManager.Instance?.IsFake==false)boxSources.TryAdd(change.Scope,victoryBlessingRules.Values.ToArray());
    }
    private void ReleaseBoxRules(ScopeRef scope)=>boxSources.Remove(scope);
    private BoxTerms[]? TermsForBox(string plan,TrainingCatalog catalog)
    {
        var result=victoryBlessingRules.Values.Where(r=>r.Spec.Plan==plan).OrderBy(r=>r.Spec.EffectKind,StringComparer.Ordinal)
            .Select(r=>new BoxTerms{Rule=r.Spec,Signature=r.Signature,Traits=catalog.Traits.Values.Where(t=>t.Effects.Any(
                e=>(string?)e["kind"]==r.Spec.EffectKind)).Select(t=>t.Id).OrderBy(x=>x,StringComparer.Ordinal).ToArray()}).Where(t=>t.Traits.Length>0).ToArray();
        return result.Length==0?null:result;
    }
    private void SampleWinPrizes(ScopeRef scope,string save,string originalHost,string member)
    {
        if(originalPrizes==null||OwnProfile is not string profile||!boxSources.TryGetValue(scope,out var sources))return;
        foreach(var source in sources)
            try
            {
                var declared=source.Holders.FirstOrDefault(h=>h.IsActive);
                var local=declared==null?null:new TrainingApi(this,declared).GetRunEffects(scope,source.Spec.Plan);
                bool? selected=local?.IsSuccess==true?local.Value.Any(v=>v.Kind==source.Spec.EffectKind):null;
                if(selected!=false)originalPrizes.FreezeVictoryPrize(scope.InstanceId,save,originalHost,member,profile,source.Spec,source.Signature,selected==true);
            }
            catch(Exception e){TrainingProblem("胜利时的原候选不可核实 "+e.GetBaseException().Message);}
    }
    private void AdmitWinPrizes(WalletNativeFile disk,VictoryTerms terms,VictoryPlan plan,string encounter,string player)
    {
        if(plan.Blessings==null||originalPrizes==null)return;
        var load=OriginalVictoryLoadout(disk,terms,plan);
        var selected=new HashSet<string>(load.Growth.Append(load.Final),StringComparer.Ordinal);
        var archive=JObject.Parse(WalletNative.Marker(disk.Data["GameVars"],"Aura.Core.CompanionGrowth.Encounter/"+encounter)!);
        foreach(var source in plan.Blessings.Where(s=>s.Traits.Any(selected.Contains)))
        {
            if(source.Rule==null||source.Rule.Plan!=plan.Catalog||source.Signature!=BoxSignature(source.Rule))throw new InvalidDataException("原胜利祝福的发布声明不同。");
            if((string?)archive["FamiliarPrizeEntries"]?[player] is not string physical)throw new InvalidDataException("等待原玩家在本场战斗的本人席位。");
            originalPrizes.AdmitVictoryPrize((string)archive["Save"]!,encounter,physical,player,source.Rule,source.Signature);
        }
    }
    private static string BoxSignature(FamiliarVictoryBlessingRule r)=>FamiliarTrainingStore.Key("victory.blessing",r.Plan,r.EffectKind,r.Version,
        r.ConsumedField,r.ConsumedValue,r.Rarity,r.Excluded.Select(s=>s.ToUpperInvariant()).ToArray());
    private Result<Revision> RegisterBox(SessionAccess owner,FamiliarVictoryBlessingRule spec,Revision? expected)
    {
        var permitted=owner.CheckContentControl();if(!permitted.IsSuccess)return Result<Revision>.Failure(permitted.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||!Key(spec.Version)||
            !Key(spec.ConsumedField)||!Key(spec.ConsumedValue)||spec.Rarity is <1 or >4||spec.Excluded.Count>256||spec.Excluded.Any(x=>!Key(x)))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"胜利祝福的声明无效。");
        var key=(spec.Plan,spec.EffectKind);victoryBlessingRules.TryGetValue(key,out var old);var signature=BoxSignature(spec);
        if(expected.HasValue&&(old==null||old.Revision!=expected.Value.Value))return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"该来源已更新。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有原声明。");
        if(!expected.HasValue&&old!=null&&old.Signature!=signature)return TrainingFail<Revision>(CoreErrorCode.Conflict,"该胜利祝福已有不同的声明。");
        var rule=old?.Signature==signature?old:new BoxRule{Spec=spec,Signature=signature,Revision=++victoryRevision};
        if(old!=null&&rule!=old)rule.Holders.UnionWith(old.Holders);
        victoryBlessingRules[key]=rule;if(rule.Holders.Add(owner))owner.OnClose(()=>DropBox(key,owner));
        return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void DropBox((string,string) key,SessionAccess owner)
    {if(victoryBlessingRules.TryGetValue(key,out var r)&&r.Holders.Remove(owner)&&r.Holders.Count==0)victoryBlessingRules.Remove(key);}
    private sealed partial class TrainingApi:IFamiliarVictoryBlessingApi
    {
        public Result<Revision> RegisterVictoryBlessing(FamiliarVictoryBlessingRule rule,Revision? expected=null)=>service.RegisterBox(owner,rule,expected);
        public Result<Unit> WithdrawVictoryBlessing(string plan,string kind,Revision expected)
        {
            var permitted=owner.CheckControl();if(!permitted.IsSuccess)return permitted;
            if(!service.victoryBlessingRules.TryGetValue((plan,kind),out var r)||!r.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块未持有原声明。");
            if(r.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原声明已经更新。");
            service.DropBox((plan,kind),owner);return Trained();
        }
    }
}
