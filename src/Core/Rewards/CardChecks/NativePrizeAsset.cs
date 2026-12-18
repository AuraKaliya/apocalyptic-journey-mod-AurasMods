using System;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Rewards;

internal static class NativePrizeAsset
{
    internal static string Stamp(string order,string player,string save,DataType type,string definition,string physical) =>
        AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{order,player,save,type.ToString(),definition,physical}));

    internal static DataConfig New(DataType type,string definition,string physical)
    {
        if(type!=DataType.Card&&type!=DataType.Relic&&type!=DataType.Bless||string.IsNullOrEmpty(definition)||string.IsNullOrEmpty(physical))
            throw new InvalidDataException("原生永久资产身份无效。");
        if(GameConfigManager.Instance.AllowedRow(type,definition)==null)throw new InvalidOperationException("原奖励内容不可用。");
        var item=new DataConfig(definition,type);
        if(!item.data.TryGetValue("Id",out var id)||id!=definition)throw new InvalidDataException("原生奖励来源已不可用。");
        item.Vars["InstanceID"]=physical;
        return item;
    }

    internal static string? Locate(RoleTable owner,DataType type,string physical,string definition)
    {
        var names=Names(type);
        var locations=type==DataType.Card?new[]{owner.cardList,owner.UnCardList}:
            type==DataType.Bless?new[]{owner.blessingConfigs}:new[]{owner.relicList,owner.WithoutArmedRelicList};
        string? result=null;
        for(int i=0;i<locations.Length;i++)
            foreach(var item in locations[i].Where(x=>x?.InstanceID==physical))
            {
                if(result!=null||item.Type!=type||!item.data.TryGetValue("Id",out var id)||id!=definition)
                    throw new InvalidDataException("真实角色中的奖励物理编号重复或来源不同。");
                result=names[i];
            }
        return result;
    }

    internal static string? Locate(JToken role,DataType type,string physical,string definition)
    {
        string? result=null;
        foreach(string name in Names(type))
        {
            if(role[name] is not JArray items)throw new InvalidDataException("原存档缺少永久库存。");
            foreach(var item in items.Where(x=>(string?)x["Vars"]?["InstanceID"]==physical))
            {
                if(result!=null||(string?)item["Vars"]?["Id"]!=definition)
                    throw new InvalidDataException("原存档中的奖励物理编号重复或来源不同。");
                result=name;
            }
        }
        return result;
    }

    private static string[] Names(DataType type)=>type switch
    {
        DataType.Card=>new[]{"cardList","UnCardList"},
        DataType.Relic=>new[]{"relicList","WithoutArmedRelicList"},
        DataType.Bless=>new[]{"blessingConfigs"},
        _=>throw new InvalidDataException("此奖励没有对应永久库存。")
    };
}
