using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private IEnumerable<VisibleHandCard> PendingCards(TrialChoice prompt)
    {
        var position=Trial!.Position;
        return prompt.Kind switch{TrialChoiceKind.FromDeck=>position.Deck,TrialChoiceKind.FromDiscard=>position.Discard,_=>position.Snapshot.Hand};
    }
    private ViewComponent ChoicePane(TrialChoice choice)
    {
        bool random=choice.Kind==TrialChoiceKind.Random;
        string title=choice.Kind switch{TrialChoiceKind.Random=>"指定随机目标",TrialChoiceKind.Discard=>"选择丢弃的手牌",
            TrialChoiceKind.Burn=>"选择焚毁的手牌",TrialChoiceKind.FromDeck=>"从抽牌堆选牌",_=>"从弃牌堆选牌"};
        int cap=random?6:3;
        choicePage=Math.Clamp(choicePage,0,(choice.Candidates.Count-1)/cap);
        var rows=new List<ViewComponent>();
        var snap=Trial!.Position.Snapshot;
        for(int i=choicePage*cap;i<Math.Min(choice.Candidates.Count,(choicePage+1)*cap);i++)
        {
            string id=choice.Candidates[i];bool chosen=trialSelection.Contains(id);
            string label=(chosen?choice.Count==1?"✓  ":"已选 "+(trialSelection.IndexOf(id)+1)+"  ":"");
            if(random)
            {
                var u=snap.Units.First(c=>c.InstanceId==id);
                rows.Add(Band("TrialUnit/"+i,chosen?"TraceOn":"Trace",new[]{-5,-5},GraphAction("T/Choice/"+i,label+u.Name,true,chosen),
                    Label("TargetStats/"+i,"生命 "+u.Health+" / "+u.MaxHealth+"\n护盾 "+u.Shield)));
            }
            else
            {
                var card=PendingCards(choice).First(c=>c.InstanceId==id);
                var read=Trials.PracticeCard(Trial.Position,card.InstanceId);
                var work=read.IsSuccess?read.Value:null;
                rows.Add(Band("ChoiceCard/"+i,chosen?"TraceOn":"Trace",new[]{120,-1},work==null?Label("CardIndex/"+i,"第 "+(i+1)+" 张"):ProofOf("ChoiceProof/"+i,work),
                    GraphAction("T/Choice/"+i,label+(i+1)+" · "+card.Name,true,chosen)));
            }
        }
        return Stack("TrialOptions","Trial",new[]{42,44,50,-1,43,52,46},
            Head("InputChoice",title),Label("Center/Waiting","等待输入    "+trialSelection.Count+" / "+choice.Count),
            Hint("TrialSelection",choice.Candidates.Count+" 项候选 · 确定前可以改选"),
            Stack("WaitingList","Tight",Enumerable.Repeat(-1,rows.Count).ToArray(),rows.ToArray()),
            Line("ChoicePager",Command("T/PrevChoice","上一页",choicePage>0),Command("T/NextChoice","下一页",(choicePage+1)*cap<choice.Candidates.Count)),
            Hint("ChoiceScope",random?"仅指定本次随机结果，不改变真实战斗。":"只影响当前试算，取消后不移动卡牌。"),Line("SubmitChoice",Command("T/Cancel","取消试算"),
                GuiControls.Primary("T/Accept","确定并继续",trialSelection.Count==choice.Count)));
    }
    private Result<Unit> TrialAction(string key,string value)
    {
        var bits=key.Split('/');int i=bits.Length>2&&int.TryParse(bits[2],out var n)?n:-1;
        string op=bits.Length>1?bits[1]:key;
        switch(op)
        {
            case "Back":
                trialPage=trialPage switch{"Cards"=>"Order","Buffs" or "Order" or "Delete" or "Save"=>"Scene",_=>""};
                if(trialPage.Length==0)stagedScene=null;
                return Message("");
            case "LoadTargets":return ReadBattle();
            case "Check":CheckBattle();return Message(snapshotChanged?"战局已变化，原快照仍然保留。":"战斗快照仍与当前可见状态相同。");
            case "Copy" when frozen!=null:return EditPractice(CopySnapshot());
            case "Practice":if(useSnapshot)answersByCard.Clear();useSnapshot=false;ResetTrial(false);return Message("");
            case "Scene":return EditPractice(CopyScene(practice));
            case "PreviewExample" when !useSnapshot:case "PreviewBattle" when useSnapshot:return RunTrial();
            case "SampleEnemy":practice.Target=practice.Actors.FindIndex(a=>a.Side==VisibleSide.Enemy);ResetTrial(false);return Message("");
            case "SampleFriend":knownTargets="ally";return Message("下一次随机友方指定为练习伙伴。");
            case "Manual":case "Random":case "Repeat":
                randomMode=op=="Random"?1:op=="Repeat"?2:0;knownTargets="";
                return Message(randomMode==2?"复用上次已确认的选择。候选变化时将暂停。":"");
            case "Direct":case "StepMode":stepMode=op=="StepMode";showTrace=stepMode;return Refresh();
            case "ClearTarget":practice.Target=-1;activeTarget="";ResetTrial(false);return Message("");
            case "Targets":trialPage="Targets";return Refresh();
            case "Target" when trialPage=="Targets"&&i>=0:
                if(useSnapshot)activeTarget=frozen!.Snapshot.Units[i].InstanceId;
                else practice.Target=i;
                trialPage="";
                if(plays.Count>1&&Trial?.Outcome!=TrialOutcome.Complete){PopPlay();trialPage="Continue";}
                else if(Trial==null||Trial.Outcome!=TrialOutcome.Complete)ResetTrial(false);
                return Message("已选择下次试算的目标。");
            case "Trace":showTrace=!showTrace;return Refresh();
            case "Resize":traceSize=1-traceSize;return Refresh();
            case "Next":Advance(false,true);return TrialRefresh();
            case "Prev":if(traceIndex>0)traceIndex--;return TrialRefresh();
            case "Run":case "RunTo": Advance(true,true);return TrialRefresh();
            case "Row" when i>=0&&i<=visibleSteps:
                traceIndex=i;return LocateTrial(i==visibleSteps?Trial?.Node??"":ActiveStep?.Node??"");
            case "Problem":return LocateTrial(Trial?.Node??"");
            case "Locate":return LocateTrial(ActiveNode);
            case "Pin":case "Break":
                string id=op=="Pin"||selectedNode.Length==0?ActiveNode:selectedNode;
                if(id.Length==0)return Message("请先选择一个执行节点。");
                if(!breakpoints.Add(id))breakpoints.Remove(id);
                return Message(breakpoints.Contains(id)?"已设置临时断点，运行时会在执行前暂停。":"已取消临时断点。");
            case "PrevChoice":choicePage--;return Refresh();
            case "NextChoice":choicePage++;return Refresh();
            case "Choice" when PendingChoice is {} pending&&i>=0&&i<pending.Candidates.Count:
                var option=pending.Candidates[i];
                if(!trialSelection.Remove(option))
                {
                    if(pending.Count==1)trialSelection.Clear();
                    if(trialSelection.Count>=pending.Count)return Message("请先取消一项已选内容。");
                    trialSelection.Add(option);
                }
                return Refresh();
            case "Accept" when PendingChoice is {} input&&trialSelection.Count==input.Count:
                choicePage=0;return ExecuteTrial(Trial!.Choices.Concat(new[]{input.Choose(trialSelection.ToArray())}).ToArray(),visibleSteps);
            case "PreviousCard":case "Cancel":
                PopPlay();return TrialRefresh();
            case "Continue":trialPage="Continue";practiceSearch="";return Refresh();
            case "Search" when trialPage=="Buffs":statusQuery=value;statePage=0;return Refresh();
            case "StatesPrev" when trialPage=="Buffs":statePage--;return Refresh();
            case "StatesNext" when trialPage=="Buffs":statePage++;return Refresh();
            case "Search":practiceSearch=value;return Refresh();
            case "Play" when trialPage=="Continue"&&Trial!=null&&i>=0&&i<trialCandidates.Count:
                var h=Trial.Position.Snapshot.Hand.FirstOrDefault(x=>x.InstanceId==trialCandidates[i]);
                if(h==null)return Message("手牌已变化。");
                var held=Trials.PracticeCard(Trial.Position,h.InstanceId);
                return held.IsSuccess?RunTrial(true,held.Value,h.InstanceId):Fault(held.Error);
            case "Work" when i>=0&&i<trialCandidates.Count:
                var work=Stored(trialCandidates[i]);
                if(work==null||!Valid(work))return Message("请先修复这份练习牌。");
                if(trialPage=="Continue")return RunTrial(true,work);
                if(trialPage!="Cards"||stagedScene==null)break;
                ZoneCards(zone).Add(work.LocalId);zoneIndex=ZoneCards(zone).Count-1;trialPage="Order";return Refresh();
        }
        if(stagedScene==null)return Message("此操作已经失效。");
        var s=stagedScene;var u=s.Actors[actorRow];
        switch(op)
        {
            case "Actor" when i>=0&&i<s.Actors.Count:actorRow=i;break;
            case "Preset" when i>=0&&i<SceneNames.Length:
                var next=DefaultScene(i);
                if(i==5)
                {
                    var cards=Inventory().Where(x=>Stored(x.LocalId) is {} c&&Valid(c)).Take(6).Select(x=>x.LocalId).ToArray();
                    next.Hand.AddRange(cards.Take(3));next.Deck.AddRange(cards.Skip(3));
                }
                return EditPractice(next);
            case "Personal" when i>=0&&i<personalScenes.Count:return EditPractice(CopyScene(personalScenes[i]));
            case "PresetName":newPreset=value.Trim();break;
            case "Save":case "Overwrite":case "DeleteConfirm":
                if(op=="Save"&&personalScenes.Any(p=>p.Name==newPreset)){trialPage="Save";return Refresh();}
                var copy=CopyScene(s);copy.Name=newPreset;
                var done=op=="DeleteConfirm"?Trials.DeletePractice(newPreset):Trials.SavePractice(copy,op=="Overwrite");
                if(!done.IsSuccess)return Fault(done.Error);
                var updated=Trials.ListPractices();if(updated.IsSuccess)personalScenes=updated.Value;
                if(op!="DeleteConfirm")s.Name=newPreset;
                trialPage="Scene";return Message(op=="DeleteConfirm"?"个人预设已删除。":"个人预设已保存。");
            case "Delete":trialPage="Delete";break;
            case "Apply":
                var check=Trials.CreatePractice(s);if(!check.IsSuccess)return Fault(check.Error);
                practice=s;useSnapshot=false;answersByCard.Clear();ResetTrial(false);return Message("已应用练习场景。");
            case "ActorName":u.Name=value.Trim();break;
            case "AddAlly":case "AddEnemy":
                if(s.Actors.Count>=64)return Message("当前场景最多支持 64 名角色。");
                actorRow=s.Actors.Count;
                s.Actors.Add(new PracticeActor{Name=(op=="AddAlly"?"练习伙伴 ":"练习敌人 ")+actorRow,Side=op=="AddAlly"?VisibleSide.Ally:VisibleSide.Enemy});break;
            case "MakeTarget" when actorRow>0:s.Target=actorRow==s.Target?-1:actorRow;break;
            case "RemoveActor" when actorRow>0:
                s.Actors.RemoveAt(actorRow);if(actorRow==s.Target)s.Target=-1;else if(actorRow<s.Target)s.Target--;actorRow=0;break;
            case "Buffs":
                if(!LoadStatusCatalog())return Message("当前无法读取状态目录。");
                trialPage="Buffs";break;
            case "Buff" when trialPage=="Buffs":
                if(!displayedStatuses.TryGetValue(i.ToString(),out var buff)||!StatusStillCurrent(buff))
                    return Message("状态来源发生变化，请返回后重新打开目录。");
                if(!u.Status.ContainsKey(buff.NativeId!))u.Status[buff.NativeId!]=1;
                trialPage="Scene";break;
            case "RemoveStatus" when i>=0&&i<u.Status.Count:u.Status.Remove(u.Status.Keys.ElementAt(i));break;
            case "Zone" when i is >=0 and <=2:zone=i;zoneIndex=0;trialPage="Order";break;
            case "Order":zoneIndex=i;break;
            case "Cards":trialPage="Cards";practiceSearch="";break;
            case "RemoveCard":case "Up":case "Down":
                var pile=ZoneCards(zone);if(zoneIndex<0||zoneIndex>=pile.Count)break;
                if(op=="RemoveCard"){pile.RemoveAt(zoneIndex);break;}
                int pos=zoneIndex+(op=="Up"?-1:1);
                if(pos>=0&&pos<pile.Count){(pile[pos],pile[zoneIndex])=(pile[zoneIndex],pile[pos]);zoneIndex=pos;}
                break;
            default:
                if(!int.TryParse(value,out int number)||number<0||number>1000000)return Message("请输入 0 至 1000000 的整数。");
                switch(op)
                {
                    case "Health":u.Health=number;break;
                    case "MaxHealth":u.MaxHealth=number;break;
                    case "Shield":u.Shield=number;break;
                    case "Power":s.Power=number;break;
                    case "MaxPower":s.MaxPower=number;break;
                    case "Stacks" when i>=0&&i<u.Status.Count&&number>0:u.Status[u.Status.Keys.ElementAt(i)]=number;break;
                    default:return Message("请检查数值和所选对象。");
                }
                break;
        }
        return Refresh();
    }
    private Result<Unit> LocateTrial(string id)
    {
        var n=diagram?.Nodes.FirstOrDefault(n=>diagramMembers.TryGetValue(n.Id,out var members)&&members.Contains(id));
        if(n==null)return Message("请选择可定位的执行节点。");
        SelectInDiagram(id);Reveal(n.X,n.Y,n.Width,n.Height);return Refresh();
    }
}
