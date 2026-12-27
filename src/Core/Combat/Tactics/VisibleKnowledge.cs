using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

// Text available to this action's perspective. Do not evaluate Lua, interpolation, scripts or dynamic getters.
internal static class VisibleKnowledge
{
    private static readonly Regex Markup=new(@"<[^<>]{0,180}>",RegexOptions.CultureInvariant);
    private static readonly Regex Slot=new(@"\{([^{}\r\n]{1,160})\}",RegexOptions.CultureInvariant);
    private static readonly Regex Link=new(@"^[a-zA-Z][A-Za-z0-9_]{1,127}$",RegexOptions.CultureInvariant);
    private static readonly Regex Number=new(@"^[+-]?[0-9]{1,10}(?:\.[0-9]{1,5})?(?:[%％]|[xX×*][0-9]{1,4})?$",RegexOptions.CultureInvariant);
    internal static string[] Numbers(Func<string,string?> read)
    {
        // LocalizeEx maps {0} to DesVal1. Only copy numeric display values, never the Vars bag.
        var values=new string[8];
        for(int i=0;i<values.Length;i++)
        {
            string value=read("DesVal"+(i+1))??"";
            value=value.Length<=180?Markup.Replace(value,"").Trim():"";
            values[i]=Number.IsMatch(value)?value:"";
        }
        return values;
    }
    internal static string Plain(string? raw,Func<string,string> label,string[]? values=null)
    {
        if(string.IsNullOrWhiteSpace(raw))return "";
        var text=Markup.Replace(raw!.Substring(0,Math.Min(raw.Length,1500)),"");
        text=Slot.Replace(text,match=>
        {
            var token=match.Groups[1].Value;
            if(token=="stack")return "当前层数";
            if(int.TryParse(token,out int index))
                return values!=null&&index>=0&&index<values.Length&&values[index].Length>0?values[index]:"牌面数值";
            if(token.StartsWith("stack",StringComparison.Ordinal))return "按当前层数计算";
            var name=Link.IsMatch(token)?label(token):"";
            return name.Length>0?"【"+name+"】":"相关效果";
        });
        text=Regex.Replace(text,@"\s+"," ").Trim();
        if(text.Length>600)text=text.Substring(0,599)+"…";
        return text.Replace("<","＜").Replace(">","＞").Replace("{","").Replace("}","");
    }

