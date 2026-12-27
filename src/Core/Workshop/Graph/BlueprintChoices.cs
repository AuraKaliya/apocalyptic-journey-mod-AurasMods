using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Witch.UI.Window;

namespace Aura.Core.Workshop.Graph;

public sealed partial class BlueprintExecution
{
    private ScopeRef? request;
    private int choiceNumber;
    private (OperationId Op,string Card)? waitingForArrival;
    private sealed class Pick
    {
        internal string Id="",Label="";
        internal DataConfig Data=null!;
        internal CardItem? Hand;
    }

    public void Choose(string effect,int count,Action completed,Action cancelled)
    {
        if(!Active||request.HasValue||count<0||count>64||runtime.Cards.Source is not NativeCombatCards original)
        {cancelled();return;}
        var zone=effect switch { "Discard" or "Burn"=>CardZone.Hand,"SelectFromDeck"=>CardZone.DrawPile,
            "SelectFromDiscard"=>CardZone.Discard,_=>throw new ArgumentException("不支持的私有选牌区。") };
        var cards=original.Read(runtime.Cards.Player).Cards.Where(c=>c.Zone==zone).OrderBy(c=>c.Position).Select(c=>
        {
            var data=original.OriginalPhysicalCard(c.Id);
            return data==null?null:new Pick { Id=c.Id,Data=data,Label=data.data.GetValueOrDefault("Name",c.Definition),
                Hand=zone==CardZone.Hand?original.BlueprintHand(c.Id):null };
        }).ToArray();
        if(cards.Any(c=>c==null||zone==CardZone.Hand&&c.Hand==null)){cancelled();return;}
        var candidates=cards.OfType<Pick>().ToArray();
        int wanted=Math.Min(count,candidates.Length);
        if(wanted==0){completed();return;}
        var selected=new List<Pick>();
        bool ended=false;
        bool Present(Pick p)=>Active&&original.Read(runtime.Cards.Player).Find(p.Id)?.Zone==zone&&
            ReferenceEquals(original.OriginalPhysicalCard(p.Id),p.Data)&&(zone!=CardZone.Hand||
            p.Hand!=null&&ReferenceEquals(original.BlueprintHand(p.Id),p.Hand)&&ReferenceEquals(p.Hand.dataConfig,p.Data));
        void Cancel()
        {
            if(ended)return;
            ended=true;cancelled();
        }
        void Next()
        {
            request=null;
            if(ended)return;
            if(!Active||selected.Any(p=>!Present(p))){Cancel();return;}
            if(selected.Count==wanted)
            {
                ended=true;
                int index=0;
                void ApplyNext()
                {
                    try
                    {
                        if(!Active){cancelled();return;}
                        if(waitingForArrival is { } pending)
                        {
                            var row=runtime.Cards.BlueprintArrival(scope,pending.Op,pending.Card);
                            if(row.Outcome is HandOutcome.Queued or HandOutcome.Waiting){runtime.Later(ApplyNext);return;}
                            waitingForArrival=null;
                            if(row.Outcome is HandOutcome.Cancelled or HandOutcome.Rejected or HandOutcome.NeedsReconciliation)
                                throw new InvalidOperationException(row.Reason);
                        }
                        while(index<selected.Count)
                        {
                            var p=selected[index++];
                            if(!Present(p))throw new InvalidOperationException("选中的原卡在执行前离开了原牌区。");
                            if(zone==CardZone.Hand)
                            {
                                var destination=original.MoveBlueprintHand(p.Id,p.Hand!,p.Data,effect=="Burn");
                                Diag.For(runtime.Log, "work.card-moved")?.Write(
                                    ("operation", Id), ("physical", p.Id), ("effect", effect),
                                    ("destination", destination));
                            }
                            else
                            {
                                var op=runtime.Cards.TakeBlueprintCard(scope,Id,++choiceNumber,p.Id,zone);
                                waitingForArrival=(op,p.Id);
                                runtime.Later(ApplyNext);
                                return;
                            }
                        }
                        if(Active)completed();else cancelled();
                    }
                    catch(Exception e){Diag.For(runtime.Log, "work.choice-incomplete")?.Write(("operation", Id), ("reason", e.GetBaseException()));cancelled();}
                }
                ApplyNext();
                return;
            }
            var available=candidates.Where(p=>!selected.Contains(p)&&Present(p)).ToArray();
            if(available.Length<wanted-selected.Count){Cancel();return;}
            string name=effect switch{"Discard"=>"丢弃手牌","Burn"=>"焚毁手牌","SelectFromDeck"=>"从抽牌堆选牌",_=>"从弃牌堆选牌"};
            string id="Blueprint/"+Id+"/"+(++choiceNumber);
            var next=runtime.Choices.Request(new ChoiceRequest(id,scope,name+"　"+(selected.Count+1)+"/"+wanted,
                available.Select((p,i)=>new ChoiceOption(p.Id,p.Label+"　#"+(i+1)))), chosen=>
            {
                var pick=available.FirstOrDefault(p=>p.Id==chosen);
                if(pick==null||!Present(pick))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"这张实牌已离开原区。");
                selected.Add(pick);return Result<Unit>.Success(Unit.Value);
            }, state=>
            {
                if(closed)return;
                if(state.Status==ChoiceStatus.Submitted)runtime.Later(Next);
                else if(state.Status is ChoiceStatus.Cancelled or ChoiceStatus.Invalidated)runtime.Later(Cancel);
            });
            if(!next.IsSuccess){Cancel();return;}
            if(closed)runtime.Scopes.Close(next.Value);else request=next.Value;
        }
        Next();
    }
    private void CancelChoice()
    {
        if(waitingForArrival is { } take){waitingForArrival=null;runtime.Cards.ReleaseBlueprintWait(scope,take.Op,take.Card);}
        InvalidateChoice(runtime.Scopes,ref request);
    }
    internal static void InvalidateChoice(ScopeCatalog scopes,ref ScopeRef? issued)
    {
        // Ending the issuing execution invalidates its interaction even when another
        // choice or a read-only inspector owns input. The router promotes the next live entry.
        if(issued is not ScopeRef pending)return;
        issued=null;
        scopes.Close(pending);
    }
}
