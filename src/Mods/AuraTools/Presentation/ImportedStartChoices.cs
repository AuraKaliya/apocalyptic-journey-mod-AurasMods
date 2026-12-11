using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal static class ImportedStartChoices
{
    internal static Result<OrdinaryStartChoice> Read(ISettingsApi settings, ScopeRef scope, IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> catalog, string? career, string? familiar)
    {
        try
        {
            string Read(string key)
            {
                var row=settings.GetEffectiveSetting("AuraTools/Tools.Start."+key,scope);
                if(!row.IsSuccess)throw new InvalidOperationException(row.Error.Message);
                return LegacySettings.Read(row.Value.EffectiveJson??"\"\"").Value;
            }
            var global=LegacySettings.Read(Read("globalProfile"));
            var roles=LegacySettings.Read(Read("roles"));
            bool specific=string.Equals(Read("mode"),"RoleSpecific",StringComparison.OrdinalIgnoreCase);
            if(specific && (career==OrdinaryStartChoice.Random||string.IsNullOrWhiteSpace(career)))
                return Result<OrdinaryStartChoice>.Failure(CoreErrorCode.SourceUnavailable,"这个旧方案按职业选择，请先选定职业。");
            var role=specific?roles.Elements().FirstOrDefault(e=>string.Equals((string?)e.Attribute("item")??e.Name.LocalName,career,StringComparison.OrdinalIgnoreCase)):null;
            string[]? List(string field,string inherit,StartSlot slot)
            {
                var use=role!=null&&(string?)role.Element(inherit)!="true"?role:global;
                if(use.Element(field) is not XElement list)return null;
                if((string?)list.Attribute("type")!="array"||list.Elements().Any(s=>(string?)s.Attribute("type")!="string"))
                    throw new InvalidOperationException("旧开局字段需要原 ID 数组 "+field);
                var values=list.Elements().Select(e=>e.Value).ToArray();
                var known=new HashSet<string>(catalog[slot].Select(e=>e.Id),StringComparer.Ordinal);
                var missing=values.Where(v=>!known.Contains(v)).Distinct().ToArray();
                if(missing.Length>0)throw new InvalidOperationException("当前普通开局缺少 "+string.Join("、",missing));
                if(values.Length>(slot==StartSlot.Deck?15:6)||slot==StartSlot.Relics&&values.Distinct().Count()!=values.Length)
                    throw new InvalidOperationException("旧开局数量或重复规则不符 "+field);
                return values;
            }
            return Result<OrdinaryStartChoice>.Success(new OrdinaryStartChoice(career,familiar,List("cardIds","inheritCards",StartSlot.Deck),List("relicIds","inheritRelics",StartSlot.Relics)));
        }
        catch(Exception error){return Result<OrdinaryStartChoice>.Failure(CoreErrorCode.InvalidInput,error.GetBaseException().Message);}
    }
}
