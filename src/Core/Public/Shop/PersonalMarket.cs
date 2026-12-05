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
    public MarketBuyback? Buyback { get; private set; }
    public PersonalMarket(string id,string mapRow,string destination,IEnumerable<string> cardPacks,IEnumerable<int> relicRarities,
        int slots,int cardPrice,int relicPrice,int refreshPrice,string? legacyPrefix=null)
    {
        Id=id; MapRow=mapRow; Destination=destination; LegacyPrefix=legacyPrefix;
        CardPacks=System.Array.AsReadOnly(cardPacks.Distinct().OrderBy(x=>x,System.StringComparer.Ordinal).ToArray());
        RelicRarities=System.Array.AsReadOnly(relicRarities.Distinct().OrderBy(x=>x).ToArray());
        Slots=slots; CardPrice=cardPrice; RelicPrice=relicPrice; RefreshPrice=refreshPrice;
    }
    /// <summary>Accept original player-owned items in the entered market. Gold is quoted per native rarity before wallet modifiers.</summary>
    public PersonalMarket WithBuyback(int cardGoldPerRarity,int relicGoldPerRarity,bool allowUnequip=true)=>
        new PersonalMarket(Id,MapRow,Destination,CardPacks,RelicRarities,Slots,CardPrice,RelicPrice,RefreshPrice,LegacyPrefix)
        {Buyback=new MarketBuyback(cardGoldPerRarity,relicGoldPerRarity,allowUnequip)};
}

public sealed class MarketBuyback
{
    public int CardGold {get;}
    public int RelicGold {get;}
    public bool AllowUnequip {get;}
    public MarketBuyback(int cardGold,int relicGold,bool allowUnequip)
    {CardGold=cardGold;RelicGold=relicGold;AllowUnequip=allowUnequip;}
}

public interface IPersonalMarketApi
{
    Result<Revision> Register(PersonalMarket market);
    Result<Revision> Update(PersonalMarket market,Revision expected);
    Result<Unit> Withdraw(string localId,Revision expected);
}
