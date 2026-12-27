using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat;

/// <summary>Local, non-interactive hints. The host owns geometry, animation and input.</summary>
public enum BattleAnchor { Hand, Skill, Unit, EndTurn, DrawPile, DiscardPile, Relic, Status }
public enum BattleInk { Next, Later, Target, Keep, Choose, Risk, Focus }
public sealed class BattleMark
{
    public BattleAnchor Anchor {get;}
    public string Instance {get;}
    public BattleInk Ink {get;}
    public int Number {get;}
    public string LinkFrom {get;}
    public BattleMark(BattleAnchor anchor,string instance,BattleInk ink,int number=0,string linkFrom="")
    {Anchor=anchor;Instance=instance;Ink=ink;Number=number;LinkFrom=linkFrom;}
}

/// <summary>Replacing a layer retires its prior lease. Releasing an old lease never clears a newer layer.</summary>
public interface IBattleMarks
{
    Result<IDisposable> Mark(ScopeRef battle,string stateKey,IReadOnlyList<BattleMark> marks);
}
