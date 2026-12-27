using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalService
{
    internal Func<CardItem,string?>? CardIdentity;
    internal static bool MaySkipHandPick(string script)=>System.Text.RegularExpressions.Regex.IsMatch(script,
        @"\b(?:Burn|Throw)Card\s*\(\s*""1""\s*,\s*""2""\s*\)\s*;");
    internal static TacticalEffect NativeHandEffect(string script)
    {
        if(script.Length>32768||!script.Contains("Card("))return TacticalEffect.None;
        var calls=System.Text.RegularExpressions.Regex.Matches(script,@"\b(Burn|Throw)Card\s*\(");
        if(calls.Count!=1||!System.Text.RegularExpressions.Regex.IsMatch(script,
            @"\b(?:Burn|Throw)Card\s*\(\s*""1""\s*(?:,\s*""[012]""\s*)?\)\s*;"))return TacticalEffect.None;
        return calls[0].Groups[1].Value=="Burn"?TacticalEffect.BurnOne:TacticalEffect.DiscardOne;
    }
    internal void NativeHandPick(ScopeRef battle,string play,string type,int window)
    {
        if(Watching(battle) is {} e&&!e.Muted)e.OpenChoice(play,type,window);
    }
    // Capture only during this paid effect. Core's deferred picker owns the suggestion thereafter.
    internal Func<CombatCardView,bool>? HandSuggestion(ScopeRef battle,string? play,string? source)
    {
        if(Watching(battle) is not {} e||e.Muted||options!.Highlights==GuidanceDisplay.Hidden||
            e.Selection(play,source) is not {} eligible)return null;
        var revision=adviceEditor;
        var config=options;
        return card=>ReferenceEquals(adviceEditor,revision)&&ReferenceEquals(options,config)&&
            ReferenceEquals(current,e)&&!e.Muted&&eligible(card);
    }
    private sealed partial class Encounter
    {
        internal void OpenChoice(string play,string type,int window)
        {
            if(play==awaiting&&play!=""&&type==ChoiceType&&Choice!="")ChoiceWindow=window;
        }
        internal BattleHintLayer? Layer;
        internal BattleMark[]? Override;
        internal void ClearMarks()
        {
            Override=null;
            if(Layer is {} layer&&layer!=null)layer.Release();
            Layer=null;
        }
        internal BattleMark[] Marks(GuidanceDisplay level,bool includeOverride=true)
        {
            if(level==GuidanceDisplay.Hidden||Muted)return Array.Empty<BattleMark>();
            if(Choice!=""&&ChoiceType!="")return new[]{new BattleMark(BattleAnchor.Hand,Choice,BattleInk.Choose)};
            if(!Ready)return Array.Empty<BattleMark>();
            int count=level==GuidanceDisplay.Next?1:3;
            if(includeOverride&&Override!=null)return Override.Where(x=>x.Number<=count).ToArray();
            var marks=new List<BattleMark>();
            for(int i=0;i<Math.Min(count,Route.Length);i++)
            {
                var m=Route[i].Move;
                BattleAnchor anchor=m.Action.Kind switch
                {
                    AutoActionKind.UseSkill=>BattleAnchor.Skill,
                    AutoActionKind.EndTurn=>BattleAnchor.EndTurn,
                    _=>BattleAnchor.Hand
                };
                string id=anchor==BattleAnchor.Skill?m.Action.Definition:m.Action.Id;
                if(marks.Any(x=>x.Instance==id&&x.Anchor==anchor))continue;
                marks.Add(new BattleMark(anchor,id,i==0?BattleInk.Next:BattleInk.Later,i+1));
                if(m.Target!=null)marks.Add(new BattleMark(BattleAnchor.Unit,m.Target.InstanceId,BattleInk.Target,i+1,id));
            }
            foreach(var m in Annotations)
                if(m.Ink!=BattleInk.Choose&&!marks.Any(x=>x.Instance==m.Instance&&x.Anchor==m.Anchor))marks.Add(m);
            return marks.ToArray();
        }
    }
    private void SyncMarks(Encounter e)
    {
        if(CardIdentity==null||!simulations.HasNativeSource)return;
        if(options?.Advisor!=true||e.AdvicePlan==null||e.LastState==""){e.ClearMarks();return;}
        if(e.Choice!="")
        {
            int window=BattleHintLayer.Selection(e.ChoiceType);
            if(window==0||e.ChoiceWindow!=0&&e.ChoiceWindow!=window)
            {e.Choice=e.ChoiceType="";e.ChoiceWindow=0;}
            else if(window!=-1&&e.ChoiceWindow==0&&e.NativePicker)
            {e.Choice=e.ChoiceType="";}
            else if(window!=-1)e.ChoiceWindow=window;
        }
        var marks=e.Marks(options.Highlights);
        e.Layer=BattleHintLayer.Bind(e.Layer,CardIdentity,e.AdvicePlan.Frame.State.ActorUnitId,e.ChoiceType,e.ChoiceWindow,marks);
    }
    private sealed partial class Bound:IBattleMarks
    {
        public Result<IDisposable> Mark(ScopeRef battle,string stateKey,IReadOnlyList<BattleMark> marks)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return Result<IDisposable>.Failure(ok.Error);
            var e=service.Scene(battle);
            if(service.options is not {Advisor:true} cfg||cfg.Highlights==GuidanceDisplay.Hidden||e.Muted)
                return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"战场标记已暂停。");
            var read=service.Self(simulations,e,e.Deep);
            if(!read.IsSuccess||stateKey!=e.LastState||!e.Ready)
                return Result<IDisposable>.Failure(CoreErrorCode.StaleRevision,"局面已变化，无法标记。");
            Result<IDisposable> Invalid()=>Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"需要当前可见的战场对象和有效的标记。");
            if(marks==null||marks.Count is <1 or >12)return Invalid();
            var frame=read.Value.Frame;
            var allowed=e.Marks(cfg.Highlights,false);
            var seen=new HashSet<(BattleAnchor,string,int)>();
            var copy=marks.ToArray();
            foreach(var m in copy)
            {
                if(m==null||m.Instance==null||m.LinkFrom==null||!seen.Add((m.Anchor,m.Instance,m.Number)))return Invalid();
                if(allowed.Any(x=>x.Anchor==m.Anchor&&x.Instance==m.Instance&&x.Ink==m.Ink&&x.Number==m.Number&&x.LinkFrom==m.LinkFrom))continue;
                if(m.Number!=0||m.LinkFrom!=""||m.Ink is not (BattleInk.Focus or BattleInk.Keep or BattleInk.Risk)||
                    m.Ink==BattleInk.Keep&&(m.Anchor!=BattleAnchor.Hand||e.Route.Any(x=>x.Move.Action.Id==m.Instance)))return Invalid();
                bool visible=m.Anchor switch
                {
                    BattleAnchor.Hand=>frame.State.Hand.Any(x=>x.InstanceId==m.Instance),
                    BattleAnchor.Skill=>frame.Clock.ContainsKey(m.Instance),
                    BattleAnchor.Unit=>frame.State.Units.Any(x=>x.Active&&x.InstanceId==m.Instance),
                    BattleAnchor.Relic=>frame.Brief.RelicIds.Count(x=>x==m.Instance)==1,
                    BattleAnchor.Status=>frame.State.Units.Any(x=>x.Active&&x.Buffs.Any(b=>x.InstanceId+"/"+b.Id==m.Instance)),
                    BattleAnchor.DrawPile or BattleAnchor.DiscardPile=>m.Instance=="",
                    _=>false
                };
                if(!visible)return Invalid();
            }
            if(copy.Any(x=>x.Ink==BattleInk.Target&&!copy.Any(a=>a.Instance==x.LinkFrom&&a.Number==x.Number&&
                a.Ink is BattleInk.Next or BattleInk.Later)))return Invalid();
            e.Override=copy;service.SyncMarks(e);
            return Result<IDisposable>.Success(new ReleaseAction(()=>
            {
                if(!ReferenceEquals(copy,e.Override))return;
                e.Override=null;service.nextTick=0;
            }));
        }
    }
}
