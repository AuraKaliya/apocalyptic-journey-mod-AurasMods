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
    internal sealed class NoteRule
    {
        internal string Id="",Signature="",LegacySignature="";
        internal bool Matches(string signature)=>Signature==signature||LegacySignature==signature;
        internal NoteRule ForReplay(string signature)=>signature==Signature?this:
            new NoteRule{Id=Id,Signature=signature,Spec=Spec.WithLayout(NotationLayout.Legacy)};
        internal long Revision;
        internal CombatNotationDefinition Spec=null!;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<string,NoteRule> notations=new(StringComparer.Ordinal);
    private long noteGeneration;
    internal Action<ScopeRef,NoteRule,string,string,string,string,int,int,UnityEngine.Vector2,UnityEngine.Vector2,float,bool>? RecordNotation;
    internal IEnumerable<NoteRule> Notations=>notations.Values;
    internal bool CurrentNotation(NoteRule rule)=>notations.TryGetValue(rule.Id,out var value)&&ReferenceEquals(value,rule);
    private static bool NoteInk(CharacterOrbitLayer ink)=>ink!=null&&Name(ink.Material,170)&&ink.Floats.Count<=64&&ink.Colors.Count<=32&&
        ink.Floats.All(p=>Id(p.Key)&&!float.IsNaN(p.Value)&&!float.IsInfinity(p.Value))&&ink.Colors.All(p=>Id(p.Key)&&ValidTint(p.Value));
    private static bool ValidNotation(CombatNotationDefinition s)=>s!=null&&Id(s.LocalId)&&Name(s.Field)&&Name(s.Career)&&Name(s.HudShader)&&Name(s.FlightShader)&&
        new[]{s.Background,s.Frame,s.Bundle,s.Noise}.All(Pinned)&&NoteInk(s.HudMaterial)&&NoteInk(s.FlightMaterial)&&
        s.AnimatedProperties.Count==6&&s.AnimatedProperties.All(Id)&&s.Glyphs.Count is >0 and <=32&&
        s.Glyphs.All(g=>g!=null&&g.Token?.Length==1&&!char.IsControl(g.Token[0])&&Name(g.Card,180)&&Pinned(g.Icon)&&Pinned(g.FlyingIcon)&&
            g.FlightSize>=1&&g.FlightSize<=256&&new[]{g.OuterTint,g.CoreTint,g.LineTint,g.CentreTint}.All(ValidTint))&&
        s.Glyphs.Select(g=>g.Token).Distinct().Count()==s.Glyphs.Count&&s.Glyphs.Select(g=>g.Card).Distinct().Count()==s.Glyphs.Count;
    private void RemoveNotation(SessionAccess holder,string id)
    {
        if(notations.TryGetValue(id,out var old)&&old.Holders.Remove(holder)&&old.Holders.Count==0)
        {notations.Remove(id);signals?.DropNotation(id);}
    }
    private sealed partial class Api:ICombatNotationApi
    {
        public Result<Revision> RegisterNotation(CombatNotationDefinition definition,Revision? expected=null)
        {
            var check=actor.CheckControl();if(!check.IsSuccess)return Result<Revision>.Failure(check.Error);
            if(!ValidNotation(definition))return Fail<Revision>(CoreErrorCode.InvalidInput,"谱面来源、真实原卡或符号映射不完整。");
            string id=actor.Provider.Value+"/"+definition.LocalId;string legacy=AtomicFileStore.Key(JsonConvert.SerializeObject(definition));
            string signature=ReferenceEquals(definition.Layout,NotationLayout.Legacy)?legacy:
                AtomicFileStore.Key(legacy+"|"+JsonConvert.SerializeObject(definition.Layout));
            world.notations.TryGetValue(id,out var old);
            if(expected.HasValue&&(old==null||!old.Holders.Contains(actor)))return Fail<Revision>(CoreErrorCode.NotAuthorized,"本模块没有原谱面。");
            if(expected.HasValue&&old!.Revision!=expected.Value.Value)return Fail<Revision>(CoreErrorCode.StaleRevision,"原谱面已更新。");
            if(!expected.HasValue&&old!=null&&old.Signature!=signature)return Fail<Revision>(CoreErrorCode.Conflict,"同一谱面已有不同的声明。");
            var next=old?.Signature==signature?old:new NoteRule{Id=id,Signature=signature,LegacySignature=legacy,Revision=++world.noteGeneration,Spec=definition};
            if(old!=null&&old!=next){next.Holders.UnionWith(old.Holders);world.signals?.DropNotation(id);}
            world.notations[id]=next;world.signals?.InvalidateNotation();
            if(next.Holders.Add(actor))actor.OnClose(()=>world.RemoveNotation(actor,id));
            return Result<Revision>.Success(new Revision(next.Revision));
        }
        public Result<Unit> WithdrawNotation(string localId,Revision expected)
        {
            var check=actor.CheckControl();if(!check.IsSuccess)return check;
            string id=actor.Provider.Value+"/"+localId;
            if(!world.notations.TryGetValue(id,out var r)||!r.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"本模块没有原谱面。");
            if(r.Revision!=expected.Value)return Fail<Unit>(CoreErrorCode.StaleRevision,"原谱面已更新。");
            world.RemoveNotation(actor,id);return Result<Unit>.Success(Unit.Value);
        }
        public Result<Unit> ReportNotation(ScopeRef battle,string localId,string play,string token,int position,string completedPhrase)
        {
            var check=actor.CheckRead(battle);if(!check.IsSuccess)return check;
            if(!actor.HasLocalPlayer||battle.Kind!=ScopeKind.Battle||!world.notations.TryGetValue(actor.Provider.Value+"/"+localId,out var rule)||world.signals==null)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"原谱面、本人或战斗已结束。");
            return world.signals.NoteCue(battle,actor.LocalPlayer,rule,play,token,position,completedPhrase);
        }
    }
}
