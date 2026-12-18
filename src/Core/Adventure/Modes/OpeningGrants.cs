using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private const string PendingGrant="Aura.Core.Ordinary.Acquire";
    private static void SetPersonalRelics(RoleTable role,string identity,IReadOnlyList<string> definitions)
    {
        const int equippedSlots=OpeningEquipment.EquippedSlots;
        string stamp=identity+"/Relics";
        var held=role.WithoutArmedRelicList.Where(r=>r.Vars.TryGetValue(Grant,out var origin)&&origin==stamp).ToArray();
        if(role.relicList.Select(r=>r.data["Id"]).SequenceEqual(definitions.Take(equippedSlots))&&
            held.Select(r=>r.data["Id"]).SequenceEqual(definitions.Skip(equippedSlots)))return;
        var incoming=definitions.Select(id=>new DataConfig(id,DataType.Relic)).ToArray();
        role.relicList.Clear();
        foreach(var prior in held)role.WithoutArmedRelicList.Remove(prior);
        for(int i=0;i<incoming.Length;i++)
        {
            var relic=incoming[i];relic.Vars[Grant]=stamp;relic.Vars[PendingGrant]=identity;
            (i<equippedSlots?role.relicList:role.WithoutArmedRelicList).Add(relic);
        }
    }
    // The server receives deserialized, unobserved role tables. Run the game's acquisition listeners on the local physical instances.
    private static void CompletePersonalGrants(RoleTable role)
    {
        if(!role.SpecialVarMap.TryGetValue(Signature,out var identity)||role.SpecialVarMap.TryGetValue("Aura.Core.StartReused",out var used)&&used=="1")return;
        role.Listen();
        void Acquire(ObservableCollection<DataConfig> rows,bool relic=false)
        {
            foreach(var item in rows.Where(i=>i.Vars.TryGetValue(PendingGrant,out var mark)&&mark==identity).ToArray())
            {
                if(!relic||!role.relicOwnSc.ContainsKey(item.InstanceID))
                {
                    int index=rows.IndexOf(item);rows.RemoveAt(index);rows.Insert(index,item);
                }
                item.Vars.Remove(PendingGrant);
            }
        }
        Acquire(role.blessingConfigs);Acquire(role.relicList,true);Acquire(role.WithoutArmedRelicList,true);Acquire(role.cardList);
    }
}
