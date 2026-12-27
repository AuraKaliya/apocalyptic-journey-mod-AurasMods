using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService
{
    private sealed class Journal
    {
        internal readonly ScopeRef Adventure;
        internal string Objective="",Summary="";
        internal int Battles;
        internal Journal(ScopeRef adventure){Adventure=adventure;}
        internal void Record(Encounter battle)
        {
            // The last observed board is not proof of a win, a death or the final health after settlement.
            if(battle.AdvicePlan?.Frame is not {} frame)return;
            Summary=$"上场最后观察 · 第 {frame.Round} 回合 · 本人生命 {frame.Actor.Health}/{frame.Actor.MaxHealth}";
            if(frame.DeckSize>=0)Summary+=" · 牌组 "+frame.DeckSize+" 张";
            if(frame.Relics.Count>0)Summary+=" · 遗物 "+string.Join("、",frame.Relics.Select(v=>v.Split('\n')[0].Split('·').Last().Trim()).Take(6));
            Battles++;
        }
        internal string Facts=>Battles==0?"":$"本次冒险已观察 {Battles} 场战斗。"+Summary;
    }
    private Journal? journal;
    private sealed class Dialogue
    {
        internal readonly List<(TacticalLine Line,string Stamp)> Entries=new();
        private readonly Queue<(string Model,string Text)> exchanges=new();
        internal void Remember(string model,string question,string reply)
        {
            string Brief(string s)=>s.Length<=360?s:s.Substring(0,char.IsHighSurrogate(s[359])?359:360)+"…";
            exchanges.Enqueue((model,"玩家："+Brief(question)+"\n回复："+Brief(reply)));
            while(exchanges.Count>6)exchanges.Dequeue();
        }
        internal void DropContext()=>exchanges.Clear();
        internal string[] Resume(string model)=>exchanges.Where(x=>x.Model==model).Reverse().Take(2).Reverse().Select(x=>x.Text).ToArray();
        internal void Add(TacticalLine line,string stamp)
        {
            Entries.Add((line,stamp));
            if(Entries.Count>48)Entries.RemoveAt(0);
        }
        internal TacticalLine[] Copy(string current,long version)=>Entries.Select(x=>new TacticalLine
        {
            FromModel=x.Line.FromModel,Player=x.Line.Player,Text=x.Line.Text,Question=x.Line.Question,Basis=x.Line.Basis,Deep=x.Line.Deep,
            Readings=x.Line.Readings,HandInstance=x.Line.HandInstance,Outdated=x.Line.Outdated||x.Stamp.Length!=0&&x.Stamp!=current||x.Line.PlanVersion!=0&&x.Line.PlanVersion!=version
        }).ToArray();
    }
    private sealed partial class Encounter
    {
        internal string PromptStamp="";
        internal Dialogue Thread {get;private set;}=new();
        internal void Clear(){StopPilot("已交还操作。");EndDeck();DropRoute();Strategy="";LastState="";Observations.Clear();Thread=new Dialogue();Alert=PromptStamp="";AlertUntil=0;}
        internal void Add(string text)=>Thread.Add(new TacticalLine{Text=text},"");
        internal void Stale(string message)
        {
            if(Advice.Guidance){Advice.Reset(true);return;}
            if(!Advice.Comment)
                Thread.Add(new TacticalLine{Text=message,Outdated=true,Question=Advice.Question,Deep=Advice.Deep},Advice.Stamp);
            else Add(message);
            Advice.Reset(true);
        }
        internal void Asked(string text)=>Thread.Add(new TacticalLine{Text=text,Player=true},LastState);
        internal void Answer(string text,string basis="",string question="",bool deep=false,string instance="",IReadOnlyList<TacticalReading>? readings=null,bool fromModel=false,long version=0)=>
            Thread.Add(new TacticalLine{PlanVersion=version,FromModel=fromModel,Text=text,Basis=basis,Question=question,Deep=deep,HandInstance=instance,Readings=readings??Array.Empty<TacticalReading>()},LastState);
        internal bool Muted;
        internal int Prompts;
        internal long AlertUntil,NextNotice;
        internal string Alert="",NoticeStamp="";
        internal readonly HashSet<string> Seen=new();
    }
    private void EndScene()
    {
        if(current==null)return;
        journal?.Record(current);current.Dispose();current=null;
    }
    private static TacticalReference[] References(TacticalFrame f)
    {
        var refs=new List<TacticalReference>();
        string Detail(string id,string title,int slot=0)=>f.Facts.TryGetValue(id,out var info)?info.Detail:
            f.Entries.FirstOrDefault(s=>s.StartsWith((slot==0?"技能":"手牌 "+slot)+" · "+title+" · ",StringComparison.Ordinal))?.Split('\n').Last()??"";
        foreach(var c in f.State.Hand)
        {
            int slot=f.Slot(c.InstanceId);
            refs.Add(new TacticalReference{Label="手牌 "+slot+" · "+c.Name,Slot=slot,HandInstance=c.InstanceId,
                Description=(c.UnavailableReason!=null?"使用条件尚未核实。":c.RequiredPower==c.ChargedPower?$"出牌消耗 {c.ChargedPower} 点魔能。":$"需要至少 {c.RequiredPower} 点魔能，实际消耗 {c.ChargedPower} 点。")+(c.Usable||c.UnavailableReason!=null?"":"当前不可用。")+Detail(c.DefinitionId,c.Name,slot)});
        }
        foreach(var skill in f.Clock)
            if(f.Label(skill.Key) is {Length:>0} name)
                refs.Add(new TacticalReference{Label="技能 · "+name,Description=(f.Skills.TryGetValue(skill.Key,out var s)&&s.Gate!=""?s.Gate:"剩余冷却 "+skill.Value)+"。"+Detail(skill.Key,name)});
        foreach(var u in f.State.Units.Where(u=>u.Active))
        {
            var label=u==f.Actor?"自己":BattleBrief.Unit(f,u.InstanceId);
            refs.Add(new TacticalReference{Label=label,Description=$"生命 {u.Health}/{u.MaxHealth}，护盾 {u.Shield}。"+
                string.Join("、",u.Buffs.Select(b=>(f.Label(b.Id) is {Length:>0} n?n:"状态")+" × "+b.Stacks))});
        }
        foreach(var item in f.Entries.Concat(f.Relics).Where(x=>x.Contains('\n')))
        {
            var name=item.Split('\n')[0].Split(new[]{" · "},StringSplitOptions.None);
            if(name.Length>=2&&!name[0].StartsWith("手牌",StringComparison.Ordinal)&&!name[0].StartsWith("技能",StringComparison.Ordinal))
                refs.Add(new TacticalReference{Label=name[0]+" · "+name[1],Description=item.Substring(item.IndexOf('\n')+1)});
        }
        return refs.ToArray();
    }
    private Result<Unit> Local(ISimulationApi api,ScopeRef battle,string stamp,TacticalQuery query,int reference,string asked)
    {
        if(!options!.Advisor||asked==null||asked.Length>1200||!Enum.IsDefined(typeof(TacticalQuery),query))
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请启用顾问并选择一种问法。");
        var e=Scene(battle);
        var read=Self(api,e,e.Deep);
        if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
        if(stamp!=e.LastState)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"局面已变，请重新选择。");
        var p=read.Value;
        string question,answer,basis="",instance="";
        IReadOnlyList<TacticalReading> readings=Array.Empty<TacticalReading>();
        if(query==TacticalQuery.Reference)
        {
            var item=References(p.Frame).ElementAtOrDefault(reference);
            if(item==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"引用已失效。");
            instance=item.HandInstance;
            question="【"+item.Label+"】现在是什么情况？";answer=item.Description;
            if(item.Slot>0&&e.Ready)
            {
                var moves=p.Choices.Concat(p.Blocked).Where(m=>m.Action.Id==item.HandInstance).Take(4).ToArray();
                if(moves.Length>0&&moves[0].Blocked.Length==0&&moves[0].Observed!=null)
                {
                    answer="可以"+p.Describe(moves[0]);
                    basis=item.Description;
                    if(moves.Length>1)basis+="\n\n"+string.Join("\n",moves.Skip(1).Select(m=>p.Describe(m)));
                }
                else basis=string.Join("\n",moves.Select(m=>p.Describe(m)));
            }
        }
        else
        {
            question=query switch{TacticalQuery.Forecast=>"帮我试算一下后续。",TacticalQuery.Compare=>"还有别的选择吗？",_=>"现在建议怎么做？"};
            var current=e.Route.FirstOrDefault()?.Move;
            answer=!e.Ready?"当前不能行动。":query switch
            {
                TacticalQuery.Compare=>string.Join("\n\n",p.Alternatives(e.Route.FirstOrDefault()).Take(3).Select((x,i)=>(i+1)+". "+p.Describe(x))),
                TacticalQuery.Forecast=>p.ForecastRoute(e.Route,out basis,out readings),
                _=>current is {} best?p.Advice(best):p.NoChoice
            };
            if(answer.Length==0)answer=query==TacticalQuery.Forecast?"这一步缺少可验证的试算分支。":"目前没有其他符合原则的候选。";
            if(query==TacticalQuery.Advice&&e.Ready&&current is {} choice&&choice.Action.Kind==AutoActionKind.PlayCard)
                instance=choice.Action.Id;
            if(query==TacticalQuery.Advice&&e.Ready&&current!=null)
                basis=string.Join("\n",current.AgentReasons.Prepend(e.LocalStrategy(p)).Append(p.Risk()).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct());
            if(e.Ready&&p.Blocked.Count>0)
                basis+=(basis.Length==0?"":"\n\n")+"排除的行动\n"+string.Join("\n",p.Blocked.Take(3).Select(m=>p.Describe(m)));
        }
        e.Asked(string.IsNullOrWhiteSpace(asked)?question:asked);e.Answer(answer,basis.Trim(),instance:instance,readings:readings,version:query==TacticalQuery.Reference?0:e.PlanVersion);
        return Result<Unit>.Success(Unit.Value);
    }

    // Providers may still send Markdown despite the plain-text request. UI labels never interpret markup.
    internal static string PlainReply(string answer,int limit=17760)
    {
        if(answer.Length>limit)
        {
            if(char.IsHighSurrogate(answer[limit-1]))limit--;
            answer=answer.Substring(0,limit)+"…（后文已省略）";
        }
        var lines=new List<string>();
        foreach(var source in answer.Replace("\r","").Split('\n'))
        {
            string text=source.Trim();
            if(text.Length==0){if(lines.Count!=0&&lines.Last()!="")lines.Add("");continue;}
            int hashes=0;
            while(hashes<text.Length&&text[hashes]=='#')hashes++;
            if(hashes is >0 and <=6&&hashes<text.Length&&text[hashes]==' ')text=text.Substring(hashes+1).TrimStart();
            if(text.StartsWith("- ",StringComparison.Ordinal)||text.StartsWith("* ",StringComparison.Ordinal))
                text="• "+text.Substring(2);
            if(text.Contains("**")&&text.Split(new[]{"**"},StringSplitOptions.None).Length%2==1)
                text=text.Replace("**","");
            lines.Add(text);
        }
        string plain=string.Join("\n",lines).Trim();
        return (plain.Length==0?answer:plain).Replace("<","＜").Replace(">","＞");
    }

    // Indicators are deterministic and private. Remote comments have a separate, opt-in allowance.
    private void Notify(Encounter e,TacticalPlanner p,long now)
    {
        var cfg=options!;
        if(!cfg.Advisor||e.Muted||cfg.Chatter==TacticalChatter.Passive||!e.Ready||
            e.NoticeStamp==e.LastState||now<e.NextNotice)return;
        e.NoticeStamp=e.LastState;
        var f=p.Frame;
        bool low= f.State.Units.Any(u=>u.Active&&u!=f.Actor&&u.Side==VisibleSide.Ally&&u.MaxHealth>0&&u.Health*100L<=u.MaxHealth*30L);
        var risk=p.Blocked.Concat(p.Choices).FirstOrDefault(x=>x.Has(TacticalEffect.IgniteAllies)||x.Has(TacticalEffect.MayBurnAllies));
        string key="",notice="";
        if(low&&risk!=null)
        {
            key="risk/"+f.Round+"/"+risk.Action.Definition;
            notice="【"+risk.ActionTitle+"】可能波及低生命队友。";
        }
        else if(f.Actor.Health*100L<=f.Actor.MaxHealth*25L&&f.Actor.MaxHealth>0)
        {
            key="life/"+f.Round;notice="你的生命已降至上限的四分之一或更低。";
        }
        if(key.Length==0||!e.Seen.Add(key))return;
        e.PromptStamp=e.LastState;e.Alert=notice;e.AlertUntil=now+8000;e.NextNotice=now+15000;e.Answer(notice);
        if(e.Suspended||cfg.PromptLimit<=e.Prompts||cfg.AdviceModel<0||e.Advice.Pending!=null)return;
        var result=Start(e,e.Advice,p,cfg.AdviceModel,"针对本次提醒补充一句有用建议，至多 45 字。"+notice,false,e.LastState,true);
        if(result.IsSuccess)e.Prompts++;
    }

    internal Func<string,bool>? Locate;
    private sealed partial class Bound
    {
        public Result<Unit> ConsultLocal(ScopeRef battle,string stateKey,TacticalQuery query,int reference=-1,string question="")
        {
            var ok=Check(battle,true);
            return ok.IsSuccess?service.Local(simulations,battle,stateKey,query,reference,question):ok;
        }
        public Result<Unit> LocateCard(ScopeRef battle,string stateKey,string instance)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            var e=service.Scene(battle);var read=service.Self(simulations,e,false);
            if(!service.options!.Advisor||!read.IsSuccess||e.LastState!=stateKey||
                !read.Value.Frame.State.Hand.Any(x=>x.InstanceId==instance)||service.Locate?.Invoke(instance)!=true)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"手牌已变化，请重新选择。");
            return ok;
        }
        public Result<Unit> SetMute(ScopeRef battle,bool mute)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            var e=service.Scene(battle);e.Muted=mute;e.Alert="";
            if(!mute)e.Suspended=false;else {e.StopPilot("已暂停顾问并交还操作。");e.EndDeck();e.ClearMarks();}
            if(mute&&e.Advice.Pending!=null&&(e.Advice.Comment||e.Advice.Guidance))e.CancelAdvice();
            return ok;
        }
        public Result<Unit> SetObjective(ScopeRef battle,string text)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            if(text==null||text.Length>300)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"冒险目标最多 300 字。");
            var e=service.Scene(battle);
            if(e.Advice.Pending!=null)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先处理当前分析。");
            e.InvalidateAdvice();service.journal!.Objective=text.Trim();return ok;
        }
    }
}
