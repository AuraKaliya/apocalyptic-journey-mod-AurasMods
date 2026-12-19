using System;
using Aura.Core.Api.Content;

namespace Aura.Core.Api.Presentation;

/// <summary>Read-only display fields. No lookup of a live card, execution script, or persistent entry.</summary>
public sealed class CardProof
{
    public string Name { get; }
    public string Description { get; }
    public string Note { get; }
    public int Cost { get; }
    public int Rarity { get; }
    public bool Retain { get; }
    public bool Burnout { get; }
    public bool Targeted { get; }
    public string Icon { get; }
    public ViewBitmap? Art { get; }

    public CardTryOn? Visual {get;}
    public CardProof(string name,string description,int cost,int rarity,bool retain,bool burnout,bool targeted,string icon,ViewBitmap? art=null,string note="",CardTryOn? visual=null)
    {
        Visual=visual; Name=name??""; Description=description??""; Note=note??"";
        Cost=Math.Clamp(cost,0,99); Rarity=Math.Clamp(rarity,1,3);
        Retain=retain; Burnout=burnout; Targeted=targeted; Art=art;
        Icon=art==null && icon!=null && icon.StartsWith("Icon/",StringComparison.Ordinal) &&
             GameMedia.TryResolveAddress("game:sprite/"+icon,out _,out _) ? icon : "Icon/Card/卡面占位";
    }
}
