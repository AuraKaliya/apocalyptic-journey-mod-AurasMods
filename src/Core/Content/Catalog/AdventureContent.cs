using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Content.Catalog;

internal sealed partial class ContentCatalog
{
    internal readonly AdventureInventory AdventureContent=new();
}

internal sealed class AdventureInventory
{
    private readonly Dictionary<SessionAccess,HashSet<string>> rules=new();

    internal Result<Unit> Register(SessionAccess owner,IEnumerable<string> blessings)
    {
        var guard=owner.CheckControl();
        if(!guard.IsSuccess)return Result<Unit>.Failure(guard.Error);
        bool Own(string value)=>!string.IsNullOrEmpty(value)&&value.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)&&
            value.Length<=180&&!value.Any(char.IsControl);
        if(blessings==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing adventure content declaration.");
        var grants=new HashSet<string>(blessings,StringComparer.Ordinal);
        if(!grants.All(Own))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"只能声明本来源的内容。");
        if(rules.TryGetValue(owner,out var old))
        {
            if(!old.SetEquals(grants))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前会话已有另一份冒险内容声明。");
        }
        else {rules.Add(owner,grants);owner.OnClose(()=>rules.Remove(owner));}
        return Result<Unit>.Success(Unit.Value);
    }

    internal static string? Id(DataConfig item)
    {
        if(item?.data!=null&&item.data.TryGetValue("Id",out var id)&&!string.IsNullOrEmpty(id))return id;
        return item?.Vars!=null&&item.Vars.TryGetValue("Id",out var stored)?stored:null;
    }
    internal void Reconcile(RoleTable role)
    {
        if(role?.blessingConfigs==null)return;
        foreach(var id in rules.Where(r=>r.Key.IsActive).SelectMany(r=>r.Value).Distinct(StringComparer.Ordinal))
            if(!role.blessingConfigs.Any(item=>Id(item)==id)&&GameConfigManager.Instance?.DataConfigCache?.TryGetValue(id,out var card)==true&&card.Type==DataType.Bless)
                role.blessingConfigs.Add(new DataConfig(id,DataType.Bless));
    }
}
