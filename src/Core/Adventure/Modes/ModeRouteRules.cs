using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;

namespace Aura.Core.Adventure.Modes
{
    internal static class ModeRouteRules
    {
        private static bool Id(string? id)=>!string.IsNullOrWhiteSpace(id)&&id!.Length<=220&&id.All(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'||c=='.');
        private static bool Unique(IEnumerable<string> keys)=>keys.Distinct(StringComparer.Ordinal).Count()==keys.Count();
        private static bool Art(string? path)=>path==null||path.Length<=240&&path.StartsWith("Mods/",StringComparison.Ordinal)&&
            path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)&&!path.Contains("\\")&&!path.Contains(":")&&!path.Any(char.IsControl)&&
            path.Split('/').All(s=>s.Length>0&&s!="."&&s!="..");
        private static Result<Unit> Invalid(string reason)=>Result<Unit>.Failure(CoreErrorCode.InvalidInput,reason);
        internal static Result<Unit> Validate(ModeSpec mode,string provider)
        {
            var route=mode.Route;
            if(route==null)return Result<Unit>.Success(Unit.Value);
            if(mode.BaseMode!="Normal"||route.Nodes.Count==0||route.Nodes.Count>30||
                route.Nodes.Any(n=>n==null||n.Chapter<0||n.Chapter>4||n.Position<0||n.Position>=6||
                    !Enum.IsDefined(typeof(RouteNodeKind),n.Kind)||!Id(n.Map)||!Id(n.Content)||!Art(n.MapArt))||
                route.Nodes.Select(n=>(n.Chapter,n.Position)).Distinct().Count()!=route.Nodes.Count)
                return Invalid("Fixed routes need distinct positions in the first five native six-slot chapters.");
            if(route.Encounters.Count>32||route.Encounters.Any(e=>e==null||!Id(e.Enemy)||!Id(e.Trait)||e.Actions.Count==0||e.Actions.Count>24||
                e.Actions.Any(a=>a==null||!Id(a.Card)||a.Cooldown<0||a.Priority<0||!Enum.IsDefined(typeof(EncounterTarget),a.Target)||
                    !Id(a.DescriptionType)||!Effects(a.Effects))||!Effects(e.StartRound))||
                !Unique(route.Encounters.Select(e=>e.Enemy))||!Unique(route.Encounters.Select(e=>e.Trait))||!Unique(route.Encounters.SelectMany(e=>e.Actions).Select(a=>a.Card)))
                return Invalid("Encounter enemies, traits, actions and effect windows must be distinct and valid.");
            if(route.Finale is ModeFinale f)
            {
                var mains=route.Nodes.Where(n=>n.Kind==RouteNodeKind.Encounter&&n.Content==f.MainLevel).ToArray();
                var secrets=route.Nodes.Where(n=>n.Kind==RouteNodeKind.Encounter&&n.Content==f.HiddenLevel).ToArray();
                var main=mains.Length==1?mains[0]:null;
                var hidden=secrets.Length==1?secrets[0]:null;
                if(main==null||hidden==null||main.Chapter!=hidden.Chapter||main.Position+1!=hidden.Position||hidden.Position!=5||
                    !Id(f.RequiredCard)||f.LegacyCard!=null&&!Id(f.LegacyCard)||f.Counters.Count>32||
                    f.Counters.Any(c=>!Id(c.Key)||c.Value<0)||f.LegacyCounters.Any(c=>!f.Counters.ContainsKey(c.Key)||!Id(c.Value)||
                        !c.Value.StartsWith(provider+"_",StringComparison.Ordinal))||!Unique(f.LegacyCounters.Values)||
                    new[]{f.StandardEnding,f.HiddenPrelude,f.HiddenEnding}.Any(d=>d==null||!Id(d.First)||!Id(d.Last)||EndingDefinition.Pages(d)==null))
                    return Invalid("A finale needs two consecutive encounters, a card, valid counters and complete dialogue boundaries.");
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private static bool Effects(IReadOnlyList<EncounterEffect> steps)=>steps.Count<=64&&steps.All(s=>s!=null&&Enum.IsDefined(typeof(EncounterEffectKind),s.Kind)&&
            Enum.IsDefined(typeof(EncounterTarget),s.Target)&&s.Amount>=0&&s.Amount<=100000&&
            (s.Kind==EncounterEffectKind.Damage||s.Kind==EncounterEffectKind.Shield||Id(s.Buff))&&
            (s.RequiredStartingBuff==null||Id(s.RequiredStartingBuff)));
    }
}
