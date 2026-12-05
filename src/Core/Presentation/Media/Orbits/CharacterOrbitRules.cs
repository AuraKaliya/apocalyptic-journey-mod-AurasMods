using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal sealed class OrbitRule
    {
        internal string Id="",Signature="";
        internal CharacterOrbitDefinition Spec=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<string,OrbitRule> orbitRules=new(StringComparer.Ordinal);
    private long orbitRevision;
    private readonly Dictionary<(ScopeRef Scope,string Career),string> orbitConflicts=new();
    private bool ValidOrbit(SessionAccess who,CharacterOrbitDefinition d)
    {
        static bool Property(string p)=>Id(p)&&p.StartsWith("_",StringComparison.Ordinal);
        return d!=null&&Id(d.LocalId)&&Name(d.Career,160)&&d.Career!="*"&&d.PersonalSetting?.StartsWith(who.Provider.Value+"/",StringComparison.Ordinal)==true&&
            Name(d.PersonalSetting,160)&&Name(d.Shader,150)&&
            new[]{d.Bundle,d.Mask,d.Noise}.All(Pinned)&&d.Bindings.Count==6&&d.Bindings.All(Property)&&d.Bindings.Distinct().Count()==6&&
            d.Layers.Count==4&&d.Layers.All(l=>l!=null&&Name(l.Material,160)&&!Path.IsPathRooted(l.Material)&&!l.Material.Contains("..")&&
                l.Floats.Count<=64&&l.Colors.Count<=32&&l.Floats.All(p=>Property(p.Key)&&!float.IsNaN(p.Value)&&!float.IsInfinity(p.Value))&&
                l.Colors.All(p=>Property(p.Key)&&ColorUtility.TryParseHtmlString(p.Value,out _)));
    }
    private Result<Revision> RegisterOrbit(SessionAccess who,CharacterOrbitDefinition spec,Revision? expected)
    {
        var permission=who.CheckControl();if(!permission.IsSuccess)return Result<Revision>.Failure(permission.Error);
        if(!ValidOrbit(who,spec))return Fail<Revision>(CoreErrorCode.InvalidInput,"角色轨道特效的主体、图集、材质或个人设置无效。");
        string id=who.Provider.Value+"/"+spec.LocalId;
        string signature=AtomicFileStore.Key(JsonConvert.SerializeObject(spec));
        orbitRules.TryGetValue(id,out var old);
        if(expected.HasValue&&(old==null||!old.Holders.Contains(who)))return Fail<Revision>(CoreErrorCode.NotAuthorized,"本模块没有原声明。");
        if(expected.HasValue&&old!.Revision!=expected.Value.Value)return Fail<Revision>(CoreErrorCode.StaleRevision,"角色特效已经更新。");
        if(!expected.HasValue&&old!=null&&old.Signature!=signature)return Fail<Revision>(CoreErrorCode.Conflict,"同一身份已有不同角色特效。");
        var rule=old?.Signature==signature?old:new OrbitRule{Id=id,Signature=signature,Spec=spec,Revision=++orbitRevision};
        if(old!=null&&old!=rule)rule.Holders.UnionWith(old.Holders);
        orbitRules[id]=rule;
        if(rule.Holders.Add(who))who.OnClose(()=>RemoveOrbit(who,id));
        return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void RemoveOrbit(SessionAccess who,string id)
    {
        if(orbitRules.TryGetValue(id,out var r)&&r.Holders.Remove(who)&&r.Holders.Count==0){orbitRules.Remove(id);orbitRevision++;}
    }
    private sealed partial class Api:ICharacterOrbitApi
    {
        public Result<Revision> RegisterCharacterOrbit(CharacterOrbitDefinition definition,Revision? expected=null)=>world.RegisterOrbit(actor,definition,expected);
        public Result<Unit> WithdrawCharacterOrbit(string localId,Revision expected)
        {
            var permission=actor.CheckControl();if(!permission.IsSuccess)return permission;
            string id=actor.Provider.Value+"/"+localId;
            if(!world.orbitRules.TryGetValue(id,out var rule)||!rule.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有原声明。");
            if(rule.Revision!=expected.Value)return Fail<Unit>(CoreErrorCode.StaleRevision,"角色特效已经更新。");
            world.RemoveOrbit(actor,id);return Result<Unit>.Success(Unit.Value);
        }
    }
    internal bool HasOrbitRules=>orbitRules.Count>0;
    internal OrbitRule? SelectOrbit(ScopeRef scope,string career,OrbitRule? previous)
    {
        var options=orbitRules.Values.Where(r=>r.Spec.Career==career&&preferences.GetEffectiveSetting(r.Spec.PersonalSetting,scope) is {IsSuccess:true} value&&
            value.Value.EffectiveJson=="true").OrderByDescending(r=>r.Spec.Priority).ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        var key=(scope,career);
        if(options.Length==0){orbitConflicts.Remove(key);return null;}
        if(options.Length==1||options[1].Spec.Priority!=options[0].Spec.Priority){orbitConflicts.Remove(key);return options[0];}
        var retained=previous!=null&&options.Contains(previous)?previous:null;
        string conflict=string.Join(",",options.TakeWhile(r=>r.Spec.Priority==options[0].Spec.Priority).Select(r=>r.Id+"@"+r.Revision))+" retained="+(retained?.Id??"none");
        if(!orbitConflicts.TryGetValue(key,out var last)||last!=conflict)
        {orbitConflicts[key]=conflict;log("event=presentation.character-orbit-conflict scope="+scope.InstanceId+" career="+career+" sources="+conflict);}
        return retained;
    }
    internal void ClearOrbitConflicts(ScopeRef? scope)
    {foreach(var k in orbitConflicts.Keys.Where(k=>!scope.HasValue||k.Scope.Equals(scope.Value)).ToArray())orbitConflicts.Remove(k);}
    internal bool HasOrbit(OrbitRule rule)=>orbitRules.TryGetValue(rule.Id,out var active)&&ReferenceEquals(active,rule);
    internal string OrbitFile(ScopeRef scope,PublishedResourceRef reference,ResourceKind kind)
    {
        var current=content.GetPublishedResource(owner,reference.Id.ToString(),scope);
        if(current==null||!current.Identity.Equals(reference)||current.Descriptor.Kind!=kind)throw new InvalidDataException("指定的角色特效原素材未生效。");
        var file=content.ResourceStore.PresentationFile(current);
        if(!file.IsSuccess)throw new InvalidDataException(file.Error.Message);
        return file.Value;
    }
}
