using System;
using System.Globalization;
using System.IO;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Wallets;

/// <summary>One physical personal wallet operation. Its original marker survives subsequent unrelated changes in truth.</summary>
internal readonly struct ProfileTruthDebit
{
    private readonly string id,person,field;
    private readonly int price;
    internal ProfileTruthDebit(string id,string person,string field,int price)
    {this.id=id;this.person=person;this.field=field;this.price=price;}
    private string Seal(int before,int after)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{id,person,before,after}));
    internal bool ReadStamp(string stamp,out int before,out int after)
    {
        before=after=-1;var p=stamp.Split('/');
        return p.Length==3&&int.TryParse(p[0],NumberStyles.None,CultureInfo.InvariantCulture,out before)&&
            int.TryParse(p[1],NumberStyles.None,CultureInfo.InvariantCulture,out after)&&before>=price&&before-price==after&&p[2]==Seal(before,after);
    }
    internal string Apply(GameRuntimeData profile,out int before,out int after,Action<string>? onSealed=null,Func<bool>? canStart=null)
    {
        before=after=-1;
        if(profile==null||profile.PlayerId!=person||price<0)throw new InvalidDataException("付款人与原账单不符。");
        var disk=WalletNative.ReadProfile(profile);
        string operationField=field;
        var saved=WalletNative.Marker(disk.Data["Variables"],operationField);
        profile.Variables.TryGetValue(operationField,out var live);
        // A previous debit may have saved the wallet but failed to admit its native notification.
        // Purchases requiring a separate witness only enter this path while that witness is missing.
        if(price>0&&onSealed!=null&&(saved!=null||live!=null))
            throw new InvalidDataException("原钱包印记存在，首个真理通知的独立见证缺失。须保留原件对账。");
        if(saved!=null)
        {
            if(saved!=live||!ReadStamp(saved,out before,out after))throw new InvalidDataException("已落盘的原钱包回执不可核对。");
            return saved;
        }
        if(live!=null)
        {
            if(!ReadStamp(live,out before,out after)||(int)profile.Truth!=after||WalletNative.ProfileTruth(disk)!=before)
                throw new InvalidDataException("个人钱包的原标记与实值未能核对。");
            profile.Save();
            if(WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],operationField)!=live)
                throw new InvalidDataException("等待原个人钱包完成保存。");
            return live;
        }
        int balance=profile.Truth;
        if(balance<0||balance!=WalletNative.ProfileTruth(disk))throw new InvalidDataException("个人真理余额与实际存档不一致。");
        // Only the first debit needs live merchandise. A sealed payment always resends its original receipt.
        if(canStart!=null&&!canStart())return "";
        if(balance<price)return "";
        int remaining=balance-price;
        string stamp=balance.ToString(CultureInfo.InvariantCulture)+"/"+remaining.ToString(CultureInfo.InvariantCulture)+"/"+Seal(balance,remaining);
        void Save(int observed)
        {
            if(observed!=remaining)throw new InvalidDataException("原钱包扣款数额发生改变。");
            profile.Variables[operationField]=stamp;
            try{profile.Save();}
            catch{if(WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],operationField)!=stamp)throw;}
            if(onSealed!=null)
            {
                if(WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],operationField)!=stamp)
                    throw new InvalidDataException("原钱包通知尚未取得可核磁盘印记。");
                onSealed(stamp);
            }
        }
        if(price==0)Save(balance);else WalletTruthCapture.Apply(profile,remaining,Save);
        if(WalletNative.Marker(WalletNative.ReadProfile(profile).Data["Variables"],operationField)!=stamp)
            throw new InvalidDataException("等待原个人钱包的实付记录。");
        before=balance;after=remaining;return stamp;
    }
}
