using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Data.Save;
using Witch.Core;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards : IPhysicalCardHost,IHandCapacityHost
{
    public void SetCapacity(int value)
    {
        if(UI==null || !IsLocalBattle(world.Player))throw new InvalidOperationException("原战斗手牌已关闭。");
        UI.CardTopCount=value;
    }

    public Result<AdventureDeckSnapshot> AdventureDeck(AdventureDeckInput input)
    {
        var role=RoleTable.Instance;
        if(role?.cardList==null || role.UnCardList==null || role.enchasedDict==null)
            return Result<AdventureDeckSnapshot>.Failure(CoreErrorCode.SourceUnavailable,"当前角色持牌尚未加载。");
        if(role.Id!=input.Owner.Id)return Result<AdventureDeckSnapshot>.Failure(CoreErrorCode.NotAuthorized,"冒险角色身份已变化。");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        bool complete=true;
        AdventureCard ReadOriginal(DataConfig card)
        {
            string? id=card?.InstanceID;
            var definition=card==null?"":Definition(card);
            if(string.IsNullOrEmpty(id) || !seen.Add(id) || string.IsNullOrEmpty(definition))complete=false;
            var enchant=!string.IsNullOrEmpty(id) && role.enchasedDict.TryGetValue(id,out var value) && value!=null
                ? Definition(value) : null;
            return new AdventureCard(definition,id,enchant);
        }
        var equipped=role.cardList.Select(ReadOriginal).ToArray();
        var reserve=role.UnCardList.Select(ReadOriginal).ToArray();
        return Result<AdventureDeckSnapshot>.Success(new AdventureDeckSnapshot(input.Adventure,input.Owner,equipped,reserve,complete));
    }

    internal bool IsLocalBattle(OwnerRef owner) => FightManager.Instance!=null && !FightManager.Instance.IsFake &&
        FightPlayer.Instance?.Status!=null && RoleTable.Instance?.Id==owner.Id && FightPlayer.Instance.Status.InstanceId==owner.Id;

    public Result<Unit> CanMove(PhysicalMove move,CardMoveInput input)
    {
        if(UI==null || FightCardManager.Instance==null || FightPlayer.Instance==null)
            return CostLedger.Fail(CoreErrorCode.SourceUnavailable,"当前战斗牌区未就绪。");
        if(!IsLocalBattle(world.Player))return CostLedger.Fail(CoreErrorCode.NotAuthorized,"当前战斗主体不匹配。");
        if(move!=PhysicalMove.Shuffle && input.Source==CardZone.Hand)
        {
            var item=ControlById(input.InstanceId);
            if(item==null || item.hasDone || item.Tags.Contains("Froze"))
                return CostLedger.Fail(CoreErrorCode.Conflict,"该手牌已失效、已处理或被冻结。");
        }
        return CostLedger.Ok();
    }

    public void ApplyMove(PhysicalMove move,CardMoveInput input)
    {
        // The native paths own DropScript, NoCard, shuffle dice/events, animations and physical slot rebinding.
        switch(move)
        {
            case PhysicalMove.Shuffle: FightCardManager.Instance.RandomIndex(); break;
            case PhysicalMove.Discard:
                var item=ControlById(input.InstanceId)??throw new InvalidOperationException("原手牌已离开。");
                item.ThrowCard();
                break;
            case PhysicalMove.Burn:
                if(!BurnEncounterCard(input.InstanceId,input.Source))
                    throw new InvalidOperationException("无法确认焚毁后的原件去向，请按原操作核对。");
                break;
            default: throw new ArgumentOutOfRangeException(nameof(move));
        }
    }
}
