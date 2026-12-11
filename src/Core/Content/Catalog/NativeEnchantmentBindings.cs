using System;
using System.Linq;
using Witch.Core;

namespace Aura.Core;

// Mapping-only paths are intentionally separate from shop script execution. Reconciliation
// must never replay a purchase or run an unload script on a card being transferred.
internal static class NativeEnchantmentBindings
{
    internal static void Attach(RoleTable role,string instance,DataConfig enchantment)
    {
        if(string.IsNullOrEmpty(instance)||enchantment==null)throw new InvalidOperationException("缺少附魔或原件身份。");
        role.enchasedDict.Add(instance,enchantment);
    }

    internal static void Purchase(RoleTable role,IDataConfig card,DataConfig enchantment)
    {
        var tag=enchantment.Vars["Tag"].Replace(" ","");
        var old=card.Vars["Tag"];
        Attach(role,card.InstanceID,enchantment);
        card.Vars["Tag"]=old+","+tag;
        enchantment.scriptExecutor.RunScript("LoadScript");
    }

    internal static void RestoreMapping(RoleTable role,string instance,DataConfig enchantment)=>
        role.enchasedDict[instance]=enchantment;

    internal static void ForgetMapping(RoleTable role,string instance)=>role.enchasedDict.Remove(instance);

    internal static void ReleaseTemporary(RoleTable role,string instance,DataConfig expected)
    {
        if(role.enchasedDict.TryGetValue(instance,out var actual) && ReferenceEquals(actual,expected) &&
            !role.cardList.Concat(role.UnCardList).Any(c=>c.InstanceID==instance))ForgetMapping(role,instance);
    }
}
