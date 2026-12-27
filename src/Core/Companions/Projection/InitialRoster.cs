using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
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
        internal bool Preparing;
        internal RosterSource(SessionAccess owner,CompanionRosterBootstrap declaration){Holders.Add(owner,declaration);}
    }
    internal Func<SessionAccess,ISettingsApi>? RosterSettings;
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
            var control=actor.CheckContentControl();if(!control.IsSuccess)return control;
            bool Segment(string value)=>Named(value,100)&&value.All(c=>char.IsLetterOrDigit(c)||c=='-'||c=='_');
            if(r==null||!Named(r.Collection)||!r.Collection.StartsWith(actor.Provider.Value+"/",StringComparison.Ordinal)||
                !Named(r.Deployment)||r.Version<1||r.ProfileCount is <1 or >512||!Segment(r.ConfigurationKey)||
                r.CheckProfile==null||!world.Rule(r.Collection,r.Deployment,CompanionRuleKind.Deployment).IsSuccess)
                return Fail<Unit>(CoreErrorCode.InvalidInput,"初始名单需要所属收藏、出战规则、版本、配置和初始成长规则。");
            if(world.initialRosters.TryGetValue(r.Collection,out var source))
            {
                var prior=source.Declaration;
                if(source.Owner.Provider.Value!=actor.Provider.Value||prior.Deployment!=r.Deployment||
                    prior.Version!=r.Version||prior.ProfileCount!=r.ProfileCount||prior.ConfigurationKey!=r.ConfigurationKey)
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
        if(entry.Preparing)return Fail<Unit>(CoreErrorCode.Conflict,"初始名单正在核对。");
        entry.Preparing=true;
        Result<Unit> result;
        try{result=OpenInitialRoster(entry,person);}
        catch(Exception ex){result=Fail<Unit>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        finally{entry.Preparing=false;}
        if(result.IsSuccess)entry.Diagnostic=null;
        else if(entry.Diagnostic!=person+result.Error.Message)
        {entry.Diagnostic=person+result.Error.Message;Diag.For(log, "companion.initial-roster-pending")?.Write(("collection", collection), ("player", person), ("reason", result.Error.Message));}
        return result;
    }
    private Result<Unit> OpenInitialRoster(RosterSource entry,string person)
    {
        var holder=entry.Owner;var r=entry.Holders[holder];var own=collections!.RosterFile(scopes.LocalPlayer);if(!own.IsSuccess)return Result<Unit>.Failure(own.Error);
        var marker=own.Value.ReadDevelopment(r.Collection,d=>Result<(long Revision,int Version)>.Success(
            (d.Revision,(int?)d.Body["initialRoster"]?["version"]??0)));
        if(!marker.IsSuccess)return Result<Unit>.Failure(marker.Error);
        if(marker.Value.Version>=r.Version){entry.CompleteFor=person;return Ok();}
        if(RosterSettings==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"初始发放设置尚未就绪。");
        var setting=RosterSettings(holder).GetEffectiveSetting(holder.Provider.Value+"/"+r.ConfigurationKey,holder.Runtime);
        if(!setting.IsSuccess)return Result<Unit>.Failure(setting.Error);
        if(!setting.Value.DeclarationAvailable||setting.Value.Kind!=SettingValueKind.Boolean||
            setting.Value.Writer!=SettingWriter.Personal||setting.Value.EffectiveJson is not ("true" or "false"))
            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"初始发放需要提供者已登记的个人开关。");
        if(setting.Value.EffectiveJson=="false")return Ok();
        var rule=Rule(r.Collection,r.Deployment,CompanionRuleKind.Deployment);
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        var growth=rule.Value.Rule.Growth??throw new InvalidDataException("出战来源缺少成长档案。");
        var seeds=new Dictionary<string,(JObject Form,JObject Birth)>(StringComparer.Ordinal);
        if(growth.Species.Count!=r.ProfileCount)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"初始成长档案数尚未齐全。");
        foreach(var spec in growth.Species.OrderBy(s=>s.Id,StringComparer.Ordinal))
        {
            var row=GameConfigManager.Instance?.GetOne(DataType.Enemy,spec.Definition);
            if(row==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"等待原敌数据 "+spec.Definition);
            string variant=spec.Variant=="*"?(row.TryGetValue("VariantId",out var v)&&!string.IsNullOrWhiteSpace(v)?v:spec.Definition):spec.Variant;
            Result<CompanionBirthProfile> check;
            using(ExecutionGuard.Restrict(holder))check=r.CheckProfile(spec.Definition,variant);
            if(!check.IsSuccess)return Result<Unit>.Failure(check.Error);
            if(!holder.IsActive||!entry.Holders.ContainsKey(holder)||entry.Owner!=holder||
                !scopes.ProfileReady||scopes.LocalPlayer.Id!=person)
                return Fail<Unit>(CoreErrorCode.StaleRevision,"名单来源或当前玩家已变化。");
            var birth=check.Value;
            if(birth.NativeEnemyId!=spec.Definition||birth.Variant!=variant||!Named(birth.SpeciesId)||birth.InitialIntents.Count==0||
                !Named(birth.InitialPassive)||!Named(birth.Element)||!Digest(birth.IntentSource.Sha256)||!Digest(birth.TrainingSource.Sha256)||!Digest(birth.ElementSource.Sha256))
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"该物种的具体出生意图、被动或元素仍未就绪 "+spec.Id);
            string capture="initial/"+Invariant(r.Version)+"/"+spec.Id;
            var form=NativeCaptureTarget.ReadForm(new Dictionary<string,string>(row),spec.Definition,variant,capture);
            if(string.IsNullOrWhiteSpace((string?)form["animation"])||!CompanionCollectionFile.MatchesForm(form,spec.Definition,variant,capture))throw new InvalidDataException("原敌数据损坏 "+spec.Id);
            seeds.Add(capture,(form,new JObject{["species"]=birth.SpeciesId,["definition"]=birth.NativeEnemyId,["variant"]=birth.Variant,
                ["actions"]=new JArray(birth.InitialIntents),["passive"]=birth.InitialPassive,["element"]=birth.Element,
                ["intentSource"]=birth.IntentSource.ToString(),["trainingSource"]=birth.TrainingSource.ToString(),["elementSource"]=birth.ElementSource.ToString()}));
        }
        var latest=RosterSettings(holder).GetEffectiveSetting(setting.Value.Key,holder.Runtime);
        if(!latest.IsSuccess||!latest.Value.DeclarationAvailable||latest.Value.EffectiveJson!="true"||
            !latest.Value.Revision.Equals(setting.Value.Revision))
            return Fail<Unit>(CoreErrorCode.StaleRevision,"初始发放设置已变化。");
        string intent="profile-bootstrap/"+Invariant(r.Version)+"/grant";
        var result=own.Value.ChangeDevelopment(r.Collection,holder.Provider.Value,"Companions.RosterBootstrap",intent,"initial-roster",new JArray(r.Version),d=>
        {
            if(d.Revision!=marker.Value.Revision)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"个人收藏已变化，将从实值重读。");
            int before=d.Individuals.Count;
            foreach(var seed in seeds)
            {
                string id=AddRosterMember(d,person,r.Collection,seed.Key,seed.Value.Form);
                d.Individuals[id]!["birth"]=seed.Value.Birth;
            }
            var reserves=((JObject)d.Body["attempts"]!).Properties().Count(p=>(string?)p.Value["state"]=="Reserved");
            if((long)d.Individuals.Count+reserves>collections.Capacity(r.Collection))throw new InvalidDataException("收藏已满，整批尚未发放。");
            d.Body["initialRoster"]=new JObject{["version"]=r.Version};
            return Result<(string,long,long)>.Success((r.Collection,before,d.Individuals.Count));
        });
        if(result.IsSuccess)entry.CompleteFor=person;
        if(result.IsSuccess)Diag.For(log, "companion.initial-roster-settled")?.Write(
            ("player", person), ("collection", r.Collection), ("old", result.Value.Before),
            ("now", result.Value.After), ("source", "initial-grant"));
        return result.IsSuccess?Ok():Result<Unit>.Failure(result.Error);
    }

    private static string AddRosterMember(CompanionCollectionFile.Development d,string person,string collection,string capture,JObject form)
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
