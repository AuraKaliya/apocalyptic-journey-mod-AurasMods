using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Rewards;

internal sealed partial class CheckedCardRewardService
{
    private readonly Dictionary<string,PersonalCheckedReward> unsavedWins=new(StringComparer.Ordinal);
    private static string SaveRandom(UnityEngine.Random.State state)=>new JArray(
        Enumerable.Range(0,4).Select(i=>(int)AccessTools.Field(typeof(UnityEngine.Random.State),"s"+i).GetValue(state)!)).ToString(Formatting.None);
    private static UnityEngine.Random.State RestoreRandom(string original)
    {
        var state=JArray.Parse(original);
        if(state.Count!=4||state.Any(x=>x.Type!=JTokenType.Integer))throw new InvalidDataException("原生抽奖状态损坏。");
        object restored=default(UnityEngine.Random.State);
        for(int i=0;i<4;i++)AccessTools.Field(typeof(UnityEngine.Random.State),"s"+i).SetValue(restored,(int)state[i]!);
        return (UnityEngine.Random.State)restored;
    }
    private static string SampleId(string hostId,string growthSave,string member,string battle,string rule)=>
        CheckedRewardOrder.Hash("native-win-prize-sample",hostId,growthSave,member,battle,rule);
    internal void FreezeVictoryPrize(string localBattle,string growthSave,string hostId,string member,string profile,FamiliarVictoryBlessingRule rule,string signature,bool selected)
    {
        var role=RoleTable.Instance;
        string save=saveIdentity();
        if(!CheckedRewardOrder.Digest(save)||!CheckedRewardOrder.Digest(growthSave)||role?.Id!=member||member!=host.LocalPlayer.Id||
            CurrentHost!=hostId||FightManager.Instance?.IsFake!=false||FightManager.Instance.fightType!=FightType.Win)return;
        string sample=SampleId(hostId,growthSave,member,localBattle,signature);
        string path=CheckedRewardJournal.PathFor(root,member,save,sample);
        using var held=CheckedRewardJournal.Lock(path);
        if(CheckedRewardJournal.Read(path,sample,member,save)!=null||unsavedWins.ContainsKey(sample))return;
        var draw=new CheckedRewardDraw();
        bool consumed=role.SpecialVarMap.TryGetValue(rule.ConsumedField,out var field)&&field==rule.ConsumedValue;
        var rows=Array.Empty<Dictionary<string,string>>();
        if(!consumed)
        {
            var game=Singleton<GameConfigManager>.Instance;
            var included=game.CardPackCheck(game.GetTable(DataType.Bless).Getlines()).Where(row=>
                int.TryParse(row.GetValueOrDefault("Rarity"),out var rarity)&&rarity==rule.Rarity&&
                row.TryGetValue("Id",out var id)&&VisibleBlessing(id,rule.Excluded)).
                GroupBy(row=>row["Id"],StringComparer.Ordinal).Select(g=>g.First()).ToArray();
            var owned=new HashSet<string>(role.blessingConfigs.Select(r=>r.data["Id"]),StringComparer.Ordinal);
            var fresh=included.Where(r=>!owned.Contains(r["Id"])).ToArray();rows=fresh.Length>0?fresh:included;
        }
        draw.Count=rows.Length;draw.Roll=consumed?-1:rows.Length==0?0:-2;
        draw.Pool=CheckedRewardOrder.Hash(signature,consumed,rows.Select(r=>r["Id"]).ToArray());
        var p=new PersonalCheckedReward{Id=sample,Save=save,Host=hostId,Actor=member,Physical=localBattle,Play=growthSave,Rule=signature,
            Profile=profile,Step=1,Draw=draw,State="VictorySample",VictoryPool=rows.Select(row=>new[]{row["Id"],RowSignature(row),publishedSource(DataType.Bless,row["Id"])}).ToArray()};
        p.Resolved=p.Outcome();
        unsavedWins[p.Id]=p;CheckedRewardJournal.Save(root,p);unsavedWins.Remove(p.Id);
        if(selected&&draw.Roll==-2)SelectNativeVictoryPrize(p);
        Diag.For(log, "familiar.victory-sample")?.Write(
            ("player", member), ("original", sample), ("count", rows.Length),
            ("consumed", consumed), ("physical", draw.Asset));
    }
    private void SelectNativeVictoryPrize(PersonalCheckedReward source)
    {
        var d=source.Draw!;var candidates=source.VictoryPool;
        if(d.Roll!=-2||candidates==null||candidates.Length!=d.Count||candidates.Any(c=>c.Length!=3||!Name(c[0])||
            !CheckedRewardOrder.Digest(c[1])||!CheckedRewardOrder.Digest(c[2]))||
            d.Pool!=CheckedRewardOrder.Hash(source.Rule,false,candidates.Select(x=>x[0]).ToArray()))throw new InvalidDataException("胜利的原生候选表或顺序已失配。");
        bool replay=source.VictoryRandom!=null;
        var currentState=UnityEngine.Random.state;
        if(!replay)
        {
            source.VictoryRandom=SaveRandom(currentState);
            if(!RestoreRandom(source.VictoryRandom).Equals(currentState))
                throw new InvalidDataException("无法保留原生抽奖发生前的随机状态。");
            CheckedRewardJournal.Save(root,source);
        }
        int chosen;
        try
        {
            if(replay)UnityEngine.Random.state=RestoreRandom(source.VictoryRandom!);
            chosen=UnityEngine.Random.Range(0,candidates.Length);
        }
        finally{if(replay)UnityEngine.Random.state=currentState;}
        var original=candidates[chosen];d.Relic=original[0];d.Source=original[1];d.Release=original[2];d.Roll=1;
        d.Asset=SampleId(source.Host,source.Play,source.Actor,source.Physical,source.Rule).Substring(0,32);
        source.Resolved=source.Outcome();source.VictoryPool=null;CheckedRewardJournal.Save(root,source);
    }
    private static bool VisibleBlessing(string id,IReadOnlyList<string> excluded)=>
        Name(id)&&!id.StartsWith("*",StringComparison.Ordinal)&&!id.Contains("_*")&&!excluded.Contains(id,StringComparer.OrdinalIgnoreCase);
    private void FlushWinSamples()
    {
        foreach(var p in unsavedWins.Values.ToArray())
            try
            {
                var file=CheckedRewardJournal.PathFor(root,p.Actor,p.Save,p.Id);using var held=CheckedRewardJournal.Lock(file);
                var prior=CheckedRewardJournal.Read(file,p.Id,p.Actor,p.Save);
                if(prior!=null&&prior.Resolved!=p.Resolved)throw new InvalidDataException("同场胜利已有另一原物候选。");
                if(prior==null)CheckedRewardJournal.Save(root,p);unsavedWins.Remove(p.Id);
            }
            catch(Exception error){Issue(p.Id,error);}
    }
    internal void AdmitVictoryPrize(string growthSave,string encounter,string localBattle,string player,FamiliarVictoryBlessingRule rule,string signature)
    {
        var save=WalletNative.CurrentSave();
        if(!Authority||save==null||!CheckedRewardOrder.Digest(growthSave)||!CheckedRewardOrder.Digest(encounter)||!Name(localBattle)||!Name(player))
            throw new InvalidDataException("等待原冒险、原胜利和参战人。");
        var o=new CheckedRewardOrder{VictoryBlessing=true,Save=saveIdentity(),Host=host.LocalPlayer.Id,Actor=player,Play=encounter,Step=1,Card=rule.Plan,
            Rule=signature,Threshold=0,Rarity=rule.Rarity,Excluded=rule.Excluded.ToArray(),Original=growthSave,Physical=localBattle};
        o.Id=o.Key();
        if(save.GameVars.TryGetValue(o.Reservation,out var raw))
        {
            var old=Parse(o.Id,raw);if(!old.VictoryBlessing||old.Original!=growthSave||old.Physical!=localBattle||!Recorded(Disk(save),old))
                throw new InvalidDataException("胜利祝福的原生档案与原单不一致。");
            return;
        }
        Write(save,o);
    }
    private PersonalCheckedReward VictoryPersonal(CheckedRewardOrder o,string profile)
    {
        string key=SampleId(o.Host,o.Original,o.Actor,o.Physical,o.Rule);
        var source=CheckedRewardJournal.Read(CheckedRewardJournal.PathFor(root,o.Actor,o.Save,key),key,o.Actor,o.Save);
        if(source==null||source.Profile!=profile||source.Host!=o.Host||source.Physical!=o.Physical||source.Rule!=o.Rule||source.Play!=o.Original||
            source.State!="VictorySample"||source.Draw==null||source.Resolved!=source.Outcome())throw new InvalidDataException("等待本人在该场原胜利时留存的消耗标记、原候选与唯一实物。");
        if(source.Draw.Roll==-2)
        {
            using var held=CheckedRewardJournal.Lock(CheckedRewardJournal.PathFor(root,o.Actor,o.Save,key));
            source=CheckedRewardJournal.Read(CheckedRewardJournal.PathFor(root,o.Actor,o.Save,key),key,o.Actor,o.Save)??throw new InvalidDataException("胜利样本缺失。");
            if(source.Draw?.Roll==-2)SelectNativeVictoryPrize(source);
        }
        var p=new PersonalCheckedReward{Id=o.Id,Save=o.Save,Host=o.Host,Actor=o.Actor,Profile=profile,Physical=o.Physical,Rule=o.Rule,
            Step=o.Step,Play=o.Play,State="Checked",Draw=source.Draw};p.Resolved=p.Outcome();CheckedRewardJournal.Save(root,p);return p;
    }
    private Result<Unit> ApproveVictoryPrize(SaveInfo save,CheckedRewardOrder o,Report report,bool apply)
    {
        var d=report.Draw;
        if(d==null||report.Profile!=o.Actor||report.Physical!=o.Physical||d.Count<0||d.Count>100000||!CheckedRewardOrder.Digest(d.Pool)||
            (d.Relic==""?(d.Roll is not (-1 or 0)||d.Count!=0||d.Asset!=""||d.Source!=""||d.Release!=""):
            d.Roll!=1||d.Count<1||!VisibleBlessing(d.Relic,o.Excluded)||!Guid.TryParseExact(d.Asset,"N",out _)))
            return Fail<Unit>(CoreErrorCode.Conflict,"原胜利的玩家、物理战斗或祝福快照不一致。");
        var fact=CheckedRewardOrder.Hash("native-prize-die",o.Save,o.Host,o.Actor,o.Play,o.Rule,o.Physical,o.Step,report.Profile,d.Signature());
        if(fact!=report.Outcome)return Fail<Unit>(CoreErrorCode.Conflict,"本人的原胜利样本身份不同。");
        if(o.Draw!=null)return o.Draw.Signature()==d.Signature()&&fact==o.OwnerProof?Ok():Fail<Unit>(CoreErrorCode.Conflict,"同场胜利已有另一份祝福结果。");
        if(d.Relic!="")
        {
            var row=Singleton<GameConfigManager>.Instance.GetTable(DataType.Bless).GetOneById(d.Relic);
            if(row==null||!int.TryParse(row.GetValueOrDefault("Rarity"),out int rarity)||rarity!=o.Rarity||
                RowSignature(row)!=d.Source||publishedSource(DataType.Bless,d.Relic)!=d.Release||
                NativePrizeAsset.Locate(Role(Disk(save),o.Actor),DataType.Bless,d.Asset,d.Relic)!=null)
                return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"原祝福来源或原实物编号不符。");
        }
        if(apply){o.Draw=d;o.OwnerProof=fact;o.Profile=report.Profile;o.State=d.Relic==""?"Expired":"RelicAuthorized";
            o.Detail=d.Roll<0?"OriginalConditionConsumed":d.Count==0?"EmptyPool":"";Write(save,o);}
        return Ok();
    }
    private static IEnumerable<DataConfig> AssetItems(CheckedRewardOrder o,RoleTable role)=>
        o.VictoryBlessing?role.blessingConfigs:role.relicList.Concat(role.WithoutArmedRelicList);

    private sealed class BlessGrant
    {
        internal RoleTable Role=null!;
        internal DataConfig Item=null!;
        internal IScriptExecutor Executor=null!;
        internal PersonalCheckedReward Order=null!;
        internal string Marker="";
        internal bool Entered;
    }
    [ThreadStatic] private static BlessGrant? activeBless;
    private static void OpeningBlessScript(ScriptExecutor __instance,string __0,out BlessGrant? __state)
    {
        __state=null;var grant=activeBless;
        if(grant==null||grant.Entered||__0!="OwnScript"||!ReferenceEquals(__instance,grant.Executor)||!ReferenceEquals(grant.Role,RoleTable.Instance)||
            !grant.Role.blessingConfigs.Any(x=>ReferenceEquals(x,grant.Item)))return;
        grant.Entered=true;__state=grant;
    }
    private static void FinishedBlessScript(BlessGrant? __state)
    {
        if(__state==null||current==null||!ReferenceEquals(__state,activeBless)||!ReferenceEquals(__state.Role,RoleTable.Instance))return;
        __state.Order.Detail=__state.Marker;
        CheckedRewardJournal.Save(current.root,__state.Order);
        __state.Role.SpecialVarMap["Aura.CheckedPrize.Own/"+__state.Order.Id]=__state.Marker;
    }
    private void GrantOriginalBlessing(CheckedRewardOrder o,PersonalCheckedReward p,RoleTable role,DataConfig actual)
    {
        var old=activeBless;
        try{activeBless=new BlessGrant{Role=role,Item=actual,Executor=actual.scriptExecutor,Order=p,Marker=o.Stamp()};role.blessingConfigs.Add(actual);}
        finally{activeBless=old;}
    }
    private static bool ConfirmedAsset(CheckedRewardOrder o,RoleTable role)=>o.VictoryBlessing?
        role.SpecialVarMap.TryGetValue("Aura.CheckedPrize.Own/"+o.Id,out var b)&&b==o.Stamp():OriginalObtained(role,o.Draw!);
    private static bool SavedAsset(CheckedRewardOrder o,JToken role)=>o.VictoryBlessing?
        (string?)role["SpecialVarMap"]?["Aura.CheckedPrize.Own/"+o.Id]==o.Stamp():
        (bool?)role["relicOwnSc"]?[o.Draw!.Asset]==true&&role["relicGets"]?[o.Draw!.Relic]!=null;
}
