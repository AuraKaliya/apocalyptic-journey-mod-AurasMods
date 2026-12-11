using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class RosterSource
    {
        internal readonly Dictionary<SessionAccess,CompanionRosterBootstrap> Holders=new();
        internal SessionAccess Owner=>Holders.Keys.OrderBy(a=>a.Module.Value,StringComparer.Ordinal).First();
        internal CompanionRosterBootstrap Declaration=>Holders[Owner];
        internal string? CompleteFor,Diagnostic;
        internal DateTime NextCancellationCheck;
        internal RosterSource(SessionAccess owner,CompanionRosterBootstrap declaration){Holders.Add(owner,declaration);}
    }
    // The native ModId includes the author. The verified package directory identifies the provider in both registries.
    internal Func<string, string?>? RosterPackageRoot;
    private readonly Dictionary<string,RosterSource> initialRosters=new(StringComparer.Ordinal);
    internal ICompanionRosterBootstrapApi BindRosterBootstrap(SessionAccess actor)=>new DevelopmentApi(this,actor);

    private sealed partial class DevelopmentApi:ICompanionRosterBootstrapApi
    {
        public Result<Unit> GetStatus(string collection)
        {
            var read=actor.CheckRead(actor.Runtime);if(!read.IsSuccess)return read;
            if(!world.initialRosters.ContainsKey(collection))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"该收藏未登记初始发放。");
            return world.PrepareInitialRoster(collection);
        }
        public Result<Unit> Register(CompanionRosterBootstrap r)
        {
            var control=actor.CheckControl();if(!control.IsSuccess)return control;
            bool Segment(string value)=>Named(value,100)&&value.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_');
            if(r==null||!Named(r.Collection)||!r.Collection.StartsWith(actor.Provider.Value+"/",StringComparison.Ordinal)||
                !Named(r.Deployment)||r.Version<1||r.ProfileCount is <1 or >512||!Named(r.AdapterId,100)||!Segment(r.ConfigurationKey)||!Segment(r.LegacyDirectory)||
                r.CheckProfile==null||r.DecodeLegacy==null||!world.Rule(r.Collection,r.Deployment,CompanionRuleKind.Deployment).IsSuccess)
                return Fail<Unit>(CoreErrorCode.InvalidInput,"初始名单需要所属收藏、出战规则、版本、配置和个人旧档定义。");
            if(world.initialRosters.TryGetValue(r.Collection,out var source))
            {
                var prior=source.Declaration;
                if(source.Owner.Provider.Value!=actor.Provider.Value||prior.Deployment!=r.Deployment||
                    prior.Version!=r.Version||prior.ProfileCount!=r.ProfileCount||prior.ConfigurationKey!=r.ConfigurationKey||prior.LegacyDirectory!=r.LegacyDirectory||
                    prior.EquipmentCatalog!=r.EquipmentCatalog||prior.LegacyDebitField!=r.LegacyDebitField||prior.AdapterId!=r.AdapterId)
                    return Fail<Unit>(CoreErrorCode.Conflict,"同一收藏已有不同的初始名单。");
                if(source.Holders.ContainsKey(actor))return Ok();source.Holders.Add(actor,r);
            }
            else world.initialRosters.Add(r.Collection,source=new RosterSource(actor,r));
            actor.OnClose(()=>{source.Holders.Remove(actor);if(source.Holders.Count==0)world.initialRosters.Remove(r.Collection);});
            return Ok();
        }
    }
    internal void RefreshInitialRosters()
    {
        foreach(string collection in initialRosters.Keys.ToArray())PrepareInitialRoster(collection);
    }
    internal Result<Unit> PrepareInitialRoster(string collection)
    {
        if(!initialRosters.TryGetValue(collection,out var entry)||!scopes.ProfileReady)return Ok();
        string person=scopes.LocalPlayer.Id;if(entry.CompleteFor==person)return Ok();
        Result<Unit> result;
        try{result=OpenInitialRoster(entry,person);}
        catch(Exception ex){result=Fail<Unit>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        if(result.IsSuccess)entry.Diagnostic=null;
        else if(entry.Diagnostic!=person+result.Error.Message)
        {entry.Diagnostic=person+result.Error.Message;Diag.For(log, "companion.initial-roster-pending")?.Write(("collection", collection), ("player", person), ("reason", result.Error.Message));}
        return result;
    }
    private Result<Unit> OpenInitialRoster(RosterSource entry,string person)
    {
        var holder=entry.Owner;var r=entry.Holders[holder];var own=collections!.RosterFile(scopes.LocalPlayer);if(!own.IsSuccess)return Result<Unit>.Failure(own.Error);
        var marker=own.Value.ReadDevelopment(r.Collection,d=>Result<(long Revision,int Version,string Hash,JObject? Pending)>.Success(
            (d.Revision,(int?)d.Body["initialRoster"]?["version"]??0,(string?)d.Body["initialRoster"]?["legacy"]??"",d.Body["initialRoster"]?["pendingWish"] as JObject)));
        if(!marker.IsSuccess)return Result<Unit>.Failure(marker.Error);
        if(marker.Value.Pending!=null)return ReconcileLegacyDraw(own.Value,entry,r,holder.Provider.Value,person,marker.Value.Hash,marker.Value.Pending);
        if(marker.Value.Version>=r.Version){entry.CompleteFor=person;return Ok();}
        var manager=GameConfigManager.Instance;
        var modRoot = RosterPackageRoot?.Invoke(holder.Provider.Value);
        if(modRoot==null||manager==null||!manager.TryGetModOwnConfiguration(modRoot,out var config)||config?.ExtensionData==null||
            !config.ExtensionData.TryGetValue(r.ConfigurationKey,out var raw))
            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待提供者的原生 Configuration.json 与个人配置 "+r.ConfigurationKey);
        var value=raw as JValue;
        bool enabled=raw is bool flag?flag:value?.Type==JTokenType.Boolean?(bool)value:bool.TryParse(Convert.ToString(raw),out var read)?read:
            throw new InvalidDataException("初始名单配置无法作为布尔值读取。");
        RosterOrigin? originalRoster=null;RosterTransfer? old=null;string digest=marker.Value.Hash;
        if(digest=="")
        {
            originalRoster=FindRosterOrigin(entry,modRoot,person,manager.PlayerId);
            if(originalRoster!=null)
            {
                byte[] bytes=originalRoster.Bytes;
                string content=AtomicFileStore.ReadUtf8(bytes);
                JObject.Parse(content,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error});
                var decoded=r.DecodeLegacy(content,token=>OriginalDrawPaid(r,person,token));if(!decoded.IsSuccess)return Result<Unit>.Failure(decoded.Error);
                old=decoded.Value;digest=AtomicFileStore.Digest(bytes);
            }
        }
        if(!enabled&&old==null)return Ok();
        var rule=Rule(r.Collection,r.Deployment,CompanionRuleKind.Deployment);
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        var growth=rule.Value.Rule.Growth??throw new InvalidDataException("出战来源缺少成长档案。");
        bool grant=enabled&&Math.Max(old?.GrantVersion??0,marker.Value.Version)<r.Version;
        var seeds=new Dictionary<string,(JObject Form,JObject Birth)>(StringComparer.Ordinal);
        if(grant)
        {
            if(growth.Species.Count!=r.ProfileCount)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"初始成长档案数尚未齐全。");
            foreach(var spec in growth.Species.OrderBy(s=>s.Id,StringComparer.Ordinal))
            {
                var row=manager.GetOne(DataType.Enemy,spec.Definition);
                if(row==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待原敌数据 "+spec.Definition);
                string variant=spec.Variant=="*"?(row.TryGetValue("VariantId",out var v)&&!string.IsNullOrWhiteSpace(v)?v:spec.Definition):spec.Variant;
                var check=r.CheckProfile(spec.Definition,variant);if(!check.IsSuccess)return Result<Unit>.Failure(check.Error);
                var birth=check.Value;
                if(birth.NativeEnemyId!=spec.Definition||birth.Variant!=variant||!Named(birth.SpeciesId)||birth.InitialIntents.Count==0||
                    !Named(birth.InitialPassive)||!Named(birth.Element)||!Digest(birth.IntentSource.Sha256)||!Digest(birth.TrainingSource.Sha256)||!Digest(birth.ElementSource.Sha256))
                    return Fail<Unit>(CoreErrorCode.SourceUnavailable,"该物种的具体出生意图、被动或元素仍未就绪 "+spec.Id);
                string capture="initial/"+Invariant(r.Version)+"/"+spec.Id;
                var form=NativeCaptureTarget.ReadForm(new Dictionary<string,string>(row),spec.Definition,variant,capture);
                if(string.IsNullOrWhiteSpace((string?)form["animation"])||!CaptureCollectionFile.MatchesForm(form,spec.Definition,variant,capture))throw new InvalidDataException("原敌数据损坏 "+spec.Id);
                seeds.Add(capture,(form,new JObject{["species"]=birth.SpeciesId,["definition"]=birth.NativeEnemyId,["variant"]=birth.Variant,
                    ["actions"]=new JArray(birth.InitialIntents),["passive"]=birth.InitialPassive,["element"]=birth.Element,
                    ["intentSource"]=birth.IntentSource.ToString(),["trainingSource"]=birth.TrainingSource.ToString(),["elementSource"]=birth.ElementSource.ToString()}));
            }
        }
        string intent="profile-bootstrap/"+Invariant(r.Version)+"/"+(grant?"grant":"import")+"/"+digest;
        var result=own.Value.ChangeDevelopment(r.Collection,holder.Provider.Value,"Companions.RosterBootstrap",intent,"initial-roster",new JArray(digest,grant,r.Version),d=>
        {
            if(d.Revision!=marker.Value.Revision)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"个人收藏已变化，将从实值重读。");
            int before=d.Individuals.Count;
            if(old!=null)ApplyRosterTransfer(d,r,rule.Value,person,old);
            foreach(var seed in seeds)
            {
                string id=AddRosterMember(d,person,r.Collection,seed.Key,seed.Value.Form);
                d.Individuals[id]!["birth"]=seed.Value.Birth;
            }
            var reserves=((JObject)d.Body["attempts"]!).Properties().Count(p=>(string?)p.Value["state"]=="Reserved");
            if((long)d.Individuals.Count+reserves>collections.Capacity(r.Collection))throw new InvalidDataException("收藏已满，整批尚未发放。");
            if(originalRoster!=null){SealRosterOrigin(originalRoster);foreach(var alias in originalRoster.Aliases)SealRosterOrigin(alias);}
            d.Body["initialRoster"]=new JObject{["version"]=grant?r.Version:Math.Max(marker.Value.Version,old?.GrantVersion??0),["legacy"]=digest};
            if(old?.PreparedDraw is DeferredRosterDraw pending)
            {
                if(!Named(pending.Token)||r.EquipmentCatalog==null)throw new InvalidDataException("待核旧祈愿没有原操作或装备表。");
                var body=JObject.FromObject(pending);
                d.Body["initialRoster"]!["pendingWish"]=new JObject{["origin"]=digest,["catalog"]=r.EquipmentCatalog,
                    ["order"]=body,["hash"]=Hash(digest,person,body.ToString(Newtonsoft.Json.Formatting.None)),["before"]=WishState(d,r.EquipmentCatalog).DeepClone()};
            }
            return Result<(string,long,long)>.Success((r.Collection,before,d.Individuals.Count));
        });
        if(result.IsSuccess&&old?.PreparedDraw==null&&(grant||old?.GrantVersion>=r.Version))entry.CompleteFor=person;
        if(result.IsSuccess)Diag.For(log, "companion.initial-roster-settled")?.Write(
            ("player", person), ("collection", r.Collection), ("old", result.Value.Before),
            ("now", result.Value.After), ("source", digest));
        return result.IsSuccess?Ok():Result<Unit>.Failure(result.Error);
    }

    private static string AddRosterMember(CaptureCollectionFile.Development d,string person,string collection,string capture,JObject form)
    {
        string id=Hash(person,collection,capture),definition=(string)form["definition"]!;
        var attempts=(JObject)d.Body["attempts"]!;
        if(attempts[capture]!=null||d.Individuals[id]!=null)throw new InvalidDataException("原个体身份与当前收藏冲突 "+capture);
        attempts.Add(capture,new JObject{["target"]=(string)form["unit"]!,["species"]=definition,["id"]=id,["state"]="Owned"});
        d.Individuals.Add(id,new JObject{["capture"]=capture,["species"]=definition,["settled"]=true,["revision"]=1,
            ["training"]=new JObject(),["equipment"]=new JObject(),["originalForm"]=form});
        return id;
    }
}
