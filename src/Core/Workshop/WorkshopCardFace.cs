using System;
using System.Collections.Generic;
using System.Globalization;
using Aura.Core.Api.Workshop;

namespace Aura.Core.Workshop;

/// <summary>The preview and the inventory item share display fields. Nothing here can run a card.</summary>
internal static class WorkshopCardFace
{
    internal static Dictionary<string,string> Fields(WorkContent body, bool targeted, string id, string icon) =>
        new(StringComparer.Ordinal)
        {
            ["Id"] = id, ["Name"] = body.Name, ["Description"] = body.Description,
            ["Expend"] = body.Cost.ToString(CultureInfo.InvariantCulture),
            ["Rarity"] = body.Rarity.ToString(CultureInfo.InvariantCulture),
            ["Type"] = targeted ? "攻击牌" : "技能牌", ["Icon"] = icon,
            ["Tag"] = (body.Burnout ? "Burnout," : "") + (body.Retain ? "Retain," : ""),
            ["Note"] = body.Note, ["Effects"] = ""
        };
}
