using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Content.Catalog;

internal sealed partial class ContentCatalog
{
    internal IEnumerable<string> CardRuleKeys(string subject)
    {
        if(!rows.TryGetValue((ContentKind.Card,subject),out var row))yield break;
        var fields=row.Effective;
        var packs=fields.TryGetValue("PackBelong",out var pack)&&!string.IsNullOrWhiteSpace(pack)?pack:"cardpack_1";
        foreach(var id in packs.Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries))
            yield return VisualScope.Pack(id.Trim());
        if(fields.TryGetValue("Rarity",out var rank))yield return VisualScope.Rarity(rank.Trim());
        if(fields.TryGetValue("Career",out var form)&&rows.ContainsKey((ContentKind.Career,form)))yield return VisualScope.Role(form);
    }
    internal Workshop.PersonalPictureStore? Pictures {get;set;}
    internal long CardVisualRevision=>revision.Value+(Pictures?.Revision??0);
    internal bool MatchesCardAppearance(string subject,CardVisualMapping match)
    {
        if(!rows.TryGetValue((ContentKind.Card,subject),out var row)||row.Id.Provider.Value!=match.ContentOwner)return false;
        if(match.Cards.Contains(subject))return true;
        return row.Effective.TryGetValue("PackBelong",out var field)&&field.Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries)
            .Any(value=>match.Packs.Contains(value.Trim(),StringComparer.OrdinalIgnoreCase));
    }
}
