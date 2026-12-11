using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;
using Aura.Foundation.Storage;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OriginalWork
    {
        internal ScopeRef Scope;
        internal string Key="",Player="",Provider="";
        internal Func<bool> Live=null!;
        internal Func<bool> Run=null!;
        internal Action<bool>? Returned;
        internal long ReadDeadline;
    }
    private readonly List<OriginalWork> originalWork=new();
    private readonly HashSet<(ScopeRef Scope,string Key)> openedWork=new();
    private bool pumpingOriginal;
    private void PumpOriginalWork()
    {
        if(pumpingOriginal||originalWork.Count==0)return;
        pumpingOriginal=true;
        try
        {
            var waiting=new HashSet<(ScopeRef,string,string)>();
            foreach(var work in originalWork.ToArray())
            {
                var queue=(work.Scope,work.Player,work.Provider);
                if(!work.Live()){originalWork.Remove(work);work.Returned?.Invoke(false);Diag.For(log, "career.continuation-expired")?.Write(("original", work.Key), ("reason", "OriginalTurnBodyOrSourceEnded"));continue;}
                if(work.ReadDeadline!=0&&System.Diagnostics.Stopwatch.GetTimestamp()>=work.ReadDeadline)
                {
                    originalWork.Remove(work);
                    work.Returned?.Invoke(false);
                    Diag.For(log,"career.continuation-expired")?.Write(("original",work.Key),("reason","RequiredSourceUnavailable"));
                    continue;
                }
                if(!waiting.Add(queue))continue;
                bool applied=false;
                try{if(!work.Run())continue;applied=true;}
                catch(Exception ex){Diag.For(log, "career.continuation-uncertain")?.Write(("original", work.Key), ("reason", ex.GetBaseException()));}
                originalWork.Remove(work);waiting.Remove(queue);
                work.Returned?.Invoke(applied);
            }
        }
        finally{pumpingOriginal=false;}
    }
    private void RetireOriginalWork(ScopeRef scope)
    {
        foreach(var w in originalWork.Where(w=>w.Scope.Equals(scope)).ToArray())
        {originalWork.Remove(w);w.Returned?.Invoke(false);Diag.For(log, "career.continuation-expired")?.Write(("original", w.Key), ("reason", "OriginalBattleEnded"));}
        openedWork.RemoveWhere(k=>k.Scope.Equals(scope));
    }
    private sealed partial class Turn
    {
        private int workIndex;
        public void ContinueWhenReady(string name,Func<ICareerBoardTurn,bool> ready,Action<ICareerBoardTurn> apply)
        {
            Check();if(!ValidId(name)||ready==null||apply==null||ActorFrame!=null)throw new ArgumentException("需要本人原行动的续步名称与处理器。");
            var scope=Battle;var player=Player;var native=FightManager.Instance;var role=RoleTable.Instance;var body=active.Unit;var career=active.Executor;
            var m=host.network.CurrentMembership;string room=m.RoomId;long members=m.Generation;var nativeTurn=NativeTurn.GetValue(native);
            host.gearRoundNumber.TryGetValue((scope,player.Id,false),out long observed);long ordinal=PaidRound>0?PaidRound:observed;
            string origin=OriginalAction;if(origin.Length==0)origin=Guid.NewGuid().ToString("N");
            string key=AtomicFileStore.Key(string.Join("\n",active.Rule.Provider,active.Rule.Spec.Career,scope.InstanceId,player.Id,origin,Definition,Moment.ToString(),name,(++workIndex).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            if(!host.openedWork.Add((scope,key)))return;
            var wait=Prelude;
            bool Open()=>(wait==null||wait.Active&&(originalWindow?.Invoke()??true))&&host.scopes.IsLive(scope)&&host.cards.Current.Equals(scope)&&host.scopes.LocalPlayer.Equals(player)&&source.IsActive&&
                host.network.CurrentMembership.RoomId==room&&host.network.CurrentMembership.Generation==members&&ReferenceEquals(FightManager.Instance,native)&&native!=null&&!native.IsFake&&
                !Witch.UI.Window.FightUI.IsReset&&native.fightType is not (FightType.Win or FightType.Loss or FightType.Escape)&&
                ReferenceEquals(NativeTurn.GetValue(native),nativeTurn)&&ReferenceEquals(body,FightPlayer.Instance?.Status)&&
                body.CurHp>0&&ReferenceEquals(career.Self,body)&&ReferenceEquals(role,RoleTable.Instance)&&ReferenceEquals(role?.Career,career.dataConfig)&&
                (host.gearRoundNumber.TryGetValue((scope,player.Id,false),out long now)?now:0)==ordinal;
            var work=new OriginalWork{Scope=scope,Player=player.Id,Provider=active.Rule.Provider,Key=key,Live=Open,Returned=wait?.Hold(),
                ReadDeadline=wait==null?0:System.Diagnostics.Stopwatch.GetTimestamp()+5*System.Diagnostics.Stopwatch.Frequency};
            bool announced=false;
            work.Run=()=>
            {
                var next=new Turn(host,active,career,Moment,Definition,Debit,CardTags,source,Open){PaidRound=ordinal,OriginalCareer=OriginalCareer,
                    frozenTradeAction=origin,frozenTradePhysical=frozenTradePhysical,Prelude=wait,PreludeQuote=PreludeQuote};
                try
                {
                    if(!ready(next))
                    {
                        if(!announced)
                        {
                            announced=true;
                            Diag.For(host.log,"career.continuation-pending")?.Write(("original",key),("player",player.Id),("name",name));
                        }
                        return false;
                    }
                    if(!Open())throw new InvalidOperationException("原玩家、身体或回合在执行前结束。");
                    apply(next);Diag.For(host.log, "career.continuation-applied")?.Write(("original", key), ("player", player.Id));return true;
                }
                finally{next.Closed=true;}
            };
            host.originalWork.Add(work);host.PumpOriginalWork();
        }
    }
}
