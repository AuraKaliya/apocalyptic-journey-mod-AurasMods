using System;
using System.Linq;
using System.Globalization;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;

namespace Aura.Core.Records
{
    internal sealed partial class AdventureRecordService
    {
        private string CurrentResources(RecordBook book)
        {
            long revision=contentRevision();
            if(revision==manifestRevision)return manifest;
            var available=effectiveResources();
            var value=new RecordResources{Revision=available.Revision.Value,
                Entries=Array.AsReadOnly(available.Entries.OrderBy(e=>e.Identity.Id.ToString(),StringComparer.Ordinal)
                    .ThenBy(e=>e.Identity.Version).ThenBy(e=>e.Identity.Sha256,StringComparer.Ordinal)
                    .Select(e=>new RecordedResource{Key=e.Identity.Id.ToString(),Version=e.Identity.Version.ToString(),
                        Sha256=e.Identity.Sha256,Kind=e.Descriptor.Kind.ToString()}).ToArray()),
                Unavailable=Array.AsReadOnly(available.Unavailable.OrderBy(p=>p.Key.ToString(),StringComparer.Ordinal)
                    .Select(p=>p.Key+" · "+p.Value.Code).ToArray())};
            foreach(var entry in available.Unavailable)Diag.For(log, "records.resource-unavailable")?.Write(("id", entry.Key), ("reason", entry.Value.Message));
            value.Digest=RecordBook.ResourceDigest(value);book.PutResources(value);
            manifestRevision=revision;manifest=value.Digest;return manifest;
        }
        private void ObserveRandom(DrawReceipt receipt)=>Safe(()=>
        {
            if(!ShouldCapture||!adventure.HasValue||!core.HasLocalPlayer)return;
            if(receipt.Stream.Owner.Kind==OwnerKind.Player)
            {
                if(!PrivateDetailed)return;
            }
            else if(!PublicDetailed&&!PrivateDetailed)return;
            var book=active;
            if(book==null||!receipt.Operation.HasValue||
                !scopes.Contains(adventure.Value,receipt.Stream.Scope)||book.Header.Perspective!=core.LocalPlayer.Id)return;
            string operation=receipt.Operation.Value.Value;
            string stream=receipt.Stream.Provider.Value+"/"+receipt.Stream.Id;
            string step="draw/"+RecordJson.Key(stream,receipt.Stream.Owner.Kind.ToString(),receipt.Stream.Owner.Id);
            var draw=new RecordedDraw{Stream=stream,CursorBefore=receipt.CursorBefore,CursorAfter=receipt.CursorAfter,ChargedUses=receipt.ChargedUses,
                Samples=Array.AsReadOnly(receipt.Samples.ToArray()),Selected=Array.AsReadOnly(receipt.Candidates.ToArray()),Reason=receipt.Failure?.Message??""};
            if(receipt.Stream.Owner.Kind==OwnerKind.Player)
            {
                if(receipt.Stream.Owner.Equals(core.LocalPlayer))Local(RecordObservationKind.PersonalDraw,operation,step,draw:draw);
                return;
            }
            if(!Authority||!nativeOrigin||!core.CanRead(receipt.Stream.Owner))return;
            var f=Fact(RecordEventKind.RandomDraw,operation,step);f.Draw=draw;f.Source=stream;f.Detail=draw.Reason;
            if(draw.Samples.Count==1&&draw.Samples[0]<=int.MaxValue)f.RandomValue=(int)draw.Samples[0];
            Append(f);
        });
        private void ObserveReplica(CombatSettlement item)
        {
            if(!PrivateDetailed||!battle.Equals(item.Target.Battle)||!replicaBattle.Equals(item.Target.Battle)||battleId.Length==0)return;
            Local(RecordObservationKind.ReplicaEffect,item.Operation.Value,item.Step.Value,item.Target.InstanceId,item.HealthAfter,item.ShieldAfter);
        }
        private void ObservePhysicalPlay(ScopeRef scope,OwnerRef player,string play,string instance,string definition,string? target)=>Safe(()=>
        {
            if(!PrivateDetailed||!scope.Equals(battle)||active==null||!core.HasLocalPlayer||!player.Equals(core.LocalPlayer)||active.Header.Perspective!=player.Id)return;
            string operation="card/"+player.Id+"/"+play;
            string id=RecordJson.Key(player.Id,battleId,operation,"physical",RecordObservationKind.PhysicalCardPlay.ToString());
            if(active.Observations.ContainsKey(id))return;
            Local(RecordObservationKind.PhysicalCardPlay,operation,"physical",target??"",source:definition,instance:instance,play:play);
        });
        private void ObservePayment(ScopeRef scope,PublicCardPlay card)=>Safe(()=>
        {
            if(!ShouldCapture||!nativeOrigin||!Authority||active==null||!scope.Equals(battle))return;
            string operation="card/"+card.Player.Id+"/"+card.PlayId;
            var f=Fact(RecordEventKind.CardPaid,operation,"paid");f.ActionId=card.PlayId;f.Source=card.Definition;f.OwnerId=card.Player.Id;
            f.TargetId=card.TargetInstance;f.Paid=card.Paid;f.CardDelayed=card.Delayed;Append(f);
            if(card.ExecutedEffects>0)
            {
                var step=Fact(RecordEventKind.CardEffectProgress,operation,"effects/"+card.ExecutedEffects.ToString(CultureInfo.InvariantCulture));
                step.ActionId=card.PlayId;step.Source=card.Definition;step.OwnerId=card.Player.Id;step.TargetId=card.TargetInstance;
                step.ResolvedSegments=card.ExecutedEffects;Append(step);
            }
        });
        private void ObserveDenial(ScopeRef scope,OwnerRef player,string play,string card,string reason)=>Safe(()=>
        {
            if(PrivateDetailed&&scope.Equals(battle)&&player.Equals(core.LocalPlayer))Local(RecordObservationKind.CardRejected,"card/"+play,"denied",source:card,reason:reason);
        });
        private void ObserveAction(ScopeRef scope,CombatActionReceipt action)=>Safe(()=>
        {
            if(!ShouldCapture||!nativeOrigin||!Authority||active==null||!scope.Equals(battle))return;
            var f=Fact(RecordEventKind.ActionSettled,action.Operation.Value,action.Complete?"action/complete":"action/partial/"+action.Segments.Count.ToString(CultureInfo.InvariantCulture));
            var first=action.Segments.FirstOrDefault();
            if(first!=null&&active.ByStep(battleId,action.Operation.Value,first.Step.Value) is RecordFact original)
            {
                f.ActionId=original.ActionId;f.RoundId=original.RoundId;f.Opening=original.Opening;f.Source=original.Source;
                f.OwnerId=original.OwnerId;f.ControllerId=original.ControllerId;f.ExecutorId=original.ExecutorId;f.ExecutorGeneration=original.ExecutorGeneration;
            }
            f.ResolvedSegments=action.Segments.Count;
            if(!action.Complete){f.Gap=RecordGapKind.State;f.Detail="原行动仍缺少可确认的结算段。";}
            Append(f);
        });
        internal string MediaArchive=>PrivateComplete&&!closed&&active!=null&&adventure.HasValue&&core.HasLocalPlayer&&active.Header.Perspective==core.LocalPlayer.Id?active.Header.Adventure:"";
        internal void Media(RecordedMediaCue cue)=>Safe(()=>
        {
            if(MediaArchive.Length==0)return;
            var origin=begun.Values.LastOrDefault();
            Local(RecordObservationKind.MediaCue,origin?.OperationId??"native/presentation","cue/"+Guid.NewGuid().ToString("N"),mediaCue:cue);
        });
        private void Local(RecordObservationKind kind,string operation,string step,string target="",int? health=null,int? shield=null,RecordedDraw? draw=null,
            RecordedMediaCue? mediaCue=null,string source="",string reason="",string? instance=null,string? play=null,SceneCommit? presentation=null)
        {
            var book=active;
            if(book==null||!core.HasLocalPlayer||book.Header.Perspective!=core.LocalPlayer.Id)return;
            string player=book.Header.Perspective;
            var observation=new RecordObservation{Kind=kind,Id=RecordJson.Key(player,battleId,operation,step,kind.ToString()),
                Player=player,AdventureId=book.Header.Adventure,BattleId=battleId,AfterSequence=book.Head,
                ObservedUtc=RecordJson.Stamp(),OperationId=operation,StepId=step,Target=target,HealthAfter=health,ShieldAfter=shield,Draw=draw,Media=mediaCue,
                Source=source,Detail=reason,CardInstance=instance,PlayId=play,
                PresentationMilliseconds=checked(originMilliseconds+Math.Max(0,clock.ElapsedMilliseconds-originTick))};
            book.PutObservation(observation,presentation);
        }
    }
}
