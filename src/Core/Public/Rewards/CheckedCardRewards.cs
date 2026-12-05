using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Rewards;

/// <summary>Checks the paid physical card's native die on its first successful effect. The recipient's enabled packs and unlocks govern relic eligibility.</summary>
public sealed class CheckedCardReward
{
    public string LocalId {get;}
    public string Version {get;}
    public string NativeCard {get;}
    public int Threshold {get;}
    public int RelicRarity {get;}
    public bool PreferUnobtained {get;}
    public IReadOnlyList<string> Excluded {get;}
    public CheckedCardReward(string localId,string version,string nativeCard,int threshold,int relicRarity,bool preferUnobtained,IEnumerable<string>? excluded=null)
    {
        LocalId=localId;Version=version;NativeCard=nativeCard;Threshold=threshold;RelicRarity=relicRarity;PreferUnobtained=preferUnobtained;
        Excluded=Array.AsReadOnly((excluded??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray());
    }
}

public sealed class CheckedRewardReceipt
{
    public string Operation {get;}
    public string OriginalPlay {get;}
    public int OriginalStep {get;}
    public int? Roll {get;}
    public string Relic {get;}
    public string Instance {get;}
    public string State {get;}
    public string Detail {get;}
    public string LastAuthorisedArea {get;}
    public long LastStoredMovement {get;}
    internal CheckedRewardReceipt(string id,string play,int step,int? roll,string relic,string instance,string state,string detail,string area,long stored)
    {Operation=id;OriginalPlay=play;OriginalStep=step;Roll=roll;Relic=relic;Instance=instance;State=state;Detail=detail;LastAuthorisedArea=area;LastStoredMovement=stored;}
}

public interface ICheckedCardRewardApi
{
    Result<Revision> Register(CheckedCardReward declaration);
    Result<Revision> Update(CheckedCardReward declaration,Revision expected);
    Result<Unit> Withdraw(string localId,Revision expected);
    Result<IReadOnlyList<CheckedRewardReceipt>> ReadOwn(ScopeRef adventure);
}
