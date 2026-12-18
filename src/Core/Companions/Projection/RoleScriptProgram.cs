using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // Accept native combat expressions only when every identifier belongs to the actor surface or a declared local.
    // String contents are opaque to C# but can be status selectors, buff ids or native enum arguments.
    private static readonly Regex ScriptLexemes=new(@"(?x)
        (?<comment>//[^\n]*|/\*[\s\S]*?\*/)
        |(?<literal>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')
        |(?<id>[\p{L}_][\p{L}\p{N}_]*)
        |(?<number>\d+(?:\.\d+)?[fFdDmM]?)
        |(?<symbol>\?\.|=>|\+\+|--|==|!=|<=|>=|&&|\|\||[{}\[\]();:.,?+*/=<>&|%!-])
        |(?<space>\s+)|(?<unknown>.)",RegexOptions.CultureInvariant);
    private static readonly HashSet<string> ScriptNames=new((
        "if else for foreach while break continue return in new true false null is as var int long float double decimal string bool object "+
        "List Dictionary HashSet Array Math MathF Convert IEnumerable IStatusManager StatusManager DataId DamageType State "+
        "Vars data dataConfig self Self Target Object status dynamicVariables CurHp MaxHp Defend Attack InstanceId "+
        "buffConfig BuffId Level BuffName Type UpperBound ReducePerTurn ReducePerUse ReducePerAttacked "+
        "SetStatus SetStatusById AddDescription Damage DamageCalculate UnDamageCalucate ChangeDefence ChangeHp SetHp AddBuff RemoveBuff "+
        "GetBuff GetBuffs RemoveAllBadBuff RunImmediately ComboCheck ComboSc TagCheck AddDamageFilter SetDamageFilter RemoveDamageFilter "+
        "DrawCount ChangePower SetPower CurPowerCount GetValueOrDefault ContainsKey Contains TryGetValue IsNull IsNullOrEmpty "+
        "ToString Parse TryParse ToInt Min Max Pow Abs Ceiling Floor Round Clamp Value Count Length Where Select Any All "+
        "ToList ToArray First FirstOrDefault Last LastOrDefault Sum Distinct OrderBy OrderByDescending "+
        "GetEnumerator Add Remove get_Item set_Item using System Collections Generic Linq local then end elseif do nil and or not "+
        "tostring tonumber math min max floor ceil --").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries),StringComparer.Ordinal);
    private static bool ActorScript(string? script)
    {
        if(string.IsNullOrWhiteSpace(script))return true;
        if(script!.Length>65536)return false;
        var tokens=ScriptLexemes.Matches(script).Cast<Match>().Where(t=>!t.Groups["comment"].Success&&!t.Groups["space"].Success).ToArray();
        var locals=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<tokens.Length;i++)
        {
            var tag=tokens[i];if(tag.Groups["unknown"].Success)return false;
            if(!tag.Groups["id"].Success)continue;
            string key=tag.Value;
            if(i>0&&new[]{"var","int","long","float","double","string","bool","local"}.Contains(tokens[i-1].Value)&&
                (i<2||tokens[i-2].Value!="."))locals.Add(key);
            if(i+1<tokens.Length&&tokens[i+1].Value=="=>")locals.Add(key);
            if(ScriptNames.Contains(key))continue;
            bool member=i>0&&(tokens[i-1].Value=="."||tokens[i-1].Value=="?."||tokens[i-1].Value==":");
            if(locals.Contains(key)&&!member&&(i+1>=tokens.Length||tokens[i+1].Value!="("))continue;
            if(i>=2&&tokens[i-1].Value=="."&&(tokens[i-2].Value=="DataId"||tokens[i-2].Value=="State"||tokens[i-2].Value=="DamageType")&&
                (i+1>=tokens.Length||tokens[i+1].Value!="("))continue;
            return false;
        }
        return true;
    }
    private static bool ActorRow(IDictionary<string,string> fields)=>fields.Where(x=>x.Key.EndsWith("Script",StringComparison.Ordinal))
        .All(x=>string.IsNullOrWhiteSpace(x.Value)||new[]{"InitScript","PreUseScript","UseScript","DrawScript","DropScript"}.Contains(x.Key)&&ActorScript(x.Value));

    private static bool HasRoleScript(IDataConfig? c,string field)=>c?.data?.TryGetValue(field,out string text)==true&&!string.IsNullOrWhiteSpace(text);
    private static bool SameRoleScript(DataConfig card,string id,string digest,DataType type)
    {
        var manager=GameConfigManager.Instance;var raw=manager?.AllowedRow(type,id);
        if(raw==null||manager==null||!manager.DataConfigCache.TryGetValue(id,out var cache)||cache.Type!=type||cache.isCompiling||
            RowHash(raw)!=digest||RowHash(cache.data)!=digest||!SeatRowMatches(card,raw,digest))return false;
        var original=cache.scriptExecutor as ScriptExecutor;var live=card.scriptExecutor as ScriptExecutor;
        if(original==null||live==null)return false;
        foreach(string key in new[]{"InitScript","PreUseScript","UseScript","DrawScript","DropScript"})
        {
            if(!HasRoleScript(card,key))continue;
            if(!original.ScriptDict.TryGetValue(key,out var expected))
            {
                original.PreCompileScripts(key);
                if(!original.ScriptDict.TryGetValue(key,out expected))return false;
            }
            if(!live.ScriptDict.TryGetValue(key,out var actual))live.ScriptDict.Add(key,expected);
            else if(!Equals(expected,actual))return false;
        }
        return true;
    }
    private sealed class RoleProgramFrame
    {
        internal Func<IEnumerable<Aura.Core.Api.Combat.AutoCandidate>,Aura.Core.Api.Combat.AutoCandidate?> Decide=null!;
        internal ScriptExecutor Executor=null!;
        internal IStatusManager Actor=null!;
        internal IStatusManager[] Allies=Array.Empty<IStatusManager>(),Opponents=Array.Empty<IStatusManager>(),Selected=Array.Empty<IStatusManager>();
        internal RoleDeck Deck=null!;
        internal Func<bool> Live=null!;
        internal System.Random Random=null!;
        internal Aura.Core.Api.Combat.Cards.CardCostQuote? Price;
        internal Func<string,Aura.Core.Api.Combat.Cards.CardCostQuote>? Quote;
        internal Aura.Core.Combat.AutoEffectResult Results;
        internal string? SkippedStep;
        internal (int Gold,int Truth)[] Benefits=Array.Empty<(int,int)>();
        internal SeatCardPlan? SeatCard;
        internal Action<RoleDeckCard> Entered=null!,Obtained=null!;
        internal Action<int> Draw=null!;
        internal Func<string,bool,bool> Move=null!;
        internal Action ForceDiscard=null!;
        internal Aura.Core.Api.Hosting.ScopeRef Battle;
        internal string Action="";
        internal int EffectStep;
        internal bool NativeDispatch;
        internal Aura.Core.Combat.Careers.CareerRuleService.ActorProgram? AcceptedProgram;
        internal RoleDeckCard? Card;
    }
    private sealed class RoleOwnerPending : InvalidOperationException
    {
        internal readonly bool Entered;
        internal RoleOwnerPending(string reason,bool entered=false):base(reason){Entered=entered;}
    }
    private static void RequireRoleOwners(RoleDeckCard card,RoleProgramFrame frame,params string[] phases)
    {
        if(!frame.Live())throw new RoleOwnerPending("原职业投影或原回合已关闭。");
        if(!NativeCompanions.IsRoleWriter(frame.Actor))throw new RoleOwnerPending("该投影的原身体已经失去实际写入权。");
        frame.NativeDispatch=phases.All(phase=>NativeTargetCommands(card.Config,phase,card.CareerProgramVersion!=null)&&NativeTargetCommands(card.Enchantment,phase,false));
        var bodies=new HashSet<IStatusManager>{frame.Actor};
        foreach(var unit in frame.Selected)bodies.Add(unit);
        if(card.CareerProgramVersion!=null&&phases.Contains("UseScript")&&frame.AcceptedProgram!=null)
        {
            foreach(var group in frame.AcceptedProgram.ResultTargets)
            {
                IEnumerable<IStatusManager> required=group switch {
                    Aura.Core.Api.Combat.Careers.CareerTargets.Self=>new[]{frame.Actor},
                    Aura.Core.Api.Combat.Careers.CareerTargets.Selected=>frame.Selected,
                    Aura.Core.Api.Combat.Careers.CareerTargets.Enemies=>frame.Opponents,
                    Aura.Core.Api.Combat.Careers.CareerTargets.Allies=>frame.Allies,
                    _=>frame.Allies.Concat(frame.Opponents)};
                if(required.Any(u=>!ReferenceEquals(RoleBody(u.InstanceId),u)||!NativeCompanions.IsRoleWriter(u)))
                    throw new RoleOwnerPending("职业效果所需的即时实值由另一执行端持有。");
            }
            bodies.UnionWith(frame.Allies);bodies.UnionWith(frame.Opponents);
        }
        foreach(var config in new[]{card.Config,card.Enchantment})
        foreach(var phase in phases)
        {
            if(config==null||!config.data.TryGetValue(phase,out var code)||string.IsNullOrWhiteSpace(code))continue;
            var tokens=ScriptLexemes.Matches(code).Cast<Match>().Where(t=>!t.Groups["comment"].Success&&!t.Groups["space"].Success).ToArray();
            for(int i=0;i<tokens.Length;i++)
            {
                if(!tokens[i].Groups["id"].Success)continue;
                string name=tokens[i].Value;
                if(name=="SetStatusById"){bodies.UnionWith(frame.Allies);bodies.UnionWith(frame.Opponents);continue;}
                if(name!="SetStatus")continue;
                if(i+2>=tokens.Length||tokens[i+1].Value!="("||!tokens[i+2].Groups["literal"].Success||
                    i+3>=tokens.Length||tokens[i+3].Value!=")")
                {bodies.UnionWith(frame.Allies);bodies.UnionWith(frame.Opponents);continue;}
                string filter=tokens[i+2].Value.Trim('"','\'');
                if(filter=="Self"||filter=="Target")continue;
                if(filter.Contains("Friends"))bodies.UnionWith(frame.Allies);
                else if(filter.Contains("Target"))bodies.UnionWith(frame.Opponents);
                else{bodies.UnionWith(frame.Allies);bodies.UnionWith(frame.Opponents);}
            }
        }
        foreach(var unit in bodies)
            if(!ReferenceEquals(RoleBody(unit.InstanceId),unit)||!NativeCompanions.IsRoleWriter(unit)&&!(frame.NativeDispatch&&NativeCanRoute(unit)))
                throw new RoleOwnerPending("原受益单位由另一执行端持有或已经离场，原牌未获本机写权限："+unit.InstanceId);
    }
    // A directly written status or buff has no native cross-player receipt. Only executor commands can be routed.
    private static bool NativeTargetCommands(DataConfig? config,string phase,bool registered)
    {
        if(config==null||!config.data.TryGetValue(phase,out var code)||string.IsNullOrWhiteSpace(code))return true;
        if(registered&&phase=="UseScript"&&OwnedActorRow(config.data))return true;
        var tokens=ScriptLexemes.Matches(code).Cast<Match>().Where(t=>!t.Groups["space"].Success&&!t.Groups["comment"].Success).ToArray();
        for(int i=0;i<tokens.Length;i++)
        {
            string token=tokens[i].Value;
            if(token is "=" or "++" or "--")
            {
                if(i==0||!tokens[i-1].Groups["id"].Success||i>1&&tokens[i-2].Value is "." or "?." or ":")return false;
            }
            if(token is "set_Item" or "RemoveAllBadBuff" or "Add" or "Remove" or "SetHp" or "GetBuff" or "GetBuffs"
                or "CurHp" or "Defend" or "MaxHp" or "Level" or "dynamicVariables")return false;
            if(token is "AddBuff" or "RemoveBuff" or "ChangeHp" or "ChangeDefence" or "Damage" or "RunImmediately")
                if(i>=2&&tokens[i-1].Value is "." or ":" or "?." && tokens[i-2].Value!="self")return false;
        }
        return true;
    }
    [ThreadStatic] private static RoleProgramFrame? roleProgram;
    private static void RunNativeRoleScript(DataConfig config,string name,RoleProgramFrame frame)
    {
        if(!HasRoleScript(config,name)||!frame.Live())return;
        var ex=(ScriptExecutor)config.scriptExecutor;
        var oldSelf=ex.Self;var oldTarget=ex.Target;var oldStatus=ex.status;var oldObjects=ex.Object;
        var previous=roleProgram;var previousExecutor=frame.Executor;
        try
        {
            frame.Executor=ex;roleProgram=frame;
            ex.Self=frame.Actor;ex.Target=frame.Selected.FirstOrDefault()!;ex.status=null!;
            ex.Object=frame.Selected.ToList();
            string? luaFailure=null;
            void NativeError(string condition,string trace,UnityEngine.LogType type)
            {
                if(type==UnityEngine.LogType.Error&&condition.StartsWith(config.data["Id"]+" 的 Lua 脚本执行时发生错误",StringComparison.Ordinal))
                    luaFailure=condition;
            }
            UnityEngine.Application.logMessageReceived+=NativeError;
            try{ex.RunScript(name);}finally{UnityEngine.Application.logMessageReceived-=NativeError;}
            if(luaFailure!=null)throw new InvalidOperationException(luaFailure);
        }
        finally
        {
            roleProgram=previous;frame.Executor=previousExecutor;
            ex.Self=oldSelf;ex.Target=oldTarget;ex.status=oldStatus;ex.Object=oldObjects;
        }
    }
    internal static bool RoleSelect(ScriptExecutor executor,string expression,out List<IStatusManager> selected)
    {
        selected=null!;var f=roleProgram;
        if(f==null||!ReferenceEquals(f.Executor,executor))return false;
        if(!f.Live())throw new InvalidOperationException("原职业投影行动已结束。");
        var filter=expression??"";bool exclude=filter.Contains("ExSelf");filter=filter.Replace("ExSelf","");
        bool random=filter.StartsWith("AllRandom",StringComparison.Ordinal);
        if(random)filter=filter.Substring(9);
        var digits=new string(filter.Where(char.IsDigit).ToArray());int count=1;
        if(digits.Length>0){if(!int.TryParse(digits,out count))throw new InvalidOperationException("投影目标数量错误。");filter=filter.Replace(digits,"");}
        IEnumerable<IStatusManager> set;
        if(!random&&filter=="Self")set=new[]{f.Actor};
        else if(!random&&filter=="Target")set=f.Selected;
        else if(filter.Contains("Friends")||executor.Vars.GetValueOrDefault("IsAllFriend","False")=="True")set=f.Allies;
        else if(filter.Contains("Target"))set=f.Opponents;
        else if(filter=="All"||random&&filter.Length==0)set=f.Allies.Concat(f.Opponents);
        else throw new InvalidOperationException("没有已定义的原投影目标选择 "+expression);
        set=set.Where(x=>x?.CurHp>0&&x.state!=IStatusManager.State.Dead&&ReferenceEquals(RoleBody(x.InstanceId),x)&&(!exclude||!ReferenceEquals(x,f.Actor)));
        if(random)set=set.OrderBy(_=>f.Random.Next()).Take(Math.Max(0,count));
        selected=set.ToList();
        if(selected.Any(x=>!NativeCompanions.IsRoleWriter(x)&&!(f.NativeDispatch&&NativeCanRoute(x))))throw new RoleOwnerPending("原牌选中的实际身体由另一执行端持有。",true);
        executor.Object=selected;
        if(!random&&filter=="Target")executor.Target=selected.FirstOrDefault()!;
        return true;
    }
    internal static bool RolePower(ScriptExecutor executor,string value,string verb)
    {
        if(executor.status is {} unit&&int.TryParse(value,out int actual)&&NativeCompanions.SeatResource(unit,verb,actual))return true;
        var f=roleProgram;if(f==null||!ReferenceEquals(f.Executor,executor))return false;
        if(!f.Live())throw new InvalidOperationException("原职业投影行动已结束。");
        if(!int.TryParse(value,out int amount))throw new InvalidOperationException("投影牌组操作的实值不是整数。");
        var selected=executor.Object.Distinct().ToArray();
        if(selected.Any(s=>!ReferenceEquals(RoleBody(s.InstanceId),s)))throw new RoleOwnerPending("原虚拟牌选中的身体已更换。",true);
        var players=selected.Where(u=>!ReferenceEquals(u,f.Actor)&&u is StatusManager s&&s.fatherObject is FightPlayer or OtherPlayer).ToArray();
        if(players.Any(p=>!NativeCanRoute(p)))throw new RoleOwnerPending("无法定位原友方玩家的抽牌或能量所有者。",true);
        players=players.Where(u=>!NativeCompanions.SeatResource(u,verb,amount)).ToArray();
        if(selected.Contains(f.Actor))
        {
            if(verb=="draw")f.Draw(Math.Clamp(amount,0,64));
            else
            {
                int after=(int)Math.Clamp(verb=="set"?amount:(long)f.Deck.Energy+amount,0,f.Deck.MaxEnergy);
                if(after!=f.Deck.Energy){f.Deck.Energy=after;f.Deck.Revision++;}
            }
        }
        if(players.Length!=0)
        {
            // Let the original ForEachObject deliver to the authenticated physical player on each endpoint.
            // Its reentry and any scripts triggered by the player's real draw must keep native ownership.
            var previous=executor.Object;var status=executor.status;var target=executor.Target;var previousFrame=roleProgram;
            try
            {
                if(!f.Live()||players.Any(p=>!ReferenceEquals(RoleBody(p.InstanceId),p)||!NativeCanRoute(p)))
                    throw new RoleOwnerPending("发放前原玩家或原回合已退出。",true);
                roleProgram=null;executor.Object=players.ToList();executor.status=null!;executor.Target=players[0];
                if(verb=="draw")executor.DrawCount(value);
                else if(verb=="set")executor.SetPower(value);
                else executor.ChangePower(value);
            }
            finally{executor.Object=previous;executor.status=status;executor.Target=target;roleProgram=previousFrame;}
        }
        return true;
    }
    internal static bool RoleTagCheck(ScriptExecutor executor,IDataConfig data,string tag,out bool result)
    {
        var f=roleProgram;result=false;
        if(f==null||!ReferenceEquals(f.Executor,executor))return false;
        if(!f.Live())throw new InvalidOperationException("原职业投影行动已结束。");
        var card=f.Card;
        if(card==null||!ReferenceEquals(data,card.Config)&&!ReferenceEquals(data,card.Enchantment))return true;
        RoleTags(card);result=card.Tags.Contains(tag);return true;
    }
    internal static bool RoleComboCheck(ScriptExecutor executor,bool check,out bool result)
    {
        var f=roleProgram;result=false;
        if(f==null||!ReferenceEquals(f.Executor,executor))return false;
        if(!f.Live())throw new InvalidOperationException("原职业投影行动已结束。");
        if(!check||f.Actor.GetBuff("buff_revelation")==null)RoleCombo(f);
        result=f.Deck.LastPlayed==null||f.Deck.LastPlayed.Combo;return true;
    }
    internal static bool RoleById(ScriptExecutor executor,string id)
    {
        var f=roleProgram;
        if(f==null||!ReferenceEquals(f.Executor,executor))return false;
        var original=f.Allies.Concat(f.Opponents).FirstOrDefault(x=>x.InstanceId==id);
        if(original!=null&&!NativeCompanions.IsRoleWriter(original)&&!(f.NativeDispatch&&NativeCanRoute(original)))throw new RoleOwnerPending("原牌指定的目标由另一执行端持有。",true);
        executor.Object=f.Live()&&original!=null&&ReferenceEquals(RoleBody(id),original)?new List<IStatusManager>{original}:new List<IStatusManager>();
        return true;
    }
}
