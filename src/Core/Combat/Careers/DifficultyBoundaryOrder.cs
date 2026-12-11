using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private const string ShockPrefix="Aura.Core.Difficulty.Boundary/1/";
    private const string ShockAsset="Aura.Core.Difficulty.BoundaryAsset/1/";
    private sealed class BoundaryItem
    {
        public string Id="",Definition="",Source="",BeforeTag="",State="Pending";
    }
    private sealed class BoundaryOrder
    {
        public string Save="",Host="",Key="",Provider="",Rule="",Signature="",Encounter="",OriginalTag="",Stage="Rolling";
        public int Boundary,Choice=-1,Percent;
        public bool Ended;
        public BoundaryItem[] Items=Array.Empty<BoundaryItem>();
        internal string Identity()=>RankHash(Save,Host,Provider,Rule,Boundary.ToString(CultureInfo.InvariantCulture));
        internal string Receipt(BoundaryItem item)=>RankHash(Key,Signature,item.Id,item.Definition,item.Source,Choice.ToString(CultureInfo.InvariantCulture));
    }
    private sealed class OriginalBoundary
    {
        internal FightManager Fight=null!;internal object Epoch=null!;
        internal string Anchor="";
        internal ScopeRef? Scope;
        internal Dictionary<string,BoundaryOrder> Orders=new(StringComparer.Ordinal);
        internal HashSet<string> Visited=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<FightManager,OriginalBoundary> boundaryEncounters=new();
    private readonly Dictionary<string,string> boundaryIssues=new(StringComparer.Ordinal);
    private readonly Dictionary<string,BoundaryOrder> unsignedBoundaryResults=new(StringComparer.Ordinal);
    private DateTime nextBoundary;
    private static string BoundaryAnchor(SaveInfo save,FightManager fight)
    {
        var node=save.mapTree?.currentNode;string progress="";
        if(save.GameVars.TryGetValue("Aura.Core.Mode.Expedition",out var json))
        {var floor=JObject.Parse(json);progress=RankHash((string?)floor["Run"]??"",(string?)floor["Floor"]??"",(string?)floor["Visited"]?["Position"]??"");}
        return RankHash(RecordAdventureId(save),fight.level,save.modeType,save.Level.ToString(CultureInfo.InvariantCulture),
            node?.depth.ToString(CultureInfo.InvariantCulture)??"",node?.data?.TryGetValue("Id",out var native)==true?native:"",progress);
    }
    private static bool BoundaryLive(FightManager f)=>f!=null&&ReferenceEquals(f,FightManager.Instance)&&!f.IsFake&&f.isServer&&!FightUI.IsReset&&
        f.TempVarsMap!=null&&f.fightType!=FightType.Win&&f.fightType!=FightType.Loss&&f.fightType!=FightType.Escape;
    private void BoundaryIssue(string key,Exception error)
    {
        string message=error.GetBaseException().Message;
        if(boundaryIssues.TryGetValue(key,out var old)&&old==message)return;
        boundaryIssues[key]=message;Diag.For(log, "difficulty.boundary-unavailable")?.Write(("operation", key), ("reason", message));
    }
    private static string[] BoundaryTags(DataConfig card)=>ExpeditionGrant.Tags(card);
    private static bool HasBoundaryTag(DataConfig card,string tag)=>BoundaryTags(card).Contains(tag,StringComparer.Ordinal)||
        card.data.TryGetValue("Tag",out string original)&&original.Split(new[]{'|',',','，',' ',';','；'},StringSplitOptions.RemoveEmptyEntries).Contains(tag,StringComparer.Ordinal);
    private static string BoundarySourceId(DataConfig data)=>RankHash(data.Type.ToString(),data.data["Id"],HardRowSignature(data.data));
    private static BoundaryItem BoundaryOriginal(DataConfig data)=>new(){Id=data.InstanceID,Definition=data.data["Id"],Source=BoundarySourceId(data),BeforeTag=string.Join("|",BoundaryTags(data))};

    private void ObserveBoundaryEnemy(FightManager fight,Enemy enemy,StatusManager body)
    {
        if(!BoundaryLive(fight)||WalletNative.CurrentSave() is not SaveInfo save||RoleTable.Instance is not RoleTable player||player.Id!=scopes.LocalPlayer.Id||!player.IsStarted)return;
        if(!boundaryEncounters.TryGetValue(fight,out var scene)||!ReferenceEquals(scene.Epoch,fight.TempVarsMap))
        {
            boundaryEncounters.Clear();scene=new OriginalBoundary{Fight=fight,Epoch=fight.TempVarsMap,Anchor=BoundaryAnchor(save,fight),Scope=cards.Current};boundaryEncounters.Add(fight,scene);
        }
        var choices=AuthorityDifficulties();if(choices==null)return;
        foreach(var source in boundaries.Values.OrderBy(x=>x.Provider,StringComparer.Ordinal).ThenBy(x=>x.Spec.LocalId,StringComparer.Ordinal).ToArray())
        {
            try
            {
                var rule=source.Spec;string sourceKey=source.Provider+"/"+rule.LocalId;
                if(!choices.TryGetValue(rule.NativeDifficulty,out int copies)||copies<1)continue;
                var native=GameConfigManager.Instance?.GetOne(DataType.Hard,rule.NativeDifficulty);
                if(native==null||!native.TryGetValue("MaxCount",out var raw)||!int.TryParse(raw,out int max)||copies>max)continue;
                int level=MapManager.Instance?.Level??0;
                if(level>0&&level%rule.EveryLevels==0&&!scene.Visited.Contains(sourceKey))
                {
                    int step=level/rule.EveryLevels;
                    var legacy=rule.LegacyCompleted!=null&&save.GameVars.TryGetValue(rule.LegacyCompleted,out var old)&&
                        old.Split(new[]{',','|',';',' '},StringSplitOptions.RemoveEmptyEntries).Contains(step.ToString(CultureInfo.InvariantCulture));
                    if(!legacy)
                    {
                        var o=OpenBoundary(scene,save,source,player,step);
                        if(o!=null)scene.Orders[sourceKey]=o;
                    }
                    scene.Visited.Add(sourceKey);
                }
                int stacks=rule.LegacyCombatStacks!=null&&fight.TempVarsMap.TryGetValue(rule.LegacyCombatStacks,out int prior)?Math.Max(0,prior):0;
                if(stacks>0)ApplyBoundaryHealth(scene,sourceKey+"/legacy",rule.EnemyHealthPercent,stacks,enemy,body);
            }
            catch(Exception error){BoundaryIssue(source.Provider+"/"+source.Spec.LocalId,error);}
        }
        foreach(var pair in scene.Orders.Where(k=>k.Value.Choice==1&&!k.Value.Ended&&k.Value.Encounter==scene.Anchor&&k.Value.Stage=="Complete"))
            ApplyBoundaryHealth(scene,pair.Key,pair.Value.Percent,1,enemy,body);
    }
    private static BoundaryOrder? CurrentBoundary(SaveInfo save,string key,string owner)
    {
        string name=ShockPrefix+key;
        string? persisted=(string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[name];save.GameVars.TryGetValue(name,out string message);
        if(persisted!=message)throw new IOException("原边界冒险作业与当前读取的存档不一致。");
        if(persisted==null)return null;
        var o=JsonConvert.DeserializeObject<BoundaryOrder>(persisted);
        if(o==null||o.Key!=key||o.Identity()!=key||o.Host!=owner||o.Save!=RecordAdventureId(save)||o.Choice< -1||o.Choice>2||
            o.Items==null||o.Items.Length>32||o.Items.Any(x=>string.IsNullOrEmpty(x.Id)||string.IsNullOrEmpty(x.Definition)||!WalletNative.Digest(x.Source))||
            o.Items.Select(x=>x.Id).Distinct(StringComparer.Ordinal).Count()!=o.Items.Length)throw new IOException("原关口、持有人或实物清单不符。");
        return o;
    }
    private static void WriteBoundary(SaveInfo save,BoundaryOrder order)
    {
        string key=ShockPrefix+order.Key,raw=JsonConvert.SerializeObject(order);
        bool had=save.GameVars.TryGetValue(key,out var old);
        try
        {
            save.GameVars[key]=raw;NativeAdventureSave.Write(save);
            if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[key]!=raw)throw new IOException("原关口尚未写入冒险存档。");
        }
        catch
        {
            try{if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[key]!=raw){if(had)save.GameVars[key]=old!;else save.GameVars.Remove(key);}}
            catch(IOException){ }
            throw;
        }
    }
    private BoundaryOrder? OpenBoundary(OriginalBoundary scene,SaveInfo save,BoundarySource source,RoleTable role,int level)
    {
        var rule=source.Spec;
        var o=new BoundaryOrder{Save=RecordAdventureId(save),Host=role.Id,Rule=rule.LocalId,Provider=source.Provider,Signature=source.Digest,
            Boundary=level,Percent=rule.EnemyHealthPercent,OriginalTag=rule.CardTag,Encounter=scene.Anchor};o.Key=o.Identity();
        var original=CurrentBoundary(save,o.Key,role.Id);
        if(original!=null)
        {
            RestoreBoundaryEnd(save,original);
            if(original.Stage=="Rolling")
            {
                if(unsignedBoundaryResults.TryGetValue(o.Key,out var signed))
                {WriteBoundary(save,signed);unsignedBoundaryResults.Remove(o.Key);original=signed;}
                else
                {
                    BoundaryIssue(o.Key,new IOException("原随机动作已受理，尚无所选分支的回执。本关口不重新抽取。"));
                    Witch.UI.UIManager.Instance?.ShowTip("本次关口抽取缺少原结果，次数已消耗。");return original;
                }
            }
            SettleBoundary(save,role,original);return original;
        }
        var dice=MapManager.Instance?.NowDice;
        if(dice==null||TempDataManager.seeds==null||TempDataManager.seeds.Length==0)throw new IOException("当前地图的原生骰子尚未可读。");
        WriteBoundary(save,o);
        int Pick(int count)=>count<=1?0:(int)(Math.Abs((long)dice.Roll().Value)%count);
        o.Choice=Pick(3);
        if(o.Choice!=1)
        {
            var candidates=(o.Choice==0?role.cardList.Where(c=>!HasBoundaryTag(c,rule.CardTag)):role.relicList.AsEnumerable()).ToList();
            var selected=new List<BoundaryItem>();int wanted=o.Choice==0?rule.Cards:1;
            while(selected.Count<wanted&&candidates.Count>0)
            {int index=Pick(candidates.Count);selected.Add(BoundaryOriginal(candidates[index]));candidates.RemoveAt(index);}
            if(selected.Any(x=>string.IsNullOrEmpty(x.Id))||selected.Select(i=>i.Id).Distinct(StringComparer.Ordinal).Count()!=selected.Count)
                throw new IOException("原随机池含缺失或重复实物编号，本次已消耗。");
            o.Items=selected.ToArray();
        }
        o.Stage="Frozen";unsignedBoundaryResults[o.Key]=o;WriteBoundary(save,o);unsignedBoundaryResults.Remove(o.Key);SettleBoundary(save,role,o);
        return o;
    }
    private void TickBoundary()
    {
        if(!IsFieldAuthority||DateTime.UtcNow<nextBoundary||WalletNative.CurrentSave() is not SaveInfo save||RoleTable.Instance is not RoleTable role||role.Id!=scopes.LocalPlayer.Id)return;
        nextBoundary=DateTime.UtcNow.AddSeconds(1);
        foreach(var entry in save.GameVars.Where(e=>e.Key.StartsWith(ShockPrefix,StringComparison.Ordinal)).ToArray())
        {
            try
            {
                var staged=JsonConvert.DeserializeObject<BoundaryOrder>(entry.Value);if(staged==null||staged.Stage=="Rolling")continue;
                if(staged.Stage=="Complete")
                {if(staged.Choice==1&&!staged.Ended&&pendingBoundaryEnds.Contains(staged.Key))RestoreBoundaryEnd(save,staged);continue;}
                var order=CurrentBoundary(save,entry.Key.Substring(ShockPrefix.Length),role.Id);if(order!=null)SettleBoundary(save,role,order);
            }
            catch(Exception e){BoundaryIssue(entry.Key,e);}
        }
        foreach(var s in boundaryEncounters.Values.ToArray())
            if(!BoundaryLive(s.Fight)||!ReferenceEquals(s.Fight.TempVarsMap,s.Epoch))boundaryEncounters.Remove(s.Fight);
    }
}
