using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    /// <summary>Native event and encounter table entry points. Only the owning active route and its real table executor can act.</summary>
    public static class ChapterScripts
    {
        public static void Story(object executor,string action)=>NativeModes.StoryAction(executor as ScriptExecutor,action);
        public static void Encounter(object executor,string point)=>NativeModes.EncounterAction(executor as ScriptExecutor,point);
        public static void DeckIntent(object executor)=>NativeModes.RunDeckIntent(executor as ScriptExecutor);
        public static void Curse(object executor,bool drew)=>NativeModes.RunCurse(executor as ScriptExecutor,drew);
        public static void FinishDialogue(object executor)=>NativeModes.FinishDialogue(executor as IScriptExecutor);
        public static void FinishOpening(object executor)=>NativeModes.FinishOpeningStory(executor as IScriptExecutor);
    }

    internal sealed partial class NativeModes
    {
        private static readonly System.Reflection.FieldInfo EventConfig=AccessTools.Field(typeof(EventUI),"dataConfig");
        private sealed class EncounterLease
        {
            internal readonly FightManager Fight;
            internal readonly string Level;
            internal ScopeRef? Battle;
            internal EncounterLease(FightManager fight,ScopeRef? battle){Fight=fight;Level=fight.level;Battle=battle;}
        }
        private readonly Dictionary<(IStatusManager Actor,string Trait),EncounterLease> encounterListeners=new Dictionary<(IStatusManager,string),EncounterLease>();
        internal sealed class StoryBinding
        {
            internal readonly AdventureModeService.ModeLifetime Lifetime;
            internal readonly ScriptExecutor Execution;
            internal Presentation.Media.MediaService.RoutePlayback? Media;
            internal bool Waiting,ExitReady;
            private bool continuing;
            internal bool CanChoose=>!Waiting&&!continuing;
            internal bool Choose(string action)
            {
                if(!CanChoose)return false;
                if(action=="Deck")return true;
                if(action!="Continue")return false;
                continuing=true;return true;
            }
            internal StoryBinding(AdventureModeService.ModeLifetime lifetime,ScriptExecutor execution){Lifetime=lifetime;Execution=execution;}
        }
        private ConditionalWeakTable<EventUI,StoryBinding> storyWindows=new ConditionalWeakTable<EventUI,StoryBinding>();
        private static bool CanChooseStory(EventUI __instance)
        {
            return current is not {} h||!h.storyWindows.TryGetValue(__instance,out var page)||
                !ReferenceEquals(EventConfig.GetValue(__instance),page.Execution.dataConfig)||!h.World.Owns(page.Lifetime)||
                page.CanChoose;
        }
        private bool OriginalEvent(EventUI ui,StoryBinding page)=>ui!=null&&World.Owns(page.Lifetime)&&
            storyWindows.TryGetValue(ui,out var shown)&&ReferenceEquals(shown,page)&&
            ReferenceEquals(UIManager.Instance?.GetUI<EventUI>("EventUI"),ui)&&
            ReferenceEquals(EventConfig.GetValue(ui),page.Execution.dataConfig);
        // Only the current real Menu executor can own these navigation buttons.
        // Viewing the deck and reading the page have no one-shot branch cost.
        internal static bool OwnsStoryWindow(EventUI ui)=>current is {} h&&h.storyWindows.TryGetValue(ui,out var page)&&
            h.OriginalEvent(ui,page)&&ReferenceEquals(page.Execution.dataConfig.scriptExecutor,page.Execution);
        internal static bool CanExitStory(EventUI ui)=>current is {} h&&h.storyWindows.TryGetValue(ui,out var page)&&
            page.ExitReady&&!page.Waiting&&h.OriginalEvent(ui,page);
        private void Cue(EventUI ui,StoryBinding page,FixedRouteNode node,bool after,Action resume)
        {
            if(!OriginalEvent(ui,page))return;
            var story=after?node.AfterDialogue:node.BeforeDialogue;
            if(story==null){resume();return;}
            World.CancelCue();
            var body=ui.transform.Find("Windows/Map0")??ui.transform;
            var group=body.GetComponent<UnityEngine.CanvasGroup>()??body.gameObject.AddComponent<UnityEngine.CanvasGroup>();
            float alpha=group.alpha;bool interactable=group.interactable,blocks=group.blocksRaycasts;
            group.alpha=0;group.interactable=false;group.blocksRaycasts=false;
            page.Waiting=true;
            void Restore()
            {
                page.Waiting=false;
                if(group==null)return;
                if(group.alpha==0)group.alpha=alpha;
                if(!group.interactable)group.interactable=interactable;
                if(!group.blocksRaycasts)group.blocksRaycasts=blocks;
            }
            World.BeginCue(installedPlan!,node,after,story,()=>OriginalEvent(ui,page),resume,Restore);
        }
        internal static void StoryAction(ScriptExecutor? e,string action)
        {
            if(e==null||CurrentRoute(out var h) is not ModeRoute route||route.Nodes.FirstOrDefault(n=>n.Kind==RouteNodeKind.Story&&n.Content==e.Id) is not FixedRouteNode node)return;
            var ui=UIManager.Instance?.GetUI<EventUI>("EventUI");
            if(ui==null||!ReferenceEquals(EventConfig.GetValue(ui),e.dataConfig)||!ReferenceEquals(e.dataConfig.scriptExecutor,e))return;
            if(action=="Menu")
            {
                e.Vars["Choice1"]="1";e.Vars["Choice2"]="1";
                if(h!.storyWindows.TryGetValue(ui,out var old)&&ReferenceEquals(old.Execution,e)&&h.World.Owns(old.Lifetime))return;
                h.World.CancelCue();
                h.storyWindows.Remove(ui);var page=new StoryBinding(h.lifetime!,e);h.storyWindows.Add(ui,page);
                var plan=h.installedPlan!;
                h.Cue(ui,page,node,false,()=>
                {
                    if(page.Lifetime.Adventure is ScopeRef scope&&h.OriginalEvent(ui,page))
                        page.Media=h.World.RouteMedia?.EnterRouteStory(scope,plan.Provider,plan.Spec.LocalId,e.Id,()=>h.World.CurrentSave,
                            node.Chapter,node.Position,()=>h.OriginalEvent(ui,page));
                });
            }
            else
            {
                if(!h!.storyWindows.TryGetValue(ui,out var page)||!ReferenceEquals(page.Execution,e)||!h.OriginalEvent(ui,page)||
                    !page.Choose(action))return;
                if(action=="Continue")
                {
                    void Exit()=>h.Cue(ui,page,node,true,()=>
                    {
                        if(!h.OriginalEvent(ui,page)||page.ExitReady)return;
                        ui.EndEvent();
                        page.ExitReady=true;
                    });
                    if(page.Media!=null)page.Media.Continue(Exit);else Exit();
                }
                else if(action=="Deck")
                {
                    if(RoleTable.Instance!=null)UIManager.Instance?.ShowUI<OutDeckUI>("OutDeckUI",true)?.SetRole(new OutDeckUIData(RoleTable.Instance));
                }
                else return;
            }
            Diag.For(h!.World.Log,"mode.story")?.Write(("mode",h.installedPlan!.ModeId),("story",e.Id),("action",action));
        }
        internal static void EncounterAction(ScriptExecutor? e,string point)
        {
            if(e?.Self?.fatherObject is not Enemy enemy||CurrentRoute(out var h) is not ModeRoute route||enemy.dataConfig?.data==null)return;
            var boss=route.Encounters.FirstOrDefault(b=>enemy.dataConfig.data.TryGetValue("Id",out var id)&&id==b.Enemy);
            if(boss==null)return;
            if(point=="Spawn"&&e.Id==boss.Enemy)
            {
                if(!CanAct(e))return;
                e.SetStatus("Self");
                if(e.Self.GetBuff(boss.Trait)==null)e.AddBuff(boss.Trait,"1");
                return;
            }
            if(e.Id==boss.Trait)
            {
                var key=(e.Self,boss.Trait);
                if(point=="Remove")
                {
                    if(h!.encounterListeners.TryGetValue(key,out var token)){EventCenter.Instance?.Clear(token);h.encounterListeners.Remove(key);}
                    return;
                }
                if(point!="Apply"||!CanAct(e)||h!.encounterListeners.ContainsKey(key))return;
                var original=e.Self;var owner=new EncounterLease(FightManager.Instance,h.World.EncounterBattle);h.encounterListeners.Add(key,owner);
                EventCenter.Instance.AddEventListener("StartRound"+original.InstanceId,(Action)(()=>
                {
                    if(!h.encounterListeners.TryGetValue(key,out var live)||!ReferenceEquals(owner,live)||!CanAct(e)||
                        !owner.Battle.HasValue||!owner.Battle.Equals(h.World.EncounterBattle)||!ReferenceEquals(owner.Fight,FightManager.Instance)||
                        !ReferenceEquals(e.Self,original)||original.GetBuff(boss.Trait)?.buffConfig?.Level<=0||original.GetBuff(boss.Trait)==null)return;
                    Execute(e,boss.StartRound);h.ApplyEncounterRules(e,boss,EncounterMoment.RoundStart);
                }),owner,EventDispose.OnFightEnd);
                return;
            }
            var act=boss.Actions.FirstOrDefault(a=>a.Card==e.Id);
            if(act==null)return;
            switch(point)
            {
                case "Describe":
                    e.Vars["CD"]=Number(act.Cooldown);e.Vars["priority"]=Number(act.Priority);
                    e.AddDescription("1",act.DescriptionType,Number(act.DescriptionValue));break;
                case "Target":e.SetStatus(Filter(act.Target));break;
                case "Use":
                    if(!CanAct(e))return;
                    var program=h!.World.CaptureEncounter(h.installedPlan!);
                    h.ApplyEncounterRules(e,boss,EncounterMoment.BeforeAction,program);
                    Execute(e,act.Effects);
                    h.ApplyEncounterRules(e,boss,EncounterMoment.AfterAction,program);
                    Diag.For(h!.World.Log, "mode.encounter-action")?.Write(("mode", h.installedPlan!.ModeId), ("actor", enemy.InstanceId), ("action", act.Card));
                    break;
            }
        }
        private static bool CanAct(ScriptExecutor e)=>PlayerManager.Instance?.isServer==true&&FightManager.Instance!=null&&
            FightManager.Instance.statuses.TryGetValue(e.Self.InstanceId,out var actual)&&ReferenceEquals(e.Self,actual);
        private static string Number(int value)=>value.ToString(CultureInfo.InvariantCulture);
        private static string Filter(EncounterTarget target)=>target switch{
            EncounterTarget.Actor=>"Self",EncounterTarget.Selected=>"Target",EncounterTarget.Opponents=>"AllTarget",EncounterTarget.Everyone=>"All",
            _=>throw new ArgumentOutOfRangeException(nameof(target))};
        private static void Execute(ScriptExecutor e,IReadOnlyList<EncounterEffect> steps,Func<bool>? originalAction=null)
        {
            var original=e.Object.ToArray();var originalStatus=e.status;
            try
            {
                IStatusManager[] Freeze(EncounterTarget target)
                {
                    if(originalAction!=null)
                    {
                        if(!originalAction())return Array.Empty<IStatusManager>();
                        e.status=null;
                        if(target==EncounterTarget.Selected)return e.Target!=null&&FightManager.Instance.statuses.TryGetValue(e.Target.InstanceId,out var actual)&&
                            ReferenceEquals(actual,e.Target)?new[]{e.Target}:Array.Empty<IStatusManager>();
                    }
                    return target==EncounterTarget.Selected&&e.Target!=null?new[]{e.Target}:e.SetStatus(Filter(target)).Where(u=>u!=null).Distinct().ToArray();
                }
                var targets=steps.Select(s=>s.Target).Distinct().ToDictionary(t=>t,Freeze);
                var initial=new Dictionary<(IStatusManager,string),int>();
                foreach(var step in steps.Where(s=>s.RequiredStartingBuff!=null))
                    foreach(var unit in targets[step.Target])
                        initial[(unit,step.RequiredStartingBuff!)]=unit.GetBuff(step.RequiredStartingBuff!)?.buffConfig?.Level??0;
                foreach(var step in steps)
                {
                    if(originalAction!=null&&!originalAction())return;
                    var group=targets[step.Target].Where(u=>(step.RequiredStartingBuff==null||initial[(u,step.RequiredStartingBuff)]>0)&&
                        (originalAction==null||FightManager.Instance.statuses.TryGetValue(u.InstanceId,out var live)&&ReferenceEquals(live,u))).ToArray();
                    if(group.Length==0)continue;
                    if(originalAction!=null)e.status=null;
                    e.SetStatus(group);
                    switch(step.Kind)
                    {
                        case EncounterEffectKind.AddBuff:e.AddBuff(step.Buff!,Number(step.Amount));break;
                        case EncounterEffectKind.Damage:e.Damage(Number(step.Amount));break;
                        case EncounterEffectKind.Shield:e.ChangeDefence(Number(step.Amount));break;
                        case EncounterEffectKind.TriggerStartRound:e.RunImmediately(step.Buff!,"StartRound");break;
                        case EncounterEffectKind.ShieldFromBuffTotal:
                            long total=group.Sum(u=>(long)Math.Max(0,u.GetBuff(step.Buff!)?.buffConfig?.Level??0));
                            if(total>0&&step.Amount>0){e.SetStatus("Self");e.ChangeDefence(Number(ShieldForStacks(total,e.Self.MaxHp,step.Amount)));}
                            break;
                    }
                }
            }
            finally{e.Object.Clear();e.Object.AddRange(original);e.status=originalStatus;}
        }
        private static int ShieldForStacks(long total,int health,int percent)
        {
            long factor=(long)Math.Max(0,health)*percent;
            if(factor==0)return 1;
            const long cap=(long)int.MaxValue*100;
            return total>cap/factor?int.MaxValue:(int)Math.Max(1,total*factor/100);
        }
        internal void BindEncounterBattle(ScopeRef battle)
        {
            BindExpeditionEnemies(battle);
            foreach(var pair in encounterListeners.Where(p=>!p.Value.Battle.HasValue).ToArray())
            {
                var lease=pair.Value;
                if(ReferenceEquals(lease.Fight,FightManager.Instance)&&lease.Level==lease.Fight.level&&
                    lease.Fight.statuses.TryGetValue(pair.Key.Actor.InstanceId,out var actor)&&ReferenceEquals(actor,pair.Key.Actor))
                    lease.Battle=battle;
                else {EventCenter.Instance?.Clear(lease);encounterListeners.Remove(pair.Key);}
            }
        }
        internal void ReleaseEncounterListeners(ScopeRef? battle=null)
        {
            foreach(var pair in encounterListeners.Where(p=>!battle.HasValue||p.Value.Battle.Equals(battle)).ToArray())
            {EventCenter.Instance?.Clear(pair.Value);encounterListeners.Remove(pair.Key);}
        }
    }
}
