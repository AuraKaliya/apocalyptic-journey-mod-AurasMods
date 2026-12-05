using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Content.Catalog;

internal sealed partial class ContentCatalog
{
    internal long CardVisualRevision=>revision.Value;
    internal bool MatchesCardAppearance(string subject,CardVisualMapping match)
    {
        if(!rows.TryGetValue((ContentKind.Card,subject),out var row)||row.Id.Provider.Value!=match.ContentOwner)return false;
        if(match.Cards.Contains(subject))return true;
        return row.Effective.TryGetValue("PackBelong",out var field)&&field.Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries)
            .Any(value=>match.Packs.Contains(value.Trim(),StringComparer.OrdinalIgnoreCase));
    }
}
