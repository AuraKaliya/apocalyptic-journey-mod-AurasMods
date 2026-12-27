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
    private const string RelicsKey="$eligibleRelics";
    private static ExpeditionOffer[] RelicOptions(ExpeditionDecision row)=>row.Pool
        .Where(o=>o.Terms.Any(t=>t.Kind==ExpeditionEffect.ChooseRelic)).ToArray();
    private string pendingPackOrder="";
    private Dictionary<string,string>? pendingPackOffer;

    private static ExpeditionTerm[] PackTerms(ExpeditionDecision row)=>row.Pool
        .SelectMany(option=>option.Terms).Where(term=>term.Kind==ExpeditionEffect.GivePackCard).ToArray();

    internal static string[] CatalogCards(string pack,bool includeLocked)=>Singleton<GameConfigManager>.Instance
        .GetItemsByPack(DataType.Card,pack,includeLocked)
        .Where(row=>row.TryGetValue("Id",out var id)&&id.Length>0&&id[0]!='*'&&
            row.TryGetValue("Rarity",out var rarity)&&rarity!="7")
        .Select(row=>row["Id"]).Where(ExpeditionGrant.PublishedCard).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray();

    private bool RefreshRecipientOffer(ExpeditionDecision row,RoleTable role)
    {
        if(row.Hazard||row.Owner!=role.Id||row.AwaitingPackOffer||row.Accepted&&!row.CanReselect)return false;
        if(!ExpeditionGrant.Identified(role))return true;
        var changed=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var term in PackTerms(row))
        {
            if(term.OfferedCards==null)continue;
            var remaining=ExpeditionGrant.PackCards(term,true);
            if(remaining.Length!=term.OfferedCards.Length)changed[term.Definition]=JsonConvert.SerializeObject(remaining);
        }
        if(RelicOptions(row).FirstOrDefault()?.Relics is {} held)
        {
            var eligible=new HashSet<string>(ExpeditionGrant.EligibleRelics(true),StringComparer.Ordinal);
            var remaining=held.Where(eligible.Contains).ToArray();
            if(remaining.Length!=held.Length)changed[RelicsKey]=JsonConvert.SerializeObject(remaining);
        }
        if(changed.Count==0&&(!row.CanReselect||!LostTarget(row,role,true)))return false;
        string digest=OpeningOrder.Hash(changed.OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray());
        World.SubmitExpeditionProgress(row,"review-offer",row.Revision,"",digest,role,changed);
        return true;
    }

    private static bool LostTarget(ExpeditionDecision row,RoleTable role,bool personal)
    {
        var option=row.Pool.Single(o=>o.Id==row.Picks.Single());
        return !ExpeditionGrant.Available(option,role,personal)||!ExpeditionGrant.TargetAllowed(option,role,row.Target,personal);
    }

    private Result<Unit> ReviewPersonalOffer(ExpeditionFloor floor,ExpeditionChoiceBook book,ExpeditionDecision row,
        string actor,ExpeditionAnswer answer,bool write)
    {
        if(row.Hazard||row.Owner!=actor||row.SharedApplied||row.Accepted&&!row.CanReselect||answer.Draws==null||
            answer.Slot!=row.Revision||answer.PhysicalStep!=""||AdventureModeService.OriginalExpeditionRole(actor) is not {IsStarted:true} role||
            !ExpeditionGrant.Identified(role))return AdventureModeService.No(CoreErrorCode.Conflict,"原单已批准或原角色尚未同步。");
        var ordered=answer.Draws.OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray();
        if(answer.Target!=OpeningOrder.Hash(ordered)||answer.Intent!=OpeningOrder.Hash(new object[]{row.Operation(actor),answer.Action,row.Revision,"",answer.Target,ordered}))
            return AdventureModeService.No(CoreErrorCode.InvalidInput,"本人的资格确认与原单不一致。");
        foreach(var pair in ordered)
        {
            var reduced=JsonConvert.DeserializeObject<string[]>(pair.Value);
            var original=pair.Key==RelicsKey?RelicOptions(row).FirstOrDefault()?.Relics:
                PackTerms(row).FirstOrDefault(t=>t.Definition==pair.Key)?.OfferedCards;
            if(original==null||reduced==null||!IsReduction(original,reduced))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"不能扩充或重排本次奖励名单。");
            if(pair.Key==RelicsKey)foreach(var option in RelicOptions(row))option.Relics=reduced;
            else foreach(var term in PackTerms(row).Where(t=>t.Definition==pair.Key))term.OfferedCards=reduced;
        }
        if(row.CanReselect&&LostTarget(row,role,actor==World.LocalMember))row.ReturnUnapproved();
        else if(ordered.Length==0)return AdventureModeService.No(CoreErrorCode.StaleRevision,"等待原角色同步。");
        else row.Revision++;
        if(write)PersistDecisions(floor,book);
        return AdventureModeService.Ok();
    }

    internal static bool IsReduction(string[] original,string[] reduced)=>reduced.Length<original.Length&&
        original.Where(new HashSet<string>(reduced,StringComparer.Ordinal).Contains).SequenceEqual(reduced);

    private string observedEligibility="";
    private void CapturePersonalOffer(ExpeditionDecision[] rows)
    {
        var row=rows.FirstOrDefault(r=>r.AwaitingPackOffer&&r.Owner==World.LocalMember);
        if(row==null)
        {
            pendingPackOffer=null;pendingPackOrder="";
            var active=rows.FirstOrDefault(r=>r.Owner==World.LocalMember&&!r.Accepted&&!r.SharedApplied);
            if(active!=null&&observedEligibility!=active.Id+"/"+active.Revision&&RoleTable.Instance is {IsStarted:true} owner&&
                !RefreshRecipientOffer(active,owner))observedEligibility=active.Id+"/"+active.Revision;
            return;
        }
        var role=RoleTable.Instance;
        if(role?.IsStarted!=true||role.Id!=row.Owner||!World.HostAccess.HasLocalPlayer)return;
        if(pendingPackOrder!=row.Id||pendingPackOffer==null)
        {
            if(Singleton<GameConfigManager>.Instance?.GetTable(DataType.Card)?.dataDic?.Count is not >0)return;
            var cards=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var pack in PackTerms(row).Select(term=>term.Definition).Distinct(StringComparer.Ordinal))
            {
                bool? enabled=PackTerms(row).Any(t=>t.Definition==pack&&t.IndependentPack)
                    ?true:GameContentBoundary.ReadLocalPack(pack);
                if(!enabled.HasValue)return;
                cards[pack]=JsonConvert.SerializeObject(enabled.Value?CatalogCards(pack,false):Array.Empty<string>());
            }
            if(RelicOptions(row).Length>0)
            {
                if(Singleton<GameConfigManager>.Instance?.GetTable(DataType.Relic)?.dataDic?.Count is not >0)return;
                cards[RelicsKey]=JsonConvert.SerializeObject(ExpeditionGrant.EligibleRelics(true));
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
        var relics=RelicOptions(row);
        var packs=terms.Select(term=>term.Definition).Concat(relics.Length>0?new[]{RelicsKey}:Array.Empty<string>())
            .Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal);
        // The offer predates the player's pick, including when acknowledging a late retry.
        var operation=OpeningOrder.Hash(new[]{row.Id,"",actor});
        if(!ordered.Select(pair=>pair.Key).SequenceEqual(packs)||answer.Target!=OpeningOrder.Hash(ordered)||
            answer.Intent!=OpeningOrder.Hash(new object[]{operation,answer.Action,0,"",answer.Target,ordered}))
            return AdventureModeService.No(CoreErrorCode.InvalidInput,"卡包回执与本次里程碑的候选来源不一致。");
        if(!row.AwaitingPackOffer)
            return relics.All(o=>o.Relics!=null&&answer.Draws[RelicsKey]==JsonConvert.SerializeObject(o.Relics))&&terms.All(term=>term.OfferedCards!=null&&answer.Draws[term.Definition]==JsonConvert.SerializeObject(term.OfferedCards))
                ?AdventureModeService.Ok():AdventureModeService.No(CoreErrorCode.Conflict,"原卡包奖励已冻结。");
        if(row.Accepted||row.Floor!=floor.Floor)
            return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原里程碑已结束。");
        var resolve=new Dictionary<string,string[]>(StringComparer.Ordinal);
        foreach(var pair in ordered)
        {
            var ids=JsonConvert.DeserializeObject<string[]>(pair.Value);
            if(ids==null||!ids.SequenceEqual(ids.Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal))||
                !new HashSet<string>(pair.Key==RelicsKey?ExpeditionGrant.EligibleRelics(false):CatalogCards(pair.Key,true),StringComparer.Ordinal).IsSupersetOf(ids))
                return AdventureModeService.No(CoreErrorCode.InvalidInput,"候选中有不属于该包的卡牌。");
            resolve.Add(pair.Key,ids);
        }
        if(write)
        {
            foreach(var term in terms)term.OfferedCards=resolve[term.Definition];
            foreach(var option in relics)option.Relics=resolve[RelicsKey];
            row.AwaitingPackOffer=false;
            row.Revision++;
            PersistDecisions(floor,book);
        }
        return AdventureModeService.Ok();
    }
}
