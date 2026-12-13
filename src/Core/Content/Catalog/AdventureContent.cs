using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Content.Catalog;

internal sealed partial class ContentCatalog
{
    internal readonly AdventureInventory AdventureContent=new();
}

// The original role owns both the archived instances and the fixed blessings. Missing providers
// do not authorize removal. Only explicitly retired identities leave the two playable inventories.
internal sealed class AdventureInventory
{
    private readonly Dictionary<SessionAccess,(HashSet<string> Cards,HashSet<string> Blessings)> rules=new();

    internal Result<Unit> Register(SessionAccess owner,IEnumerable<string> retired,IEnumerable<string> blessings)
    {
        var guard=owner.CheckControl();
        if(!guard.IsSuccess)return Result<Unit>.Failure(guard.Error);
        bool Own(string value)=>!string.IsNullOrEmpty(value)&&value.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)&&
            value.Length<=180&&!value.Any(char.IsControl);
        if(retired==null||blessings==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing adventure content declaration.");
        var cards=new HashSet<string>(retired,StringComparer.Ordinal);
        var grants=new HashSet<string>(blessings,StringComparer.Ordinal);
        if(!cards.All(Own)||!grants.All(Own))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"只能声明本来源的内容。");
        if(rules.TryGetValue(owner,out var old))
        {
            if(!old.Cards.SetEquals(cards)||!old.Blessings.SetEquals(grants))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前会话已有另一份冒险内容声明。");
        }
        else {rules.Add(owner,(cards,grants));owner.OnClose(()=>rules.Remove(owner));}
        return Result<Unit>.Success(Unit.Value);
    }

    internal bool Retired(string id)=>rules.Any(r=>r.Key.IsActive&&r.Value.Cards.Contains(id));
    internal static string? Id(DataConfig item)
    {
        if(item?.data!=null&&item.data.TryGetValue("Id",out var id)&&!string.IsNullOrEmpty(id))return id;
        return item?.Vars!=null&&item.Vars.TryGetValue("Id",out var stored)?stored:null;
    }
    internal void Reconcile(RoleTable role)
    {
        if(role?.SpecialVarMap==null||rules.Count==0)return;
        void Archive(IList<DataConfig> list,string zone)
        {
            if(list==null)return;
            for(int i=list.Count-1;i>=0;i--)
            {
                var card=list[i];var id=Id(card);
                if(id==null||!Retired(id))continue;
                var instance=card.Vars?.GetValueOrDefault("InstanceID","");
                DataConfig? enchant=null;
                if(!string.IsNullOrEmpty(instance))role.enchasedDict?.TryGetValue(instance,out enchant);
                var copy=JsonConvert.SerializeObject(new {id,instance,zone,index=i,vars=card.Vars,fields=card.data,
                    enchantment=enchant==null?null:new {id=Id(enchant),vars=enchant.Vars,fields=enchant.data}});
                var key="Aura.Core.RetiredCard/"+Aura.Foundation.Storage.AtomicFileStore.Key(copy);
                role.SpecialVarMap[key]=copy;
                list.RemoveAt(i);
                if(enchant!=null&&!string.IsNullOrEmpty(instance))role.enchasedDict?.Remove(instance);
            }
        }
        Archive(role.cardList,"deck");Archive(role.UnCardList,"reserve");
        if(role.blessingConfigs==null)return;
        foreach(var id in rules.Where(r=>r.Key.IsActive).SelectMany(r=>r.Value.Blessings).Distinct(StringComparer.Ordinal))
            if(!role.blessingConfigs.Any(item=>Id(item)==id)&&GameConfigManager.Instance?.DataConfigCache?.TryGetValue(id,out var card)==true&&card.Type==DataType.Bless)
                role.blessingConfigs.Add(new DataConfig(id,DataType.Bless));
    }
}
