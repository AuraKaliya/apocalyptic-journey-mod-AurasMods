using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat;

namespace Aura.Core.Simulation;

// Parse a closed set of literal host operations. No script, delegate, reflection or game RNG is invoked.
internal sealed partial class CardRule
{
    internal const string Deferred="延迟牌将在时锁触发时结算。";
    private static readonly Regex Call=new(@"^(?:self[:.])?(?<fn>[A-Za-z]+)\((?<arg>.*)\)$",RegexOptions.CultureInvariant);
    private static readonly Regex Loop=new(@"^for\(inti=0;i<([1-9][0-9]?);i\+\+\)$",RegexOptions.CultureInvariant);
    private static readonly Regex Level=new(@"^(?:DataId\.(\w+)|""(\w+)""|'(\w+)'),(?<quote>[""'])([0-9]+)\k<quote>$",RegexOptions.CultureInvariant);
    private static readonly Regex Scalar=new(@"^\(\(Self\.MaxHp(?<missing>-Self\.CurHp)?\)/(?<divisor>[1-9][0-9]?)\)\.ToString\(\)$",RegexOptions.CultureInvariant);

    internal static CardRule Read(string script,SimulationTarget defaultTarget,bool retain,int repeats,string? boundary,
        string? enchantment=null,bool allFriends=false,Func<string,int>? statusLimit=null)
    {
        if(script.Length>32768)return new CardRule("",retain,repeats,Array.Empty<SimEffect>(),"脚本超出试算读取上限。",affected:ExtraTargets.All);
        var effects=new List<SimEffect>();
        var target=defaultTarget;
        var group=SimGroup.One;
        int selection=0;
        bool needsStatusTrigger=false;
        var affected=ScriptTargets.Read(script,allFriends)|ScriptTargets.Read(enchantment,allFriends);
        CardRule Finish(string? gap)=>new(script,retain,repeats,effects,gap,affected:affected);
        if(boundary==Deferred)return Finish(Deferred);
        if(repeats is <0 or >64)return Finish("使用次数超出试算上限。");
        var tokens=ScriptTargets.Lexemes.Matches(script).Cast<Match>().Where(t=>!t.Groups["space"].Success&&!t.Groups["comment"].Success)
            .Select(t=>t.Value).ToArray();
        int index=0,operations=0;
        bool Consume(string keyword)
        {
            if(index>=tokens.Length||tokens[index]!=keyword)return false;
            index++;return true;
        }
        string ReadUntil(string end)
        {
            int start=index;
            while(index<tokens.Length&&tokens[index]!=end)index++;
            return string.Concat(tokens.Skip(start).Take(index-start));
        }
        string? Statement()
        {
            if(++operations>128)return "动作数量超过单牌试算上限。";
            string raw=ReadUntil(";");
            Consume(";");
            var call=Call.Match(raw);
            string method=call.Groups["fn"].Value,arg=call.Groups["arg"].Value;
            string Unsupported()=> "尚未支持的牌效 "+(method.Length>0?method:raw.Substring(0,Math.Min(raw.Length,32)));
            if(!call.Success)return Unsupported();
            if(method=="SetStatus")
            {
                selection++;group=SimGroup.One;
                if(!Quoted(arg))return Unsupported();
                string filter=arg.Substring(1,arg.Length-2);
                if(allFriends&&filter!="Self"&&filter!="Target")return "额外友方重定向需要现场结算。";
                switch(filter)
                {
                    case "Self":target=SimulationTarget.Self;break;
                    case "Target":target=SimulationTarget.Selected;break;
                    case "AllRandomTarget":case "AllRandomTarget1":target=SimulationTarget.RandomEnemy;break;
                    case "AllTarget":group=SimGroup.Enemies;break;
                    case "AllFriends":group=SimGroup.Allies;break;
                    case "AllFriendsExSelf":group=SimGroup.OtherAllies;break;
                    case "All":group=SimGroup.All;break;
                    case "AllExSelf":group=SimGroup.Others;break;
                    default:return "尚未支持的目标范围 "+filter;
                }
                return null;
            }
            if(method=="DrawCount")return "抽牌后需要新出现的实牌，试算不会读取牌序。";
            if(method=="AddBuff")
            {
                var level=Level.Match(arg);
                if(!level.Success||!int.TryParse(level.Groups[4].Value,out int stacks)||stacks<=0)return Unsupported();
                string status=level.Groups[1].Value+level.Groups[2].Value+level.Groups[3].Value;
                int cap=statusLimit?.Invoke(status)??0;
                if(!StatusMath.Known(status)||statusLimit!=null&&!StatusMath.Supported(status,cap,0,0))
                {
                    if(cap is <1 or >1000000||StatusMath.Known(status))return "状态上限尚未核实。";
                    needsStatusTrigger=true;
                }
                effects.Add(new SimEffect(SimEffectKind.Stack,stacks,target,selection,group,status,limit:cap));return null;
            }
            string damageType="Normal";
            if(method=="Damage"&&arg.IndexOf(',') is int comma&&comma>=0)
            {
                string kind=arg.Substring(comma+1);
                if(!Quoted(kind))return Unsupported();
                damageType=kind.Substring(1,kind.Length-2);
                arg=arg.Substring(0,comma);
            }
            int amount=0,divisor=1;
            var scale=SimScale.Flat;
            if(Quoted(arg))
            {
                if(!int.TryParse(arg.Substring(1,arg.Length-2),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out amount))return Unsupported();
            }
            else if(Scalar.Match(arg) is {Success:true} formula)
            {
                scale=formula.Groups["missing"].Success?SimScale.MissingHealth:SimScale.MaxHealth;
                divisor=int.Parse(formula.Groups["divisor"].Value,CultureInfo.InvariantCulture);
            }
            else return Unsupported();
            SimEffectKind effect;
            switch(method)
            {
                case "Damage" when amount>=0:
                    if(damageType!="Normal"&&damageType!="True"&&damageType!="Dot")return Unsupported();
                    effect=damageType=="True"?SimEffectKind.TrueDamage:damageType=="Dot"?SimEffectKind.Dot:SimEffectKind.Damage;
                    break;
                case "ChangeDefence" when amount>=0:effect=SimEffectKind.Shield;break;
                case "Heal" when amount>=0:effect=SimEffectKind.Heal;break;
                case "ChangeHp" when amount!=int.MinValue:
                    effect=amount<0?SimEffectKind.Dot:SimEffectKind.Heal;amount=Math.Abs(amount);break;
                case "ChangePower":effect=SimEffectKind.Power;break;
                case "SetPower":effect=SimEffectKind.SetPower;break;
                default:return Unsupported();
            }
            effects.Add(new SimEffect(effect,amount,target,selection,group,scale:scale,divisor:divisor));
            return null;
        }
        while(index<tokens.Length)
        {
            if(Consume(";"))continue;
            if(tokens[index]!="for")
            {
                var gap=Statement();if(gap!=null)return Finish(gap);
                continue;
            }
            var match=Loop.Match(ReadUntil(")")+")");
            if(!match.Success||!Consume(")"))return Finish("循环次数或条件不能静态确认。");
            int iterations=int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
            if(iterations>32)return Finish("单个循环超出试算上限。");
            bool braces=Consume("{");int start=index;
            for(int n=0;n<iterations;n++)
            {
                index=start;
                do
                {
                    if(index>=tokens.Length)return Finish("缺少循环体。");
                    var gap=Statement();if(gap!=null)return Finish(gap);
                }while(braces&&!Consume("}"));
            }
        }
        var complete=Finish(boundary??(needsStatusTrigger?"状态触发链尚未覆盖。":null));
        if(effects.Count==0)return complete;
        // Attach a fallback only after the entire body has been recognized. Any failed statement above discards it.
        return complete.WithForecast(new ForecastProgram("当前牌面",
            "仅列直接效果，未结算被动、附魔与后续触发。",complete.Effects));
    }

    private static bool Quoted(string arg)=>arg.Length>=2&&arg[0] is '"' or '\''&&arg[arg.Length-1]==arg[0]&&
        arg.IndexOf(arg[0],1)==arg.Length-1;
}
