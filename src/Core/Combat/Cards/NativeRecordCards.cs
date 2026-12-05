using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Cards;

internal sealed partial class CombatCardService
{
    internal string RecordDataRoot=>dataRoot;
}

internal sealed partial class NativeCombatCards
{
    internal Dictionary<string,DataConfig> OriginalBattleCards(OwnerRef player)
    {
        var board=Read(player);
        var result=new Dictionary<string,DataConfig>(StringComparer.Ordinal);
        foreach(var row in board.Cards.Where(r=>r.Zone!=CardZone.Removed))if(known.TryGetValue(row.Id,out var data))result[row.Id]=data;
        foreach(var original in roster)if(!removedInstances.ContainsKey(original.Id))result[original.Id]=original.Data;
        return result;
    }
    internal string? RecordPileId(int pile,int index)=>pile==0?PileId(CardZone.DrawPile,index):pile==1?PileId(CardZone.Discard,index):
        pile==2&&index>=0&&index<roster.Count?roster[index].Id:null;
    internal string QueuedRecordId(DataConfig data)=>Incoming(data);
    internal void ReplaceRecordSlot(IList<DataConfig> list,int pile,int index,string id,DataConfig next)
    {
        void Apply()=>list[index]=next;
        if(pile==0||pile==1)WithSupply(id,Apply);else Apply();
        if(pile==2&&index<roster.Count)roster[index]=new Slot{Id=id,Data=next};
        identities[next]=id;known[id]=next;
    }
    internal void ReplaceRecordControl(CardItem item,string id,DataConfig next)
    {
        if(item==null||ControlId(item)!=id)throw new InvalidOperationException("The original physical hand binding changed.");
        var rebound=item.TransformToConfiguredType(next);
        if(rebound==null||!ReferenceEquals(rebound.dataConfig,next))throw new InvalidOperationException("The native hand transform did not bind its original slot.");
        bindings[rebound.gameObject]=id;identities[next]=id;known[id]=next;
    }
    internal void RememberRecordQueue(string id,DataConfig next){queuedIds[next]=id;identities[next]=id;known[id]=next;}
}
