using System;
using System.Collections.Generic;
using Aura.Core.State.Files;
using Newtonsoft.Json;

namespace Aura.Core.Workshop;

/// <summary>The same durable account write owns both the physical copy and its receipt.
/// Moving or consuming the card later must not cause recovery to grant a second one.</summary>
internal interface IWorkshopWarehouse
{
    IReadOnlyDictionary<string, string> Variables(string author);
    void Deposit(string author, string nativeId, string receipt, string value);
}

internal sealed class NativeWorkshopWarehouse : IWorkshopWarehouse
{
    private static GameRuntimeData Account(string author)
    {
        var profile = GameRuntimeData.Instance;
        if (profile == null || profile.PlayerId != author || profile.Variables == null || profile.CardData == null)
            throw new InvalidOperationException("请先载入制作者的账号仓库。");
        return profile;
    }

    public IReadOnlyDictionary<string, string> Variables(string author) => Account(author).Variables;

    public void Deposit(string author, string nativeId, string receipt, string value)
    {
        var profile = Account(author);
        // ProjectCard has already compiled the typed graph against this host. The native constructor
        // copies the compiled delegates and assigns a fresh InstanceID for every intentional copy.
        var card = new DataConfig(nativeId, DataType.Card);
        if (card.data["Id"] != nativeId || card.Type != DataType.Card || card.data["PackBelong"] != WorkFormat.HistoryPack)
            throw new InvalidOperationException("成品卡牌的原生定义发生变化。");
        // RestoreData/ReSetVars may run before mod definitions become available on a fresh launch.
        card.Vars["RawData"] = Convert.ToBase64String(GZip.CompressString(JsonConvert.SerializeObject(card.data)));
        if (!ReferenceEquals(profile, Account(author)) || !profile.Variables.TryAdd(receipt, value))
            throw new InvalidOperationException("仓库或制作记录已变化，请返回后重试。");
        try
        {
            profile.CardData.Add(card);
            NativeProfileFile.Replace(profile);
        }
        catch
        {
            profile.CardData.RemoveAll(item => ReferenceEquals(item, card));
            profile.Variables.Remove(receipt);
            throw;
        }
    }
}
