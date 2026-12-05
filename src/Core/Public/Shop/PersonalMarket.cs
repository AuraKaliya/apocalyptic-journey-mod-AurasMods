using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Shop;

/// <summary>A personal shop offered among the first chapter's candidates in an ordinary adventure.
/// Prices are native Truth. Each player can buy one relic per adventure. Existing shelves keep their original terms.</summary>
public sealed class PersonalMarket
{
    public string Id { get; }
    public string MapRow { get; }
    public string Destination { get; }
    public IReadOnlyList<string> CardPacks { get; }
    public IReadOnlyList<int> RelicRarities { get; }
    public int Slots { get; }
    public int CardPrice { get; }
    public int RelicPrice { get; }
    public int RefreshPrice { get; }
    public string? LegacyPrefix { get; }
    public PersonalMarket(string id,string mapRow,string destination,IEnumerable<string> cardPacks,IEnumerable<int> relicRarities,
        int slots,int cardPrice,int relicPrice,int refreshPrice,string? legacyPrefix=null)
    {
        Id=id; MapRow=mapRow; Destination=destination; LegacyPrefix=legacyPrefix;
        CardPacks=System.Array.AsReadOnly(cardPacks.Distinct().OrderBy(x=>x,System.StringComparer.Ordinal).ToArray());
        RelicRarities=System.Array.AsReadOnly(relicRarities.Distinct().OrderBy(x=>x).ToArray());
        Slots=slots; CardPrice=cardPrice; RelicPrice=relicPrice; RefreshPrice=refreshPrice;
    }
}

public interface IPersonalMarketApi
{
    Result<Revision> Register(PersonalMarket market);
    Result<Revision> Update(PersonalMarket market,Revision expected);
    Result<Unit> Withdraw(string localId,Revision expected);
}
