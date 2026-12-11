using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json.Linq;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private static bool ValidCounters(string provider,CareerRule rule)
        {
            bool Own(string? name)=>ValidId(name)&&name!.StartsWith(provider,StringComparison.Ordinal);
            return rule.LegacyCounters.Count<=16&&rule.LegacyCounters.All(c=>c!=null&&ValidId(c.Field)&&Own(c.HashedPrefix)&&ValidId(c.ValueMember)&&
                c.OwnerKeys.All(Own)&&(c.SoloKey==null||Own(c.SoloKey))&&c.Minimum<=c.Maximum)&&
                rule.LegacyCounters.Select(c=>c.Field).Distinct(StringComparer.Ordinal).Count()==rule.LegacyCounters.Count;
        }
        private static bool SameCounters(CareerRule a,CareerRule b)=>a.LegacyCounters.Count==b.LegacyCounters.Count&&a.LegacyCounters.All(x=>
            b.LegacyCounters.Any(y=>x.Field==y.Field&&x.HashedPrefix==y.HashedPrefix&&x.ValueMember==y.ValueMember&&x.SoloKey==y.SoloKey&&
                x.Minimum==y.Minimum&&x.Maximum==y.Maximum&&x.OwnerKeys.SequenceEqual(y.OwnerKeys)));
        private static string OwnerSuffix(string id)=>new string(id.Select(c=>char.IsLetterOrDigit(c)||c=='_'||c=='-'?c:'_').ToArray());
        private static void ImportSelectedRoleTables(ModHookContext context)
        {
            var host=CareerScriptBridge.Current;
            if(host==null||!Mirror.NetworkServer.active||context.Arguments.Length!=1||context.Arguments[0] is not Dictionary<string,RoleTable> roles)return;
            var save=GameSaveManager.GetNowSave();
            if(save?.roleTable==null||save.GameVars==null||!ReferenceEquals(save.roleTable,roles))return;
            host.BindRankOriginalRoles(save,roles);
            foreach(var pair in roles)
            {
                var career=pair.Value?.Career;
                if(career?.data==null||pair.Key!=pair.Value!.Id||!career.data.TryGetValue("Id",out var native)||
                    !host.declarations.TryGetValue(native,out var rule))continue;
                bool unique=roles.Keys.Count(id=>OwnerSuffix(id)==OwnerSuffix(pair.Key))==1;
                foreach(var source in rule.Spec.LegacyCounters)
                {
                    string dst="Aura.Career/"+rule.Provider+"/"+source.Field,problem=dst+"/legacy-error";
                    if(career.Vars.ContainsKey(dst))continue;
                    try
                    {
                        int? supplied=null;
                        if(save.GameVars.TryGetValue(source.HashedPrefix+AtomicFileStore.Key(pair.Key).ToLowerInvariant(),out var raw))
                        {
                            var doc=JObject.Parse(raw);
                            if(doc[source.ValueMember]?.Type!=JTokenType.Integer)throw new FormatException("Missing or invalid legacy integer.");
                            supplied=checked((int)(long)doc[source.ValueMember]!);
                        }
                        else if(unique)
                        {
                            foreach(var key in source.OwnerKeys.Select(k=>k+"_Owner_"+OwnerSuffix(pair.Key)))
                                if(save.GameVars.TryGetValue(key,out var scoped)){supplied=int.Parse(scoped,NumberStyles.Integer,CultureInfo.InvariantCulture);break;}
                            if(!supplied.HasValue&&roles.Count==1&&GameServer.Instance?.LobbyInfo?.AddedPlayers?.Count==1&&source.SoloKey!=null&&save.GameVars.TryGetValue(source.SoloKey,out var bare))
                                supplied=int.Parse(bare,NumberStyles.Integer,CultureInfo.InvariantCulture);
                        }
                        if(supplied.HasValue)
                        {
                            career.Vars[dst]=Math.Max(source.Minimum,Math.Min(source.Maximum,supplied.Value)).ToString(CultureInfo.InvariantCulture);
                            Diag.For(host.log, "career.counter-migrated")?.Write(
                                ("provider", rule.Provider), ("career", native), ("owner", pair.Key),
                                ("field", source.Field));
                        }
                        career.Vars.Remove(problem);
                    }
                    catch(Exception e)
                    {
                        career.Vars[problem]="unreadable";Diag.For(host.log, "career.counter-unreadable")?.Write(("owner", pair.Key), ("field", source.Field), ("reason", e.GetBaseException()));
                    }
                }
            }
        }
    }
}
