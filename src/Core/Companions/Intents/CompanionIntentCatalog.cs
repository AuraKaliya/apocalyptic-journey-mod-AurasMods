using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class ActionTable
    {
        internal CompanionIntentRegistration Registration=null!;
        internal readonly HashSet<SessionAccess> Holders=new();
        internal readonly Dictionary<string,DeclaredIntent> Actions=new(StringComparer.Ordinal);
        internal readonly Dictionary<(string Enemy,string Variant),CompanionIntentProfile> Profiles=new();
        internal readonly Dictionary<string,CompanionIntentProfile> Roles=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<string,ActionTable> actionTables=new(StringComparer.Ordinal);
    private readonly Dictionary<(string Collection,bool Role,string Kind,string Variant),string> profileWinners=new();
    private long intentCatalogRevision;
    internal ICompanionIntentApi BindIntents(SessionAccess access)=>new DevelopmentApi(this,access);

    private sealed partial class DevelopmentApi:ICompanionIntentApi
    {
        public Result<CompanionIntentRegistration> RegisterCatalog(CompanionIntentCatalog catalog)=>world.SaveActions(actor,catalog,null);
        public Result<CompanionIntentRegistration> UpdateCatalog(CompanionIntentRegistration original,CompanionIntentCatalog catalog)=>
            original==null?Fail<CompanionIntentRegistration>(CoreErrorCode.InvalidInput,"更新需要原目录。"):world.SaveActions(actor,catalog,original);
        public Result<Unit> WithdrawCatalog(CompanionIntentRegistration original)
        {
            var ok=actor.CheckControl();if(!ok.IsSuccess)return ok;
            if(original==null||!world.actionTables.TryGetValue(original.Id,out var c)||!ReferenceEquals(c.Registration,original)||!c.Holders.Contains(actor))
                return Fail<Unit>(CoreErrorCode.StaleRevision,"原意图目录已经更新或该模块未持有。");
            world.DropActionHolder(original.Id,actor);return Ok();
        }
        public Result<CompanionIntentProfile> GetProfile(string collection,string enemyId,string variantId)
        {
            var ok=actor.CheckRead(actor.Runtime);return ok.IsSuccess?world.FindIntentProfile(collection,enemyId,variantId,false):Result<CompanionIntentProfile>.Failure(ok.Error);
        }
    }
    private void DropActionHolder(string id,SessionAccess actor)
    {if(actionTables.TryGetValue(id,out var c)&&c.Holders.Remove(actor)&&c.Holders.Count==0){actionTables.Remove(id);intentCatalogRevision++;}}
    private Result<CompanionIntentRegistration> SaveActions(SessionAccess actor,CompanionIntentCatalog spec,CompanionIntentRegistration? expected)
    {
        var ok=actor.CheckContentControl();if(!ok.IsSuccess)return Result<CompanionIntentRegistration>.Failure(ok.Error);
        if(spec==null||!Named(spec.LocalId,80)||spec.LocalId.Contains("/")||!Named(spec.Collection)||
            !spec.Source.Id.Provider.Equals(actor.Provider)||!Digest(spec.Source.Sha256))return Fail<CompanionIntentRegistration>(CoreErrorCode.InvalidInput,"缺少意图目录、收藏身份或本提供者的发布文件。");
        string key=actor.Provider.Value+"/"+spec.LocalId;actionTables.TryGetValue(key,out var old);
        if(expected!=null&&(old==null||!ReferenceEquals(old.Registration,expected)||!old.Holders.Contains(actor)))
            return Fail<CompanionIntentRegistration>(CoreErrorCode.StaleRevision,"原意图声明已经变更。");
        if(old!=null)
        {
            if(old.Registration.Definition.Collection==spec.Collection&&old.Registration.Definition.Source.Equals(spec.Source))
            {
                if(old.Holders.Add(actor))actor.OnClose(()=>DropActionHolder(key,actor));
                return Result<CompanionIntentRegistration>.Success(old.Registration);
            }
            if(expected==null||old.Registration.Definition.Collection!=spec.Collection)return Fail<CompanionIntentRegistration>(CoreErrorCode.Conflict,"相同目录已存在其他版本或收藏身份。");
        }
        try
        {
            var registered=new CompanionIntentRegistration(key,checked(intentCatalogRevision+1),spec);
            var table=ReadActionTable(actor,registered);
            if(old!=null)table.Holders.UnionWith(old.Holders);
            if(table.Holders.Add(actor))actor.OnClose(()=>DropActionHolder(key,actor));
            actionTables[key]=table;intentCatalogRevision++;
            return Result<CompanionIntentRegistration>.Success(registered);
        }
        catch(Exception error){return Fail<CompanionIntentRegistration>(CoreErrorCode.SourceUnavailable,error.GetBaseException().Message);}
    }
    private ActionTable ReadActionTable(SessionAccess actor,CompanionIntentRegistration registration)
    {
        var source=registration.Definition.Source;
        var files=EquipmentResources?.Invoke(actor)??throw new InvalidDataException("意图目录的受管资源不可用。");
        var published=Require(files.ResolveResource(source,actor.Runtime));
        if(published.Descriptor.Kind!=ResourceKind.Text)throw new InvalidDataException("意图目录需要已发布的文本原件。");
        var bytes=Require(files.ReadPublished(source,actor.Runtime));
        if(bytes.Length>4*1024*1024)throw new InvalidDataException("意图目录过大。");
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));int schema=(int?)doc["schemaVersion"]??0;
        if(schema!=1&&schema!=3)throw new InvalidDataException("不支持的意图目录版本 "+schema);
        var result=new ActionTable{Registration=registration};
        foreach(var node in IntentArray(doc,"intents",2048))
        {
            var action=ReadAction(registration,node);
            if(!result.Actions.TryAdd(action.Id,action))throw new InvalidDataException("重复意图 "+action.Id);
        }
        foreach(var row in IntentArray(doc,"profiles",2048))
        {
            bool role=row["roleId"]!=null;string id=role?IntentKey(row,"roleId",true):IntentKey(row,"enemyId",true);
            string variant=role?"*":(string?)row["variantId"]??"*";
            if(!IntentName(variant,true))throw new InvalidDataException("精灵变体身份无效。");
            string profile=(string?)row["profileId"]??"";
            if(profile.Length==0)profile=id=="*"?"*":id;
            if(!IntentName(profile,true))throw new InvalidDataException("精灵档案身份无效。");
            var fields=role?new[]{"attackTendency","defenseTendency","","","",""}:
                new[]{"pveAttackTendency","pveDefenseTendency","pvpAttackTendency","pvpDefenseTendency","fallbackAttackTendency","fallbackDefenseTendency"};
            var lists=fields.Select(f=>f.Length==0?Array.Empty<string>():IntentIds(row,f)).ToArray();
            int attack=IntentNumber(row,"attackWeight",60,0,1000),defense=IntentNumber(row,"defenseWeight",40,0,1000);
            if(attack+defense==0)throw new InvalidDataException("进攻与防御权重同时为零。");
            string enemy=role?id:row["nativeEnemyId"]==null?SpeciesKey(id):SpeciesKey(IntentKey(row,"nativeEnemyId"));
            var parsed=new CompanionIntentProfile(registration.Id,source,profile,enemy,variant,attack,defense,lists);
            if(role?!result.Roles.TryAdd(id,parsed):!result.Profiles.TryAdd((enemy,variant),parsed))
                throw new InvalidDataException("重复的意图种族或角色档案 "+id+"/"+variant);
        }
        return result;
    }
    private static string SpeciesKey(string value)=>value.StartsWith("enemy_",StringComparison.Ordinal)&&value.Length>6?value.Substring(6):value;
    private Result<CompanionIntentProfile> FindIntentProfile(string collection,string species,string variant,bool role)
    {
        if(!Named(collection)||!IntentName(species,true)||!IntentName(variant,true))return Fail<CompanionIntentProfile>(CoreErrorCode.InvalidInput,"缺少意图所属收藏、种族或变体。");
        var tables=actionTables.Values.Where(t=>t.Registration.Definition.Collection==collection).ToArray();
        var original=role?species:SpeciesKey(species);
        foreach(var location in new[]{(original,variant),(original,"*"),("*","*")}.Distinct())
        {
            var matches=new List<CompanionIntentProfile>();
            foreach(var t in tables)
            {
                if(role?t.Roles.TryGetValue(location.Item1,out var profile):t.Profiles.TryGetValue(location,out profile))matches.Add(profile);
            }
            if(matches.Count==0)continue;
            var seat=(collection,role,location.Item1,location.Item2);
            if(matches.Count==1){profileWinners[seat]=matches[0].Catalog;return Result<CompanionIntentProfile>.Success(matches[0]);}
            if(profileWinners.TryGetValue(seat,out var previous)&&matches.FirstOrDefault(p=>p.Catalog==previous) is CompanionIntentProfile retained)
                return Result<CompanionIntentProfile>.Success(retained);
            return Fail<CompanionIntentProfile>(CoreErrorCode.Conflict,"多个意图目录同时声明该种族或角色 "+string.Join(", ",matches.Select(p=>p.Catalog).OrderBy(x=>x,StringComparer.Ordinal)));
        }
        return Fail<CompanionIntentProfile>(CoreErrorCode.SourceUnavailable,"未登记种族或角色的意图档案 "+species+"/"+variant);
    }
    private static bool IntentName(string? value,bool wildcard=false)=>!string.IsNullOrEmpty(value)&&value!.Length<=220&&
        (wildcard&&value=="*"||value.All(c=>char.IsLetterOrDigit(c)||c=='.'||c=='_'||c=='-'||c=='/'));
    private static string IntentKey(JToken row,string field,bool wildcard=false)
    {
        var value=(string?)row[field];
        return IntentName(value,wildcard)?value!:throw new InvalidDataException("意图字段缺少有效身份 "+field);
    }
    private static int IntentNumber(JToken row,string field,int fallback,int low,int high)
    {
        var value=row[field];if(value==null)return fallback;
        if(value.Type!=JTokenType.Integer||(long)value<low||(long)value>high)throw new InvalidDataException("意图整数字段超界 "+field);
        return (int)value;
    }
    private static JArray IntentArray(JToken row,string field,int limit)
    {
        var list=row[field];return list is JArray a&&a.Count<=limit?a:throw new InvalidDataException("意图列表缺失或过长 "+field);
    }
    private static string[] IntentIds(JToken row,string field)
    {
        if(row[field]==null)return Array.Empty<string>();
        var list=IntentArray(row,field,256).Select(x=>(string?)x).ToArray();
        if(list.Any(t=>!IntentName(t))||list.Distinct(StringComparer.Ordinal).Count()!=list.Length)throw new InvalidDataException("重复或损坏的意图引用 "+field);
        return list.Select(s=>s!).ToArray();
    }
}