    internal static string Describe(CardRule program,Func<string,string> name)
    {
        var terms=new List<string>();
        foreach(var e in program.Effects)
        {
            string target=e.Group switch
            {
                SimGroup.Enemies=>"全体敌人",SimGroup.Allies=>"己方全体",SimGroup.OtherAllies=>"其他友方",
                SimGroup.All=>"全场",SimGroup.Others=>"除自身外的所有单位",
                _=>e.Target==SimulationTarget.Self?"自身":e.Target==SimulationTarget.RandomEnemy?"随机敌人":"所选目标"
            };
            var amount=e.Scale switch
            {
                SimScale.MaxHealth=>"自身生命上限的 1/"+e.Divisor,
                SimScale.MissingHealth=>"自身已损生命的 1/"+e.Divisor,
                _=>e.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            string verb=e.Kind switch
            {
                SimEffectKind.Damage=>"普通伤害",SimEffectKind.TrueDamage=>"真实伤害",SimEffectKind.Dot=>"异常伤害",
                SimEffectKind.Heal=>"回复生命",SimEffectKind.Shield=>"获得护盾",SimEffectKind.Power=>"魔能变化",
                SimEffectKind.SetPower=>"魔能设为",SimEffectKind.Stack=>"获得"+name(e.Status),_=>"状态变化"
            };
            terms.Add(target+" · "+verb+" "+amount);
        }
        if(terms.Count==0)return "";
        string chain=terms.Distinct().Count()==1&&terms.Count>1?terms[0]+"，连续 "+terms.Count+" 次":
            string.Join("，随后",terms.Take(6))+(terms.Count>6?"，还有后续步骤":"");
        return chain+"。"+(program.Repeats!=1?"本次使用次数 "+program.Repeats+"。":"")+"数值为基础值，实际结算受状态影响。";
    }

    internal static string Status(string id)=>id switch
    {
        "buff_burn"=>"最多 49 层。回合开始按当时的生命和层数造成异常伤害。附加灼烧本身不等于立刻扣血。",
        "buff_keenedge"=>"每层使普通攻击的基础加值增加 1，影响每一击。真实和异常伤害另算。",
        "buff_weak"=>"每层使普通攻击的基础加值减少 1。",
        "buff_resilient"=>"每层使承受的普通伤害基础值减少 1，之后再乘受伤倍率。",
        "buff_vulnerability"=>"每层提高 10% 受伤倍率。先施加、再攻击会影响本次伤害。",
        "buff_impregnable"=>"每层降低 10% 受伤倍率，最多 8 层。",
        "buff_degrade"=>"每层降低 10% 普通伤害倍率，最多 6 层。",
        "buff_elements"=>"每次打出一张牌，在该牌全部重复效果结束后，按当时元素层数的两倍获得超凡。可先检查无负面效果的零费牌，再安排能享受增伤的攻击。",
        "buff_extraordinary"=>"每层提供 1% 基础增伤，获得前已结算的伤害不会重算。",
        "buff_toxin"=>"回合结束时按层数受到异常伤害。刚施加时不扣生命。",
        "buff_evergreen"=>"回合开始按层数回复生命，实际回复受治疗修正和生命上限影响。",
        "buff_rebirth"=>"死亡时至少 30 层才可能触发重生。还要检查复活限制，不能把致死伤害当成确定击杀。",
        "buff_cycle"=>"洗牌后按层数获得魔能。当前魔能不能提前计入这笔收益。",
        "buff_SpellNextPower2Draw2"=>"下个自己的回合开始，每层回复 2 魔能并抽 2 张牌。抽到的牌仍然未知。",
        _=>""
    };
}

internal sealed partial class TacticalService
{
    internal Func<DataType,string,string>? ContentSource,SourceProvider;
    private string Provider(DataType kind,string id)
    {
        string owner=Knowledge.Provider(id);
        if(owner.Length==0)owner=SourceProvider?.Invoke(kind,id)??"";
        return owner.Length==0?SourceProvider==null?"Game":"Unknown":owner;
    }
    private void TrackEntry(TacticalFrame f,string line,DataType kind,string id)
    {
        var owner=Provider(kind,id);
        f.Providers[line]=owner;
        f.Objects.Add(kind+":"+id);
    }
    private void ReadVisibleKnowledge(TacticalFrame f)
    {
        var rules=(BattleRules)f.State.Boundary;
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var related=new HashSet<string>(StringComparer.Ordinal);
        string Resolve(string id)
        {
            if(related.Contains(id))return f.Label(id);
            if(related.Count>=32)return "";
            string title=Knowledge.Lookup(id)?.Title??"";
            if(title.Length==0&&simulations.HasNativeSource)
                title=GameConfigManager.Instance.AllowedRow(DataType.Buff,id)?.Localize("Name")??"";
            if(title.Length>0){related.Add(id);f.Labels[id]=title;}
            return title;
        }
        string Source(DataType kind,string id)=>ContentSource?.Invoke(kind,id)??"游戏基础";
        void Read(string id,DataType kind,string fallback,CardRule? program=null,VisibleHandCard? card=null)
        {
            if(string.IsNullOrEmpty(id))return;
            var entry=Knowledge.Lookup(id);
            if(!seen.Add(id)&&card==null)return;
            string scope=card!=null?"手牌 "+f.Slot(card.InstanceId):kind==DataType.Buff?"状态":"技能";
            var row=simulations.HasNativeSource?GameConfigManager.Instance.AllowedRow(kind,id):null;
            string title=entry?.Title??(fallback.Length>0?fallback:row?.Localize("Name")??"");
            if(title.Length>0)f.Labels[id]=title;
            if(entry!=null)
            {
                var registered=scope+" · "+Knowledge.Describe(id);
                f.Entries.Add(registered);TrackEntry(f,registered,kind,id);
                if(entry.Resource.Length>0&&related.Count<32)related.Add(entry.Resource);
                return;
            }
            if(title.Length==0)return;
            string detail=kind==DataType.Buff?VisibleKnowledge.Status(id):"";
            if(program!=null&&program.Gap==null&&program.Effects.Length>0)
                detail=VisibleKnowledge.Describe(program,s=>Resolve(s) is {Length:>0} name?name:"状态");
            if(detail.Length==0&&row!=null&&row.ContainsKey("Description"))
            {
                string[]? values=null;
                if(card!=null)f.Numbers.TryGetValue(card.InstanceId,out values);
                detail=VisibleKnowledge.Plain(row.Localize("Description"),Resolve,values);
                if(detail.Length>0&&values!=null&&values.Any(n=>n.Length>0))detail+="（当前牌面，目标或状态改变后需重看）";
            }
            string text=scope+" · "+title+" · "+Source(kind,id)+"\n"+detail;
            if(detail.Length>0&&!f.Entries.Contains(text)){f.Entries.Add(text);TrackEntry(f,text,kind,id);}
        }
        foreach(var card in f.State.Hand)
        {
            var rule=rules.Cards[card.InstanceId];
            if(rule.Forecast!=null)
                foreach(var op in rule.Forecast.Effects)
                    foreach(string key in new[]{op.Status,op.SourceStatus,op.SecondStatus})
                        if(key.Length>0)Resolve(key);
            Read(card.DefinitionId,DataType.Card,card.Name,rule,card);
        }
        foreach(var id in f.Clock.Keys)
        {
            if(f.Skills.TryGetValue(id,out var s)&&!f.Facts.ContainsKey(id)&&s.Text.Length>0)
            {
                string text="技能 · "+s.Name+" · "+Source(DataType.Card,id)+"\n"+s.Text;
                f.Entries.Add(text);TrackEntry(f,text,DataType.Card,id);
            }
            else Read(id,DataType.Card,f.Label(id));
        }
        foreach(var id in f.State.Units.Where(x=>x.Active).SelectMany(u=>u.Buffs).Select(x=>x.Id))Read(id,DataType.Buff,f.Label(id));
        if(StatusMath.Level(f.Actor,"buff_elements")>0)Resolve("buff_extraordinary");
        foreach(var id in related.ToArray())Read(id,DataType.Buff,f.Label(id));
    }
}
