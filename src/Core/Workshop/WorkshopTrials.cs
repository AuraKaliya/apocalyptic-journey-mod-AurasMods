using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopTrialApi
    {
        public Result<BlueprintInspection> InspectBlueprint(WorkDraft draft)=>Run(false,()=>
        {
            var guard=owner.CheckDraft(access,draft,true);
            if(!guard.IsSuccess)return Result<BlueprintInspection>.Failure(guard.Error);
            var program=owner.Compile(draft);
            var source=draft.Content.Blueprint;
            var findings=new BlueprintInspection{Errors=program.Diagnostics.AsReadOnly()};
            if(program.Blueprint is {} graph&&source!=null)
            {
                findings.ExecutableCount=graph.ExecutableCount;findings.Depth=graph.Depth;findings.LargestRepeat=graph.LargestRepeat;
                var warnings=graph.Warnings.Select(w=>new WorkDiagnostic("blueprint."+w.NodeId,w.Message,
                    kind:w.UnusedNode?WorkDiagnosticKind.UnusedNode:WorkDiagnosticKind.General)).ToList();
                var hints=new List<WorkDiagnostic>();
                var used=source.Edges.Where(e=>e.Output!="next").Select(e=>e.From).ToHashSet();
                foreach(var n in source.Nodes.Where(n=>graph.ExecutedNodes.Contains(n.Id)))
                {
                    string path="blueprint."+n.Id;
                    if(n.TypeId.StartsWith("node.Capture",StringComparison.Ordinal)&&!used.Contains(n.Id))
                        warnings.Add(new WorkDiagnostic(path,"记住的内容尚未被其他节点引用。"));
                    if(n.TypeId.StartsWith("node.Pick",StringComparison.Ordinal))
                        hints.Add(new WorkDiagnostic(path,"随机目标可在试算时手动指定，或使用独立的练习随机。"));
                    if(n.TypeId is "effect.Discard" or "effect.Burn" or "effect.SelectFromDeck" or "effect.SelectFromDiscard")
                        hints.Add(new WorkDiagnostic(path,"此步需要本人选择卡牌，可以在练习场景设置牌区。"));
                    if(n.TypeId is "effect.Draw" or "effect.AddBuff" or "effect.RemoveBuff" or "effect.EndTurn" or "effect.Shuffle")
                        hints.Add(new WorkDiagnostic(path,"缺少牌序或原生效果依据时，试算在此停止，保留前序结果。"));
                }
                findings.Warnings=warnings.AsReadOnly();findings.Hints=hints.AsReadOnly();
            }
            return Result<BlueprintInspection>.Success(findings);
        });

        private static void ValidatePractice(PracticeScene scene)
        {
            if(scene == null || !ValidName(scene.Name) || scene.Actors == null || scene.Actors.Count is <1 or >64 ||
                scene.Power is <0 or >1000000 || scene.MaxPower is <0 or >1000000 ||
                scene.Target < -1 || scene.Target >= scene.Actors.Count || scene.Hand==null || scene.Deck==null || scene.Discard==null ||
                scene.Hand.Count+scene.Deck.Count+scene.Discard.Count>256 ||
                scene.Hand.Concat(scene.Deck).Concat(scene.Discard).Any(id=>string.IsNullOrWhiteSpace(id)||id.Length>128))
                throw new InvalidDataException("练习场景的名称、角色、能量、目标或牌区无效。");
            for(int i=0;i<scene.Actors.Count;i++)
            {
                var u=scene.Actors[i];
                if(u==null||!ValidName(u.Name)||!Enum.IsDefined(typeof(VisibleSide),u.Side)||(i==0)!=(u.Side==VisibleSide.LocalPlayer)||
                    u.MaxHealth is <1 or >1000000 || u.Health<0 || u.Health>u.MaxHealth || u.Shield is <0 or >1000000 ||
                    u.Status==null||u.Status.Count>128||u.Status.Any(p=>string.IsNullOrWhiteSpace(p.Key)||p.Key.Length>256||p.Value is <1 or >1000000))
                    throw new InvalidDataException("请检查第 "+(i+1)+" 名角色的生命、护盾、状态和层数。");
            }
        }
        public Result<TrialPosition> CreatePractice(PracticeScene scene)=>Run(false,()=>
        {
            if(!access.HasLocalPlayer)return Result<TrialPosition>.Failure(CoreErrorCode.NotAuthorized,"请先载入本机档案。");
            ValidatePractice(scene);
            var source=new TrialSource(access.Provider.Value);
            int ordinal=0;
            VisibleHandCard[] Cards(IEnumerable<string> ids)=>ids.Select(id=>
            {
                if(!source.Cards.TryGetValue(id,out var saved))
                {
                    var open=OpenDraft(WorkKind.Card,id);
                    if(!open.IsSuccess)throw new InvalidDataException("练习牌已移除或暂时不可用，请重新选择。");
                    saved=open.Value;
                    var compiled=owner.Compile(saved);
                    if(compiled.Diagnostics.Count>0)throw new InvalidDataException("请先修复练习牌「"+saved.Content.Name+"」。");
                    source.Cards.Add(id,saved);
                }
                var c=saved.Content;
                return new VisibleHandCard("practice-"+(++ordinal)+"-"+id+"-"+saved.Revision.Value,id,c.Name,c.Cost,Math.Min(4,c.Cost),true,
                    c.Blueprint?.Targeted==true?SimulationTarget.Selected:SimulationTarget.Self);
            }).ToArray();
            var hand=Cards(scene.Hand);var draw=Cards(scene.Deck);var discard=Cards(scene.Discard);
            var units=scene.Actors.Select((a,i)=>new VisibleUnit(i==0?"author":i==1?"target":i==2?"ally":"unit-"+i,
                a.Name,a.Side,a.Health,a.MaxHealth,a.Shield,a.Health>0,
                a.Status.Select(p=>new VisibleBuff(p.Key,p.Value)),a.Health>0)).ToArray();
            var empty=new Dictionary<string,float>();
            var rules=new BattleRules(owner,0,0,1,new Dictionary<string,CardRule>(),
                units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side==VisibleSide.LocalPlayer,empty,empty,null)),1,
                new BlueprintBattleFacts(scene.MaxPower,true,1,1,units.Where(u=>u.Side==VisibleSide.Enemy).Select(u=>u.InstanceId),
                    units.Where(u=>u.Side!=VisibleSide.Enemy).Select(u=>u.InstanceId),true));
            var snapshot=new BattleSnapshot(new ScopeRef(ScopeKind.Battle,"Workshop.Practice",0,access.LocalPlayer),access.LocalPlayer,
                new Revision(0),"author",true,scene.Power,draw.Length,discard.Length,hand,units,rules);
            return Result<TrialPosition>.Success(new TrialPosition(snapshot,scene.MaxPower,source,true,draw,discard));
        });
        private bool Owns(BattleSnapshot? snapshot,bool exercise=false)=>access.HasLocalPlayer && snapshot!=null &&
            snapshot.Player.Equals(access.LocalPlayer)&&snapshot.Boundary is BattleRules rules && ReferenceEquals(rules.Issuer,exercise?(object)owner:owner.simulation);
        public Result<TrialPosition> Freeze(BattleSnapshot snapshot)=>Run(false,()=>
            !Owns(snapshot)?Result<TrialPosition>.Failure(CoreErrorCode.NotAuthorized,"仅能使用本机视角的快照。"):
            Result<TrialPosition>.Success(new TrialPosition(snapshot,((BattleRules)snapshot.Boundary).Work?.MaxEnergy??snapshot.Power,
                new TrialSource(access.Provider.Value),false,Array.Empty<VisibleHandCard>(),Array.Empty<VisibleHandCard>())));
        public Result<WorkDraft> PracticeCard(TrialPosition position,string instanceId)=>Run(false,()=>
        {
            if(position==null||!Owns(position.Snapshot,true)||!position.Practice||position.Source is not TrialSource source||
                source.Provider!=access.Provider.Value)return Result<WorkDraft>.Failure(CoreErrorCode.NotAuthorized,"仅可查看本人的练习牌。");
            var current=position.Snapshot.Hand.Concat(position.Deck).Concat(position.Discard).FirstOrDefault(c=>c.InstanceId==instanceId);
            if(current==null||!source.Cards.TryGetValue(current.DefinitionId,out var frozen))
                return Result<WorkDraft>.Failure(CoreErrorCode.SourceUnavailable,"练习牌已离开牌区。");
            return Result<WorkDraft>.Success(TrialSource.Freeze(frozen));
        });
        public Result<TrialReport> TryCard(TrialPosition start,WorkDraft card,WorkTrigger trigger,string? target,
            IReadOnlyList<TrialChoice> choices,bool autoRandom=false,string? handInstance=null)=>Run(false,()=>
        {
            if(start==null||!Owns(start.Snapshot,start.Practice)||start.Source is not TrialSource source||source.Provider!=access.Provider.Value ||
               choices==null||choices.Any(c=>c==null)||!Enum.IsDefined(typeof(WorkTrigger),trigger))
                return Result<TrialReport>.Failure(CoreErrorCode.InvalidInput,"试算来源、入口或输入已经失效。");
            if(handInstance!=null)
            {
                var actual=start.Snapshot.Hand.FirstOrDefault(h=>h.InstanceId==handInstance);
                if(!start.Practice||trigger!=WorkTrigger.Use||actual==null||!source.Cards.TryGetValue(actual.DefinitionId,out var saved)||
                    saved.LocalId!=card?.LocalId||!saved.Revision.Equals(card.Revision))
                    return Result<TrialReport>.Failure(CoreErrorCode.Conflict,"练习手牌或作品版本已经变化，请重新选择。");
                card=saved;
            }
            var owned=owner.CheckDraft(access,card);
            if(!owned.IsSuccess)return Result<TrialReport>.Failure(owned.Error);
            var program=owner.Compile(card);
            if(card.Kind!=WorkKind.Card||program.Blueprint==null||program.Diagnostics.Count!=0)
            {
                var issue=program.Diagnostics.FirstOrDefault();
                return Result<TrialReport>.Success(new TrialReport{Position=start,Outcome=TrialOutcome.Blocked,
                    Reason=issue?.Message??"请先完成蓝图。",Node=issue?.Path.Split('.').ElementAtOrDefault(1)??""});
            }
            return Result<TrialReport>.Success(BlueprintPreview.Trial(start,card,program,trigger,target,choices,autoRandom,handInstance));
        });

        private Result<WorkshopFiles.Document> Practices(bool write)=>owner.files.Open(WorkshopFiles.Practices,
            RecentKey(WorkKind.Card),write,write?new JObject{["owner"]=access.LocalPlayer.Id,["provider"]=access.Provider.Value,["items"]=new JArray()}:null);
        private List<PracticeScene> ReadPractices(WorkshopFiles.Document file)
        {
            if(WorkFormat.RequiredText(file.Data,"owner")!=access.LocalPlayer.Id ||
                WorkFormat.RequiredText(file.Data,"provider")!=access.Provider.Value)throw new InvalidDataException("练习预设的作者或来源不一致。");
            var items=WorkFormat.Array(file.Data,"items").ToObject<List<PracticeScene>>()??throw new InvalidDataException("练习预设已损坏。");
            foreach(var item in items)ValidatePractice(item);
            if(items.Count>128||items.Select(i=>i.Name).Distinct().Count()!=items.Count)throw new InvalidDataException("预设数量或名称异常，保留原件。");
            return items;
        }
        public Result<IReadOnlyList<PracticeScene>> ListPractices()=>Run(false,()=>
        {
            if(!access.HasLocalPlayer)return Result<IReadOnlyList<PracticeScene>>.Failure(CoreErrorCode.NotAuthorized,"请先载入本机档案。");
            var opened=Practices(false);
            if(!opened.IsSuccess)return WorkshopFiles.Missing(opened.Error)?Result<IReadOnlyList<PracticeScene>>.Success(Array.Empty<PracticeScene>()):
                Result<IReadOnlyList<PracticeScene>>.Failure(opened.Error);
            using var file=opened.Value;
            return Result<IReadOnlyList<PracticeScene>>.Success(ReadPractices(file).AsReadOnly());
        });
        public Result<Unit> SavePractice(PracticeScene scene,bool replace)=>Run(true,()=>
        {
            var check=CreatePractice(scene);if(!check.IsSuccess)return Result<Unit>.Failure(check.Error);
            return ChangePractice(scene.Name,scene,replace);
        });
        public Result<Unit> DeletePractice(string name)=>Run(true,()=>ChangePractice(name,null,true));
        private Result<Unit> ChangePractice(string name,PracticeScene? scene,bool replace)
        {
            if(!access.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先载入本机档案。");
            var opened=Practices(true);if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using var file=opened.Value;
            var items=ReadPractices(file);
            if(items.Any(s=>s.Name==name)!=replace)return Result<Unit>.Failure(CoreErrorCode.Conflict,replace?"该预设已移除。":"该名称已有预设，请换名或明确覆盖。");
            items.RemoveAll(s=>s.Name==name);
            if(scene!=null)items.Insert(0,scene);
            if(items.Count>128)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"最多保存 128 份练习预设。");
            file.Data["items"]=JArray.FromObject(items);
            return owner.files.Commit(scene==null?"DeletePractice":"SavePractice",file);
        }
    }
}
