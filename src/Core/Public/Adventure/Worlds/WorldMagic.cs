using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;

namespace Aura.Core.Api.Adventure.Worlds;

public enum WorldUnlock { Known, Shop, Relay, Win }
public enum WorldFold { Sanctuary, Reflect, Delay }

public sealed class WorldSpell
{
    public string Id {get;}
    public WorldArt Effect {get;}
    public int Strength {get;}
    public WorldUnlock Unlock {get;}
    public GuiText Name {get;}
    public GuiText Help {get;}
    public GuiText? Item {get;}
    public GuiText? Memory {get;}
    public WorldSpell(string id,WorldArt effect,int strength,WorldUnlock unlock,GuiText name,GuiText help,
        GuiText? item=null,GuiText? memory=null)
    {Id=id;Effect=effect;Strength=strength;Unlock=unlock;Name=name;Help=help;Item=item;Memory=memory;}
}

public sealed class WorldLeaf
{
    public string Id {get;}
    public WorldFold Effect {get;}
    public WorldUnlock Unlock {get;}
    public int Strength {get;}
    public string Scene {get;}
    public GuiText Name {get;}
    public GuiText Help {get;}
    public WorldLeaf(string id,WorldFold effect,int strength,WorldUnlock unlock,string scene,GuiText name,GuiText help)
    {Id=id;Effect=effect;Strength=strength;Unlock=unlock;Scene=scene;Name=name;Help=help;}
}

/// <summary>Three equipped cards. The first three entries form the starting hand, in atlas order.</summary>
public sealed class WorldMagic
{
    public string Cards {get;}
    public string Book {get;}
    public string Seal {get;}
    public int ExecutionMs {get;}
    public int EchoRadius {get;}
    public int Resonance {get;}
    public IReadOnlyList<WorldSpell> Spells {get;}
    public IReadOnlyList<WorldLeaf> Leaves {get;}
    public WorldMagic(string cards,string book,string seal,int executionMs,int echoRadius,int resonance,
        IEnumerable<WorldSpell> spells,IEnumerable<WorldLeaf> leaves)
    {
        Cards=cards;Book=book;Seal=seal;ExecutionMs=executionMs;EchoRadius=echoRadius;Resonance=resonance;
        Spells=Array.AsReadOnly(spells.ToArray());Leaves=Array.AsReadOnly(leaves.ToArray());
    }
    public WorldSpell? Spell(string id)=>Spells.FirstOrDefault(x=>x.Id==id);
    public WorldLeaf? Leaf(string id)=>Leaves.FirstOrDefault(x=>x.Id==id);
    public string[] Initial()=>Spells.Take(3).Select(s=>s.Id).ToArray();
}
