using System.IO;
using Aura.Foundation.Storage;

namespace Aura.Core.Shop;

// The owner decides once, before sending the first refusal. Replaying an old
// AwaitingTruth projection must never turn a refusal into a second debit attempt.
internal sealed class MarketDecline
{
    private readonly string path,identity;
    internal MarketDecline(string root,MarketOrder order)
    {
        identity=MarketSale.Hash(order.Save,order.Player,order.Profile,order.Id);
        path=Path.Combine(root,"Declined",identity.Substring(0,30)+".txt");
    }
    internal string Read()
    {
        string value;
        try{value=AtomicFileStore.ReadUtf8(File.ReadAllBytes(path));}
        catch(FileNotFoundException){return "";}
        catch(DirectoryNotFoundException){return "";}
        foreach(string reason in new[]{"insufficient","no-space","withdrawn"})
            if(value==identity+"\n"+reason)return reason;
        throw new InvalidDataException("本次未付款记录待核对，请保留原单。");
    }
    internal string Keep(string reason)
    {
        string previous=Read();
        if(previous!="")return previous;
        if(reason is not ("insufficient" or "no-space" or "withdrawn"))
            throw new InvalidDataException("无法确认未付款原因。");
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(identity+"\n"+reason));
        if(Read()!=reason)throw new InvalidDataException("等待未付款记录保存。");
        return reason;
    }
}
