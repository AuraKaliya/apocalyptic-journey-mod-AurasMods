using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class GainTier
    {
        internal GazeSource Source=null!;
        internal CardGainTier Tier=null!;
        internal string BuffSource="",CostKey="";
        internal bool CostDue,HasCost,EndRequested;
        internal int EndFrame,CostAttempt;
        internal IBuffItemConfig? Physical;
        internal int Last,Owned;
        internal readonly HashSet<int> TriggeredCurses=new();
    }
    private sealed class GainCandidate
    {
        internal GazeSource Source=null!;
        internal string HardSource="";
        internal string[] BuffSources=Array.Empty<string>();
        internal IBuffItemConfig?[] Originals=Array.Empty<IBuffItemConfig?>();
        internal int[] OpeningCounts=Array.Empty<int>();
    }
    private sealed class GainTurn
    {
        internal HardPlayer Seat=null!;
        internal Fight_PlayerTurn Turn=null!;
        internal FightUI Screen=null!;
        internal string Room="";
        internal long Members;
        internal GainCandidate[] Candidates=Array.Empty<GainCandidate>();
        internal GainTier[]? Active;
        internal bool Processing,NativeEnding;
        internal readonly Queue<string> Pending=new();
        internal readonly HashSet<string> Seen=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<ScopeRef,GainTurn> gazeTurns=new();
    private readonly Dictionary<(ScopeRef Scope,string Buff),string> gazeIncumbents=new();
    private bool OriginalGaze(GainTurn turn)
    {
        var seat=turn.Seat;var room=network.CurrentMembership;
        return OriginalSeat(seat)&&ReferenceEquals(turn.Screen,UIManager.Instance?.GetUI<FightUI>("FightUI"))&&
            ReferenceEquals(NativeTurn.GetValue(seat.Fight),turn.Turn)&&seat.Fight.fightType==FightType.Player&&
            !FightUI.IsReset&&room.RoomId==turn.Room&&room.Generation==turn.Members;
    }
    private void BeginGazeTurn(HardPlayer seat,Fight_PlayerTurn moment)
    {
        ReleaseGaze(seat.Battle);
        if(gazeRules.Count==0)return;
        var selected=CurrentDifficulties(seat.Battle);
        var candidates=new List<GainCandidate>();
        foreach(var source in gazeRules.Values.OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Rule.LocalId,StringComparer.Ordinal))
        {
            string id=source.Rule.NativeDifficulty;
            if(selected!=null&&(!selected.TryGetValue(id,out int count)||count<1))continue;
            var row=GameConfigManager.Instance?.GetOne(DataType.Hard,id);
            if(row==null||!row.TryGetValue("Id",out string actual)||actual!=id)continue;
            var originals=source.Rule.Tiers.Select(t=>seat.Body.GetBuff(t.Buff)?.buffConfig).ToArray();
            candidates.Add(new GainCandidate{Source=source,HardSource=HardRowSignature(row),Originals=originals,
                OpeningCounts=originals.Select(b=>b?.Level??0).ToArray(),BuffSources=source.Rule.Tiers.Select(t=>HealingBonusSource(t.Buff,seat.Body)).ToArray()});
        }
        if(candidates.Count==0)return;
        var turn=new GainTurn{Seat=seat,Turn=moment,Screen=seat.Page,Room=seat.Room,Members=seat.Membership,Candidates=candidates.ToArray()};
        gazeTurns.Add(seat.Battle,turn);ResolveGaze(turn);
    }
    private void ResolveGaze(GainTurn turn)
    {
        if(turn.Active!=null)return;
        var selected=CurrentDifficulties(turn.Seat.Battle);if(selected==null)return;
        var levels=new List<GainTier>();
        var initial=new Dictionary<GainTier,(IBuffItemConfig? Buff,int Level)>();
        foreach(var original in turn.Candidates)
        {
            var rule=original.Source.Rule;
            if(!selected.TryGetValue(rule.NativeDifficulty,out int count)||count<1)continue;
            var row=GameConfigManager.Instance?.GetOne(DataType.Hard,rule.NativeDifficulty);
            if(row==null||HardRowSignature(row)!=original.HardSource||!row.TryGetValue("MaxCount",out string limit)||
                !int.TryParse(limit,out int maximum)||count>maximum||count>rule.Tiers.Count||
                original.BuffSources[count-1].Length==0)
            {Diag.For(log, "difficulty.gain-source-unavailable")?.Write(("hard", rule.NativeDifficulty), ("count", count));continue;}
            var tier=rule.Tiers[count-1];string source=original.BuffSources[count-1];
            var level=new GainTier{Source=original.Source,Tier=tier,BuffSource=source,
                CostKey="Hard.Gain."+RankHash(original.Source.Provider,rule.LocalId,original.Source.Signature,
                    turn.Seat.Battle.InstanceId,turn.Seat.Role.Id,turn.Seat.Round.ToString())};
            levels.Add(level);initial.Add(level,(original.Originals[count-1],original.OpeningCounts[count-1]));
        }
        var active=new List<GainTier>();
        foreach(var group in levels.GroupBy(t=>t.Tier.Buff,StringComparer.Ordinal))
        {
            string Key(GainTier t)=>t.Source.Provider+"/"+t.Source.Rule.LocalId;
            var seat=(turn.Seat.Battle,group.Key);
            var winner=group.Count()==1?group.First():gazeIncumbents.TryGetValue(seat,out var prior)?group.FirstOrDefault(t=>Key(t)==prior):null;
            if(group.Count()>1)Diag.For(log, "difficulty.gain-rule-conflict")?.Write(("buff", group.Key), ("retained", (winner==null?"none":Key(winner))));
            if(winner!=null){active.Add(winner);gazeIncumbents[seat]=Key(winner);}
            else gazeIncumbents.Remove(seat);
        }
        turn.Active=active.ToArray();
        foreach(var winner in turn.Active)
        {
            var original=initial[winner];var held=turn.Seat.Body.GetBuff(winner.Tier.Buff)?.buffConfig;
            if(winner.Tier.DedicatedRoundCounter&&held!=null&&ReferenceEquals(held,original.Buff)&&original.Level>0&&
                HealingBonusSource(winner.Tier.Buff,turn.Seat.Body)==winner.BuffSource)held.Level=Math.Max(0,held.Level-original.Level);
            ObserveGazeNative(turn.Seat.Body,winner.Tier.Buff);
        }
    }
    private bool GazePriceReady(ScopeRef scope)=>!gazeTurns.TryGetValue(scope,out var turn)||!OriginalGaze(turn)||
        turn.Active!=null&&turn.Pending.Count==0&&!turn.Active.Any(t=>t.CostDue&&!t.HasCost);
    private GainTurn? CurrentGaze()=>cards.Current is ScopeRef scope&&gazeTurns.TryGetValue(scope,out var turn)&&OriginalGaze(turn)?turn:null;
    private void AddGazeGain(GainTurn turn,string instance)
    {
        if(!OriginalGaze(turn)||!turn.Seen.Add(instance))return;
        turn.Pending.Enqueue(instance);ProcessGaze(turn);
    }
    private void ProcessGaze(GainTurn turn)
    {
        if(turn.Processing||!OriginalGaze(turn))return;
        turn.Processing=true;
        try
        {
            ResolveGaze(turn);if(turn.Active==null)return;
            while(turn.Pending.Count>0&&OriginalGaze(turn))
            {
                string physical=turn.Pending.Dequeue();
                foreach(var level in turn.Active)
                {
                    if(!OriginalGaze(turn))return;
                    try{ApplyGazeGain(turn,level,physical);}
                    catch(Exception error){Diag.For(log, "difficulty.card-gain-unverified")?.Write(
                        ("id", physical), ("hard", level.Source.Rule.NativeDifficulty), ("reason", error.GetType().Name));}
                }
            }
        }
        finally{turn.Processing=false;}
    }
    private void ApplyGazeGain(GainTurn turn,GainTier level,string physical)
    {
        var body=turn.Seat.Body;var tier=level.Tier;
        if(HealingBonusSource(tier.Buff,body)!=level.BuffSource)
        {Diag.For(log, "difficulty.card-gain-unverified")?.Write(("id", physical), ("reason", "original-buff-source-changed"));return;}
        int before=body.GetBuff(tier.Buff)?.buffConfig.Level??0;
        ObserveGazeNative(body,tier.Buff);
        var beforeItem=level.Physical;
        try{body.AddBuff(tier.Buff,1);}
        catch(Exception error){Diag.For(log, "difficulty.gain-callback-failed")?.Write(("id", physical), ("reason", error.GetType().Name));}
        int after=body.GetBuff(tier.Buff)?.buffConfig.Level??0;
        ObserveGazeNative(body,tier.Buff);
        if(level.Physical!=null&&(beforeItem==null||ReferenceEquals(beforeItem,level.Physical)))
            level.Owned=Math.Min(after,level.Owned+Math.Max(0,Math.Min(1,after-before)));
        Diag.For(log, "difficulty.card-gain")?.Write(
            ("player", turn.Seat.Role.Id), ("instance", physical), ("turn", turn.Seat.Round),
            ("before", before), ("after", after));
        if(!OriginalGaze(turn)||HealingBonusSource(tier.Buff,body)!=level.BuffSource)return;
        foreach(int threshold in tier.TemporaryCurseAt.OrderBy(i=>i))
            if(after>=threshold&&level.TriggeredCurses.Add(threshold))
                try{AddGazeCurse(turn,level,threshold);}catch(Exception error){Diag.For(log, "difficulty.curse-unavailable")?.Write(("threshold", threshold), ("reason", error.GetType().Name));}
        if(tier.CostAt>0&&after>=tier.CostAt&&!level.CostDue)
        {level.CostDue=true;InstallGazePrice(turn,level);}
        if(tier.EndTurnAt>0&&after>=tier.EndTurnAt&&!level.EndRequested)
        {level.EndRequested=true;level.EndFrame=UnityEngine.Time.frameCount;}
    }
    private void InstallGazePrice(GainTurn turn,GainTier level)
    {
        if(!level.CostDue||level.HasCost||!OriginalGaze(turn))return;
        try{ChangeGazePrice(turn,level,true);level.HasCost=true;}
        catch(Exception error){if(level.CostAttempt<=1)Diag.For(log, "difficulty.card-gain-price-pending")?.Write(("reason", error.GetType().Name));}
    }
    private void GazeNativeEnding(EndWindow w)
    {
        if(gazeTurns.TryGetValue(w.Scope,out var turn)&&ReferenceEquals(w.Turn,turn.Turn)&&ReferenceEquals(w.Body,turn.Seat.Body))
            turn.NativeEnding=true;
    }
    private void TickGaze()
    {
        foreach(var turn in gazeTurns.Values.ToArray())
        {
            try
            {
                if(!OriginalGaze(turn)){ReleaseGaze(turn.Seat.Battle);continue;}
                ProcessGaze(turn);
                if(turn.Active!=null)foreach(var tier in turn.Active)InstallGazePrice(turn,tier);
                var ends=turn.Active?.Where(t=>t.EndRequested&&t.EndFrame>=0&&UnityEngine.Time.frameCount!=t.EndFrame).ToArray();
                if(ends==null||ends.Length==0||turn.NativeEnding||!OriginalGaze(turn))continue;
                foreach(var tier in ends)tier.EndFrame=-1;
                turn.Seat.Fight.TurnEnd();
            }
            catch(Exception error){Diag.For(log, "difficulty.card-gain-unverified")?.Write(("player", turn.Seat.Role.Id), ("reason", error.GetType().Name));}
        }
    }
    private void EndGazeTurn(ScopeRef scope,StatusManager body,FightUnit moment)
    {
        if(gazeTurns.TryGetValue(scope,out var turn)&&ReferenceEquals(turn.Seat.Body,body)&&ReferenceEquals(turn.Turn,moment))ReleaseGaze(scope);
    }
    private void ObserveGazeNative(IStatusManager? target,string id)
    {
        if(cards.Current is not ScopeRef scope||!gazeTurns.TryGetValue(scope,out var turn)||!ReferenceEquals(target,turn.Seat.Body)||turn.Active==null)return;
        foreach(var tier in turn.Active.Where(t=>t.Tier.Buff==id))
        {
            var physical=target!.GetBuff(id)?.buffConfig;int count=physical?.Level??0;
            if(!ReferenceEquals(tier.Physical,physical)){tier.Physical=physical;tier.Owned=0;}
            else if(count<tier.Last)tier.Owned=Math.Max(0,tier.Owned-(tier.Last-count));
            tier.Last=count;
        }
    }
    private void ReleaseGazeBattle(ScopeRef scope)
    {
        ReleaseGaze(scope);
        foreach(var key in gazeIncumbents.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())gazeIncumbents.Remove(key);
    }
    private void ReleaseGaze(ScopeRef scope)
    {
        if(!gazeTurns.TryGetValue(scope,out var turn))return;
        gazeTurns.Remove(scope);
        if(turn.Pending.Count!=0)Diag.For(log, "difficulty.card-gain-unverified")?.Write(("reason", "original-turn-ended"), ("pending", turn.Pending.Count));
        foreach(var level in turn.Active??Array.Empty<GainTier>())
        {
            try
            {
                if(level.HasCost&&scopes.IsLive(scope)&&cards.Current.Equals(scope))ChangeGazePrice(turn,level,false);
                var seat=turn.Seat;
                var physical=seat.Body.GetBuff(level.Tier.Buff)?.buffConfig;
                if(level.Owned>0&&physical!=null&&ReferenceEquals(physical,level.Physical)&&ReferenceEquals(FightManager.Instance,seat.Fight)&&
                    ReferenceEquals(seat.Fight.TempVarsMap,seat.Epoch)&&ReferenceEquals(FightPlayer.Instance?.Status,seat.Body)&&HealingBonusSource(level.Tier.Buff,seat.Body)==level.BuffSource)
                    physical.Level=Math.Max(0,physical.Level-Math.Min(level.Owned,Math.Max(0,physical.Level)));
            }
            catch(Exception error){Diag.For(log, "difficulty.card-gain-release")?.Write(("reason", error.GetType().Name));}
        }
    }
}
