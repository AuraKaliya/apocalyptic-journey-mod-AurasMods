using System;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;
namespace Aura.Core.Presentation;

internal sealed class SkillHint
{
    private readonly string id;
    private SkillItem? skill;
    private KeywordDisplay? tip;
    private string suffix="";
    private float retry;
    internal string Value="";
    internal SkillHint(string id)=>this.id=id;
    private bool Matches(SkillItem item)=>item!=null&&item.isActiveAndEnabled&&item.dataConfig?.data!=null&&
        item.dataConfig.data.TryGetValue("Id",out var key)&&key==id;
    internal void Refresh(FightUI page)
    {
        if(Value.Length==0){Clear();return;}
        if(skill==null||tip==null||!skill.transform.IsChildOf(page.transform)||!Matches(skill))
        {
            Clear();
            if(Time.unscaledTime<retry)return;
            retry=Time.unscaledTime+1;
            foreach(var candidate in page.GetComponentsInChildren<SkillItem>(true))
                if(Matches(candidate)){skill=candidate;tip=candidate.GetComponent<KeywordDisplay>();break;}
        }
        if(tip==null||string.IsNullOrEmpty(tip.text))return;
        if(suffix==Value&&tip.text.EndsWith(suffix,StringComparison.Ordinal))return;
        RemoveSuffix();suffix=Value;tip.text+=suffix;
    }
    private void RemoveSuffix()
    {
        if(tip!=null&&suffix.Length!=0&&tip.text?.EndsWith(suffix,StringComparison.Ordinal)==true)
            tip.text=tip.text.Substring(0,tip.text.Length-suffix.Length);
        suffix="";
    }
    internal void Clear(){RemoveSuffix();tip=null;skill=null;}
}
