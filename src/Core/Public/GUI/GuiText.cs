using System;

namespace Aura.Core.Api.GUI;

/// <summary>Local display text. The identifier and any gameplay data are independent of the selected language.</summary>
public sealed class GuiText : IEquatable<GuiText>
{
    public string Chinese {get;}
    public string Traditional {get;}
    public string English {get;}
    public string Japanese {get;}
    public GuiText(string chinese,string traditional,string english,string japanese)
    {
        Chinese=chinese;Traditional=traditional;English=english;Japanese=japanese;
    }
    public string Resolve(string? language)
    {
        if(string.IsNullOrEmpty(language))return Chinese;
        if(language!.StartsWith("ja",StringComparison.OrdinalIgnoreCase))return Japanese;
        if(language.StartsWith("en",StringComparison.OrdinalIgnoreCase))return English;
        if(language.IndexOf("Hant",StringComparison.OrdinalIgnoreCase)>=0||
           language.EndsWith("-TW",StringComparison.OrdinalIgnoreCase)||language.EndsWith("-HK",StringComparison.OrdinalIgnoreCase))return Traditional;
        return language.StartsWith("zh",StringComparison.OrdinalIgnoreCase)?Chinese:English;
    }
    public bool Equals(GuiText? value)=>value!=null&&Chinese==value.Chinese&&Traditional==value.Traditional&&English==value.English&&Japanese==value.Japanese;
    public override bool Equals(object? value)=>Equals(value as GuiText);
    public override int GetHashCode()=>Chinese?.GetHashCode()??0;
}
