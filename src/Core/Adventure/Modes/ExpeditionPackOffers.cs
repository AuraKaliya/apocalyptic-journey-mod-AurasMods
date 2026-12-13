using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Content.Catalog;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private string pendingPackOrder="";
    private Dictionary<string,string>? pendingPackOffer;

    private static ExpeditionTerm[] PackTerms(ExpeditionDecision row)=>row.Pool
        .SelectMany(option=>option.Terms).Where(term=>term.Kind==ExpeditionEffect.GivePackCard).ToArray();

    internal static string[] CatalogCards(string pack,bool includeLocked)=>Singleton<GameConfigManager>.Instance
        .GetItemsByPack(DataType.Card,pack,includeLocked)
        .Where(row=>row.TryGetValue("Id",out var id)&&id.Length>0&&id[0]!='*'&&
            row.TryGetValue("Rarity",out var rarity)&&rarity!="7")
        .Select(row=>row["Id"]).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray();

    private void CapturePersonalOffer(ExpeditionDecision[] rows)
    {
        var row=rows.FirstOrDefault(r=>r.AwaitingPackOffer&&r.Owner==World.LocalMember);
        if(row==null){pendingPackOffer=null;pendingPackOrder="";return;}
        var role=RoleTable.Instance;
        if(role?.IsStarted!=true||role.Id!=row.Owner||!World.HostAccess.HasLocalPlayer)return;
        if(pendingPackOrder!=row.Id||pendingPackOffer==null)
        {
            if(Singleton<GameConfigManager>.Instance?.GetTable(DataType.Card)?.dataDic?.Count is not >0)return;
            var cards=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var pack in PackTerms(row).Select(term=>term.Definition).Distinct(StringComparer.Ordinal))
            {
                var enabled=GameContentBoundary.ReadLocalPack(pack);
                if(!enabled.HasValue)return;
                cards[pack]=JsonConvert.SerializeObject(enabled.Value?CatalogCards(pack,false):Array.Empty<string>());
            }
            pendingPackOrder=row.Id;
            pendingPackOffer=cards;
        }
        // Asset proofs and offer admission share the recipient's progress channel.
        if(rows.Any(r=>r.Accepted&&r.Members.Contains(role.Id)&&!r.Proofs.ContainsKey(role.Id)))return;
        var digest=OpeningOrder.Hash(pendingPackOffer.OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray());
        World.SubmitExpeditionProgress(row,"pack-offer",0,"",digest,role,pendingPackOffer);
    }

    private Result<Unit> StorePersonalOffer(ExpeditionFloor floor,ExpeditionChoiceBook book,ExpeditionDecision row,
        string actor,ExpeditionAnswer answer,bool write)
    {
        if(row.Hazard||row.Owner!=actor||answer.Draws==null||answer.Slot!=0||answer.PhysicalStep!="")
            return AdventureModeService.No(CoreErrorCode.NotAuthorized,"卡包奖励只能由原里程碑的受益人提交。");
        var ordered=answer.Draws.OrderBy(pair=>pair.Key,StringComparer.Ordinal).ToArray();
        var terms=PackTerms(row);
        var packs=terms.Select(term=>term.Definition).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal);
        // The offer predates the player's pick, including when acknowledging a late retry.
        var operation=OpeningOrder.Hash(new[]{row.Id,"",actor});
        if(!ordered.Select(pair=>pair.Key).SequenceEqual(packs)||answer.Target!=OpeningOrder.Hash(ordered)||
            answer.Intent!=OpeningOrder.Hash(new object[]{operation,answer.Action,0,"",answer.Target,ordered}))
            return AdventureModeService.No(CoreErrorCode.InvalidInput,"卡包回执与本次里程碑的候选来源不一致。");
        if(!row.AwaitingPackOffer)
            return terms.Length>0&&terms.All(term=>term.OfferedCards!=null&&answer.Draws[term.Definition]==JsonConvert.SerializeObject(term.OfferedCards))
                ?AdventureModeService.Ok():AdventureModeService.No(CoreErrorCode.Conflict,"原卡包奖励已冻结。");
        if(row.Accepted||row.Floor!=floor.Floor)
            return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原里程碑已结束。");
        var resolve=new Dictionary<string,string[]>(StringComparer.Ordinal);
        foreach(var pair in ordered)
        {
            var ids=JsonConvert.DeserializeObject<string[]>(pair.Value);
            if(ids==null||!ids.SequenceEqual(ids.Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal))||
                !new HashSet<string>(CatalogCards(pair.Key,true),StringComparer.Ordinal).IsSupersetOf(ids))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"候选中有不属于该包的卡牌。");
            resolve.Add(pair.Key,ids);
        }
        if(write)
        {
            foreach(var term in terms)term.OfferedCards=resolve[term.Definition];
            row.AwaitingPackOffer=false;
            row.Revision++;
            PersistDecisions(floor,book);
        }
        return AdventureModeService.Ok();
    }
}
