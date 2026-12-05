using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private Result<Unit> UpgradeDrawItem(JObject item,int current)
    {
        if(item["catalog"]==null)return Ok();
        string? id=(string?)item["catalog"],source=(string?)item["table"];
        if(id==null||!draws.TryGetValue(id,out var table)||table.Registration.Definition.Table.Sha256!=source)
            return Fail<Unit>(CoreErrorCode.SourceUnavailable,"强化需要取得这件圣遗物原先的词条表。");
        if(item["affixes"] is not JArray rolls||rolls.Count!=current||item["grade"]?.Type!=JTokenType.Integer)
            return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"原装备的等级与自身词条记录冲突。");
        int grade=(int)item["grade"]!;
        if(!table.Grades.ContainsKey(grade))return Fail<Unit>(CoreErrorCode.Conflict,"原装备品级不可用。");
        using var random=new DrawRandom();
        string stat=random.Weighted(table.SubWeights);rolls.Add(RollStat(table,stat,grade,false,random));return Ok();
    }
}
