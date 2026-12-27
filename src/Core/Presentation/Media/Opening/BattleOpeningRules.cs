using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal sealed class DirectorRule
    {
        internal string Id="",Signature="";
        internal BattleOpeningDefinition Spec=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<string,DirectorRule> directorRules=new(StringComparer.Ordinal);
    private long directorVersion;
    private DirectorRule? lastDirector;
    private string lastDirectorOwner="",lastDirectorConflict="";

    internal DirectorRule? ChooseDirector()
    {
        if(!owner.HasLocalPlayer)return null;
        if(lastDirectorOwner!=owner.LocalPlayer.Id){lastDirector=null;lastDirectorConflict="";lastDirectorOwner=owner.LocalPlayer.Id;}
        bool Enabled(DirectorRule r)
        {
            var value=preferences.GetEffectiveSetting(r.Spec.PersonalSetting,owner.Runtime);
            return value.IsSuccess&&value.Value.DeclarationAvailable&&value.Value.EffectiveJson=="true";
        }
        var options=directorRules.Values.Where(Enabled).OrderByDescending(r=>r.Spec.Priority).ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        if(options.Length==0){lastDirector=null;lastDirectorConflict="";return null;}
        int priority=options[0].Spec.Priority;
        var top=options.TakeWhile(r=>r.Spec.Priority==priority).ToArray();
        if(top.Length==1){lastDirectorConflict="";return lastDirector=top[0];}
        if(lastDirector!=null&&!options.Contains(lastDirector))lastDirector=null;
        string conflict=string.Join(",",top.Select(r=>r.Id+"@"+r.Revision))+" retained="+(lastDirector?.Id??"none");
        if(conflict!=lastDirectorConflict){lastDirectorConflict=conflict;Diag.For(log,"presentation.battle-opening-conflict")?.Write(("detail",conflict));}
        return lastDirector;
    }
    private void DropDirector(string id,SessionAccess holder)
    {
        if(!directorRules.TryGetValue(id,out var rule)||!rule.Holders.Remove(holder)||rule.Holders.Count!=0)return;
        directorRules.Remove(id);if(ReferenceEquals(lastDirector,rule))lastDirector=null;
        signals?.DirectorSourceClosed(rule);
    }
    private sealed partial class Api:IBattleOpeningApi
    {
        public Result<Revision> RegisterBattleOpening(BattleOpeningDefinition definition,Revision? expected=null)
        {
            var access=actor.CheckContentControl();if(!access.IsSuccess)return Result<Revision>.Failure(access.Error);
            if(definition==null||!Id(definition.LocalId)||!Name(definition.PersonalSetting,180)||
                !definition.PersonalSetting.StartsWith(actor.Provider.Value+"/",StringComparison.Ordinal)||
                !(definition.LetterboxRatio>=0&&definition.LetterboxRatio<=.4f)||!(definition.StartDelaySeconds>=0&&definition.StartDelaySeconds<=2))
                return Fail<Revision>(CoreErrorCode.InvalidInput,"请使用本提供者的个人开关、有效的画面比例与开场延时。");
            string id=actor.Provider.Value+"/"+definition.LocalId,signature=AtomicFileStore.Key(JsonConvert.SerializeObject(definition));
            world.directorRules.TryGetValue(id,out var old);
            if(expected.HasValue&&(old==null||!old.Holders.Contains(actor)))return Fail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有这个开场声明。");
            if(expected.HasValue&&expected.Value.Value!=old!.Revision)return Fail<Revision>(CoreErrorCode.StaleRevision,"开场声明已经换版。");
            if(old!=null&&!expected.HasValue&&old.Signature!=signature)return Fail<Revision>(CoreErrorCode.Conflict,"同一开场身份已有不同的声明。");
            var rule=old?.Signature==signature?old:new DirectorRule{Id=id,Signature=signature,Spec=definition,Revision=++world.directorVersion};
            if(old!=null&&old!=rule)rule.Holders.UnionWith(old.Holders);
            world.directorRules[id]=rule;if(rule.Holders.Add(actor))actor.OnClose(()=>world.DropDirector(id,actor));
            return Result<Revision>.Success(new Revision(rule.Revision));
        }
        public Result<Unit> WithdrawBattleOpening(string localId,Revision expected)
        {
            var access=actor.CheckControl();if(!access.IsSuccess)return access;
            string id=actor.Provider.Value+"/"+localId;
            if(!world.directorRules.TryGetValue(id,out var rule)||!rule.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"本模块未持有这个开场声明。");
            if(expected.Value!=rule.Revision)return Fail<Unit>(CoreErrorCode.StaleRevision,"开场声明已经换版。");
            world.DropDirector(id,actor);return Result<Unit>.Success(Unit.Value);
        }
    }
}
