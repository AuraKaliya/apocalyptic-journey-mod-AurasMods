using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    // Only the payer receives this projection. The draw order sent to each beneficiary stays separate.
    internal sealed class SequenceView
    {
        public string Id="",Room="",Payer="",Digest="",Failure="";
        public long Membership;
        public int Gate,Revision;
    }
    internal sealed class PartySequence
    {
        internal SequenceView View=null!;
        internal string Rule="",Play="";
        internal int Step;
        internal int[] Draws=Array.Empty<int>();
        internal string[] Members=Array.Empty<string>();
        private bool started;
        private readonly HashSet<string> awaiting=new(StringComparer.Ordinal);
        internal void Seek(int from)
        {
            while(from<Draws.Length&&Draws[from]==0)from++;
            View.Gate=from;
            started=false;
        }
        internal bool BeginDraw(int stage)
        {
            if(View.Failure.Length!=0||started||stage!=View.Gate||stage>=Draws.Length||Members.Length==0)return false;
            started=true;
            awaiting.UnionWith(Members);
            return true;
        }
        internal bool Returned(int stage,string recipient)
        {
            if(View.Failure.Length!=0||!started||stage!=View.Gate||!awaiting.Remove(recipient))return false;
            if(awaiting.Count==0)Seek(stage+1);
            return true;
        }
    }
    private sealed class OwnerSequence
    {
        internal CombatCardService.CardEffectHold Hold=null!;
        internal CombatCardService.PlayAttempt Paid=>Hold.Paid;
        internal SequenceCursor Cursor=null!;
        internal string Digest="";
        internal Func<bool> Live=null!;
        internal Action<int?> Invoke=null!;
        internal Action<string> Notice=null!;
        internal string? Failure;
        internal readonly SequenceWait Wait=new();
    }
    internal enum WaitDecision { Await, Refresh, Uncertain }
    internal sealed class SequenceWait
    {
        // Time is used solely to give an unconfirmed operation a terminal result; it cannot confirm a draw.
        private long lastChange,probe;
        private int checkpoint=int.MinValue;
        internal WaitDecision Check(int progress,long now)
        {
            if(progress!=checkpoint){checkpoint=progress;lastChange=now;probe=now;}
            if(now-lastChange>=90*System.Diagnostics.Stopwatch.Frequency)return WaitDecision.Uncertain;
            if(now-probe<5*System.Diagnostics.Stopwatch.Frequency)return WaitDecision.Await;
            probe=now;return WaitDecision.Refresh;
        }
    }
    internal sealed class SequenceCursor
    {
        private readonly int[] draws;
        private int awaiting=-1;
        private bool running,finished;
        internal int Position {get;private set;}
        internal SequenceCursor(int[] frozen){draws=frozen;}
        internal bool Advance(int hostGate,Action<int> effect,Action<int> startDraw,Action finish)
        {
            if(finished)return true;
            if(running||awaiting>=0&&hostGate<=awaiting)return false;
            running=true;
            try
            {
                awaiting=-1;
                while(Position<draws.Length)
                {
                    int index=Position++;
                    if(draws[index]>0&&hostGate!=index)throw new InvalidOperationException("主机队伍抽牌步骤不符。");
                    effect(index);
                    if(draws[index]==0)continue;
                    awaiting=index;
                    startDraw(index);
                    return false;
                }
                finish();
                finished=true;
                return true;
            }
            finally{running=false;}
        }
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),PartySequence> partySequences=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),SequenceView> receivedSequences=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),OwnerSequence> ownerSequences=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),SequenceWait> waitingPartyStages=new();
    private IDisposable? sequenceProjection;

    private static string SequenceId(string rule,string payer,string play,int step)=>
        AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{rule,payer,play,step}));
    private static string SequenceDigest(IReadOnlyList<int> draws)=>AtomicFileStore.Key(JsonConvert.SerializeObject(draws));
    private void AddPartySequence(ScopeRef battle,string rule,string payer,string play,int step,CareerPartyResult result,string[] members)
    {
        string id=SequenceId(rule,payer,play,step);
        var room=network.CurrentMembership;
        var draws=result.OrderedDraws!.ToArray();
        var seq=new PartySequence{Rule=rule,Play=play,Step=step,Draws=draws,Members=members,View=new SequenceView{
            Id=id,Payer=payer,Room=room.RoomId,Membership=room.Generation,Digest=SequenceDigest(draws),
            Failure=result.SequenceFailure??(members.Contains(payer)?"":"原出牌者已离开本场战斗。")}};
        seq.Seek(0);
        partySequences[(battle,id)]=seq;
        if(seq.View.Failure.Length==0&&seq.View.Gate<draws.Length)waitingPartyStages[(battle,id)]=new SequenceWait();
    }
    private void RejectPartySequence(ScopeRef battle,string rule,string payer,string play,int step)
    {
        var rejected=new CareerPartyResult("",0,null,Array.Empty<int>(),"原出牌的队伍效果无法核实。");
        AddPartySequence(battle,rule,payer,play,step,rejected,Array.Empty<string>());
        network.ProjectionsChanged();
    }
    private void AddTeamOrder(ScopeRef scope,string rule,string payer,string play,int step,int count,string member,string sequence,int stage)
    {
        var room=network.CurrentMembership;
        string id=sequence.Length==0?
            AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{rule,payer,play,step.ToString(System.Globalization.CultureInfo.InvariantCulture),member})):
            SequenceOrderId(sequence,stage,member);
        var order=new TeamOrder{Id=id,Room=room.RoomId,Membership=room.Generation,Receiver=member,Payer=payer,Rule=rule,
            Play=play,Step=step,Count=count,Sequence=sequence,Stage=stage};
        teamOrders.Add((scope,id),order);
        if(member==scopes.LocalPlayer.Id)localOrders.Add((scope,id),order);
    }
    private static string SequenceOrderId(string sequence,int stage,string receiver)=>
        AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{sequence,stage,receiver}));
    private const string SequenceChannel="Combat.CareerPartySequence.v1";
    private void EndPartySequence(ScopeRef scope,PartySequence seq,string reason)
    {
        waitingPartyStages.Remove((scope,seq.View.Id));
        if(seq.View.Failure.Length!=0)return;
        seq.View.Failure=reason;
        foreach(string member in seq.Members)
            if(teamOrders.TryGetValue((scope,SequenceOrderId(seq.View.Id,seq.View.Gate,member)),out var order))order.Cancelled=true;
    }
    private void ConfigurePartySequences()
    {
        cards.PaymentProofRefused+=PartyPaymentRefused;
        RegisterPartySignals();
        void Receive(ScopeRef scope,IReadOnlyDictionary<string,string?> changes)
        {
            var room=network.CurrentMembership;
            if(!room.Connected||room.IsHost)return;
            foreach(var entry in changes)
            {
                var key=(scope,entry.Key);
                if(entry.Value==null){receivedSequences.Remove(key);continue;}
                var view=JsonConvert.DeserializeObject<SequenceView>(entry.Value);
                if(view!=null&&view.Id==entry.Key&&view.Payer==room.LocalMember&&view.Room==room.RoomId&&
                    view.Membership==room.Generation&&view.Gate>=0)receivedSequences[key]=view;
            }
        }
        sequenceProjection=network.RegisterMemberProjection(SequenceChannel,(scope,member)=>
        {
            var room=network.CurrentMembership;
            return partySequences.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.View.Payer==member&&p.Value.View.Room==room.RoomId&&
                p.Value.View.Membership==room.Generation).ToDictionary(p=>p.Key.Id,p=>JsonConvert.SerializeObject(p.Value.View));
        },Receive,replace:Receive);
    }
    private void PartyPaymentRefused(ScopeRef scope,string play,int[] steps,string reason)
    {
        foreach(var entry in ownerSequences.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Paid.Play==play&&
            steps.Contains(p.Value.Hold.Number)&&!receivedSequences.ContainsKey(p.Key)))
            entry.Value.Failure="主机拒绝原牌效果回执。"+reason;
    }
    private sealed partial class Turn:ICareerPartySequenceTurn
    {
        public void RunPartySequence(IReadOnlyList<int> draws,Action<ICareerBoardTurn,int> effect,Action<ICareerBoardTurn>? completed=null)
        {
            Check();
            if(draws==null||effect==null||draws.Any(n=>n<0||n>4096))throw new ArgumentException("Invalid party sequence.");
            if(Moment!=CareerMoment.Card||!host.partyRules.TryGetValue(active.Rule.Spec.Career,out var rule)||rule.Rule!=active.Rule||
                !rule.Holders.ContainsKey(source)||!rule.Ids.Contains(Definition))throw new InvalidOperationException("No party rule for the original card.");
            if(ActorFrame!=null)
            {
                var board=ActorFrame;var membership=host.network.CurrentMembership;
                if(!host.scopes.IsAuthority||!board.Live())return;
                string identity=active.Rule.Spec.Career+"/"+rule.Version;
                for(int index=0;index<draws.Count&&board.Live();index++)
                {
                    effect(this,index);
                    if(draws[index]<=0||!board.Live())continue;
                    board.Draw(draws[index]);
                    host.DrawPlayerSeats?.Invoke(Battle,draws[index]);
                    foreach(var member in membership.Members.Where(host.AliveMember).Distinct())
                        host.AddTeamOrder(Battle,identity,Player.Id,board.Action+"/"+board.Step,index+1,draws[index],member,"",0);
                    host.network.ProjectionsChanged();
                }
                if(board.Live())completed?.Invoke(this);
                return;
            }
            var battle=Battle;var player=Player;
            var hold=host.cards.HoldOriginalEffect(battle,player,executor,Definition);
            if(hold==null)return;
            string id=SequenceId(active.Rule.Spec.Career+"/"+rule.Version,player.Id,hold.Paid.Play,hold.Number);
            if(host.ownerSequences.ContainsKey((battle,id))){hold.Return();return;}
            var room=host.network.CurrentMembership;
            string roomId=room.RoomId;long generation=room.Generation;
            bool Live()=>OriginalBoard(battle,player,roomId)&&host.network.CurrentMembership.Generation==generation&&
                host.Live(active)&&host.partyRules.TryGetValue(active.Rule.Spec.Career,out var current)&&current==rule;
            void Invoke(int? index)
            {
                var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live)
                    {OriginalFieldTargets=OriginalFieldTargets,OriginalCareer=HasCareer};
                try{if(index.HasValue)effect(next,index.Value);else completed?.Invoke(next);}
                finally{next.Closed=true;}
            }
            var frozen=draws.ToArray();
            host.ownerSequences.Add((battle,id),new OwnerSequence{Hold=hold,Cursor=new SequenceCursor(frozen),Digest=SequenceDigest(frozen),
                Live=Live,Invoke=Invoke,Notice=reason=>
                {
                    var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live);
                    try{next.Notice(reason);}finally{next.Closed=true;}
                }});
        }
    }
    private void TickPartySequences()
    {
        PumpPartySignals();
        var now=System.Diagnostics.Stopwatch.GetTimestamp();
        foreach(var row in waitingPartyStages.ToArray())
        {
            var seq=partySequences[row.Key];
            switch(row.Value.Check(seq.View.Gate,now))
            {
                case WaitDecision.Refresh:
                    network.RetryMemberProjection(SequenceChannel,seq.View.Payer);
                    foreach(string member in seq.Members)network.RetryMemberProjection("Combat.CareerPartyDraws.v1",member);
                    break;
                case WaitDecision.Uncertain:
                    EndPartySequence(row.Key.Scope,seq,"原步骤逾期未取得完整的队伍抽牌回执，已停止后续效果。");
                    network.ProjectionsChanged();break;
            }
        }
        foreach(var row in ownerSequences.ToArray())
        {
            var key=row.Key;var owner=row.Value;
            string? failure=null;
            try
            {
                if(owner.Failure!=null)failure=owner.Failure;
                else if(!owner.Live())failure="原战斗、出牌者或队伍成员已变更。";
                else if(owner.Paid.PreludeFailure!=null||owner.Paid.Finished&&!owner.Paid.Successful.Contains(owner.Hold.Number))
                    failure="原生未确认本次牌效完成。";
                else
                {
                    SequenceView? view;
                    if(network.CurrentMembership.Connected&&!network.CurrentMembership.IsHost)receivedSequences.TryGetValue(key,out view);
                    else view=partySequences.TryGetValue(key,out var seq)?seq.View:null;
                    var wait=owner.Wait.Check(view?.Revision??-1,now);
                    if(wait==WaitDecision.Refresh&&network.CurrentMembership.Connected&&!network.CurrentMembership.IsHost)
                    {
                        network.RequestProjection(SequenceChannel,key.Scope);
                        network.RequestProjection("Combat.CareerPartyDraws.v1",key.Scope);
                    }
                    if(view!=null&&view.Failure.Length!=0)failure=view.Failure;
                    else if(wait==WaitDecision.Uncertain)failure="原牌的逐步确认逾期，队伍效果待核对。";
                    else if(view==null)continue;
                    else if(view.Digest!=owner.Digest)failure="原出牌者与主机的逐步抽牌记录不一致。";
                    else if(owner.Paid.Continuations.Count>1&&owner.Paid.Steps.Take(owner.Hold.Number-1).Any(owner.Paid.Continuations.ContainsKey))continue;
                    else if(!AdvanceSequence(key.Scope,key.Id,owner,view))continue;
                }
            }
            catch(Exception ex){failure=ex.GetBaseException().Message;}
            ownerSequences.Remove(key);
            if(failure!=null)
            {
                Diag.For(log,"career.team-sequence-ended")?.Write(("scope",key.Scope.InstanceId),("play",owner.Paid.Play),("stage",owner.Cursor.Position),("reason",failure));
                try{if(owner.Live())owner.Notice(failure);}catch(Exception ex){Diag.For(log,"career.team-notice-failed")?.Write(("reason",ex.GetBaseException().Message));}
            }
            owner.Hold.Return(failure);
        }
    }
    private bool AdvanceSequence(ScopeRef scope,string id,OwnerSequence owner,SequenceView view)
    {
        void Invoke(int? index)
        {
            if(!owner.Live())throw new InvalidOperationException("原战斗或出牌者已失效。");
            owner.Hold.Run(()=>owner.Invoke(index));
        }
        return owner.Cursor.Advance(view.Gate,index=>Invoke(index),
            stage=>SendPartySignal(scope,new PartySignal{Sequence=id,Kind=PartySignal.Start,Stage=stage}),()=>Invoke(null));
    }
    private void ReleasePartySequences(ScopeRef scope)
    {
        foreach(var key in ownerSequences.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())
        {
            var local=ownerSequences[key];ownerSequences.Remove(key);
            local.Hold.Return("原战斗已结束。");
        }
        foreach(var key in receivedSequences.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())receivedSequences.Remove(key);
        foreach(var key in partySequences.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())partySequences.Remove(key);
        foreach(var key in waitingPartyStages.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())waitingPartyStages.Remove(key);
        foreach(var key in pendingPartySignals.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())pendingPartySignals.Remove(key);
    }
    private void ClosePartySequences()
    {
        cards.PaymentProofRefused-=PartyPaymentRefused;sequenceProjection?.Dispose();
        foreach(var scope in ownerSequences.Keys.Select(k=>k.Scope).Distinct().ToArray())ReleasePartySequences(scope);
        partySequences.Clear();waitingPartyStages.Clear();receivedSequences.Clear();pendingPartySignals.Clear();
    }
}
