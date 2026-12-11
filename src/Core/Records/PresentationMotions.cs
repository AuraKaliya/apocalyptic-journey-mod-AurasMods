using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private void ObserveMotion(Action<PresentationSession> observe)
    {
        var state=presentation;
        if(state==null||!Current(state)||!Ready(state.Fight)||!ReferenceEquals(state.Fight,FightManager.Instance))return;
        ObserveSafe(()=>observe(state));
    }
    internal void CardMotion(CardItem item,string kind)=>ObserveMotion(s=>s.Card(item,kind,Ticks));
    internal void EndDrag(CardItem item)=>ObserveMotion(s=>s.EndDrag(item,Ticks));
    internal void CardLayout(FightUI page)=>ObserveMotion(s=>
    {
        if(s.Page!=page||FightUI.cardItemList==null)return;
        var now=Ticks;
        foreach(var item in FightUI.cardItemList)if(item!=null&&!item.hasDone)s.Card(item,ReplayHandLifecycleContractV17.Layout,now);
        s.Dirty=true;
    });
    internal void Popup(string kind,string text,StatusManager target,Vector2 position,string final)=>ObserveMotion(s=>
        s.Cue(ReplayEventTypesV17.DamageTextPresented,Ticks,new ReplayPresentationMessageV17
        {
            Kind=kind,ActorId=target?.InstanceId??"",DisplayText=text,FinalDisplayText=final,
            ScreenPosition=new ReplayVector2Q16V17{X=(int)Math.Round(position.x*65536d),Y=(int)Math.Round(position.y*65536d)},
            DurationTicks=2_500_000
        }));
    internal void PlayEffect(IStatusManager actor,List<IStatusManager> targets,string name)=>ObserveMotion(s=>s.Effect(actor,targets,name,Ticks));

    private sealed partial class PresentationSession
    {
        private sealed class Motion
        {
            internal long Start,Sequence,Last;
            internal IStatusManager.AnimatedState Animation;
            internal int Stationary;
            internal ReplayPresentationMessageV17 Message=null!;
            internal CardItem? Item;
            internal StatusManager? Body;
        }
        private readonly List<ReplayJournalEventV17> pending=new();
        private readonly Dictionary<int,Motion> cards=new();
        private readonly Dictionary<string,Motion> actors=new(StringComparer.Ordinal);
        private readonly List<int> finishedCards=new();
        private readonly List<string> finishedActors=new();
        private long cueSequence;
        private long nextSample;
        internal void Cue(string type,long time,ReplayPresentationMessageV17 message,long sequence=0)
        {
            message.TruthEventSequence=sequence>0?sequence:Book.Head;
            var source=Book.Facts.TryGetValue(message.TruthEventSequence,out var f)?f.Fact.OperationId:"";
            pending.Add(new ReplayJournalEventV17{Lane=ReplayJournalLanesV17.Presentation,Sequence=++cueSequence,
                EventId=capture+"/"+cueSequence,TransactionId=source,TimeTicks=time,EventType=type,
                ActorId=message.ActorId,Presentation=message});
            owner.performance?.Count("cues");
        }
        internal void Effect(IStatusManager actor,List<IStatusManager> targets,string name,long now)
        {
            if(string.IsNullOrWhiteSpace(name)||actor is not StatusManager from)return;
            string descriptor=catalog.RegisterEffect(name);
            if(descriptor.Length==0)return;
            var ids=targets?.OfType<StatusManager>().Where(x=>x!=null).Select(x=>x.InstanceId).Distinct().ToList()??new List<string>();
            if(ids.Count==0)ids.Add(from.InstanceId);
            foreach(var id in ids)
                Cue(ReplayEventTypesV17.EffectPresented,now,new ReplayPresentationMessageV17{
                    ActorId=from.InstanceId,TargetIds=new List<string>{id},EffectDescriptorId=descriptor,Kind="NativeResource"});
        }
        internal void Card(CardItem item,string kind,long now)
        {
            if(item==null||item.dataConfig==null||item.GetComponentInParent<FightUI>()!=Page)return;
            int key=item.GetInstanceID();
            if(cards.TryGetValue(key,out var old))
            {
                if(kind==ReplayHandLifecycleContractV17.Layout&&old.Message.Kind!=kind)return;
                End(old,now);
            }
            var view=ReplayFactCaptureV17.CaptureCardView(item,catalog);
            var motion=new Motion{Item=item,Start=now,Sequence=Book.Head,
                Message=new ReplayPresentationMessageV17{Kind=kind,CardView=view,DescriptorId=view.DescriptorId,SourceZone=view.Zone,
                    SourceSlot=view.Order,SourceInstanceId=view.CardInstanceId,VisualInstanceId=key.ToString(),Value=view.DisplayedCost}};
            cards[key]=motion;SampleCard(motion,now);
        }
        internal void EndDrag(CardItem item,long now)
        {
            if(item==null||!cards.TryGetValue(item.GetInstanceID(),out var motion)||motion.Message.Kind!="Drag"||
                !ReferenceEquals(motion.Item,item))return;
            if(motion.Last!=now)SampleCard(motion,now);
            End(motion,now);cards.Remove(item.GetInstanceID());Dirty=true;
        }
        private void SampleCard(Motion motion,long now)
        {
            var sample=ReplayFactCaptureV17.CaptureCardTransformSample(motion.Item,now-motion.Start,catalog.Scene.ReferenceWidth,catalog.Scene.ReferenceHeight);
            if(sample!=null)
            {
                var samples=motion.Message.TransformSamples;
                var prior=samples.Count==0?null:samples[samples.Count-1];
                bool still=prior!=null&&prior.CanvasPosition.X==sample.CanvasPosition.X&&prior.CanvasPosition.Y==sample.CanvasPosition.Y&&
                    prior.RotationZQ16==sample.RotationZQ16&&prior.LocalScale.X==sample.LocalScale.X&&prior.LocalScale.Y==sample.LocalScale.Y&&
                    prior.AlphaQ16==sample.AlphaQ16&&prior.MaterialFadeQ16==sample.MaterialFadeQ16;
                motion.Stationary=still?motion.Stationary+1:0;
                if(motion.Stationary>1)samples[samples.Count-1]=sample;
                else samples.Add(sample);
            }
            motion.Last=now;
        }
        private void End(Motion motion,long now)
        {
            var message=motion.Message;
            message.DurationTicks=Math.Max(1,now-motion.Start);
            if(message.Kind==ReplayHandLifecycleContractV17.Layout&&message.TransformSamples.Count<=2&&motion.Stationary>0)return;
            if(message.TransformSamples.Count>0)Cue(ReplayEventTypesV17.CardMotionPresented,motion.Start,message,motion.Sequence);
            else if(message.WorldTransformSamples.Count>0)Cue(ReplayEventTypesV17.ActorAnimationPresented,motion.Start,message,motion.Sequence);
        }
        // Only active movements get transform samples. Nothing is serialized each frame while the player thinks.
        private void SampleMotions(long now)
        {
            if(now<nextSample)return;
            nextSample=now+40_000;
            AimSample();
            foreach(var pair in cards)
            {
                var motion=pair.Value;
                if(motion.Item!=null&&motion.Item.isActiveAndEnabled&&motion.Last!=now)SampleCard(motion,now);
                bool drag=motion.Message.Kind=="Drag";
                if(motion.Item==null||!motion.Item.isActiveAndEnabled||motion.Stationary>=4&&motion.Message.Kind==ReplayHandLifecycleContractV17.Layout||
                    !drag&&now-motion.Start>=800_000)
                {End(motion,now);finishedCards.Add(pair.Key);Dirty=true;}
                else if(drag&&now-motion.Start>=3_000_000)
                {
                    // Bound individual chunks without truncating a held gesture. The prior chunk is now immutable.
                    var previous=motion.Message;
                    End(motion,now);
                    motion.Start=now;motion.Sequence=Book.Head;motion.Stationary=0;
                    motion.Message=new ReplayPresentationMessageV17{Kind="Drag",CardView=previous.CardView,
                        DescriptorId=previous.DescriptorId,SourceZone=previous.SourceZone,SourceSlot=previous.SourceSlot,
                        SourceInstanceId=previous.SourceInstanceId,VisualInstanceId=previous.VisualInstanceId,Value=previous.Value};
                    SampleCard(motion,now);
                }
            }
            foreach(var key in finishedCards)cards.Remove(key);
            finishedCards.Clear();
            foreach(var pair in actors)
            {
                var body=pair.Value.Body;
                if(body==null||!Fight.statuses.TryGetValue(pair.Key,out var present)||body!=present||
                    body._animatedState!=pair.Value.Animation||now-pair.Value.Start>=5_000_000)
                {End(pair.Value,now);finishedActors.Add(pair.Key);Dirty=true;}
            }
            foreach(var key in finishedActors)actors.Remove(key);
            finishedActors.Clear();
            foreach(var pair in Fight.statuses)
            {
                var body=pair.Value;
                if(body==null||body._animatedState==IStatusManager.AnimatedState.Idle)continue;
                if(!actors.TryGetValue(pair.Key,out var motion))
                {
                    motion=new Motion{Body=body,Start=now,Sequence=Book.Head,Animation=body._animatedState,Message=new ReplayPresentationMessageV17
                        {ActorId=pair.Key,AnimationState=body._animatedState.ToString(),Kind="Animation"}};
                    actors.Add(pair.Key,motion);
                }
                var sample=ReplayFactCaptureV17.CaptureWorldTransformSample(body,now-motion.Start);
                if(sample!=null)motion.Message.WorldTransformSamples.Add(sample);
            }
        }
        private void EndMotions(long now)
        {
            foreach(var m in actors.Values)End(m,now);
            foreach(var m in cards.Values)End(m,now);
            actors.Clear();cards.Clear();
        }
    }
}
