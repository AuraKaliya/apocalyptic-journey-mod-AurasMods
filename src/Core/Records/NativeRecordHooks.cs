using System;
using System.Reflection;
using Data.Save;
using HarmonyLib;
using Mirror;
using System.Collections.Generic;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Records
{
    internal sealed class NativeRecordHooks : IDisposable
    {
        private const string PatchId="Aura.Core.Records.Adventure";
        private static NativeRecordHooks? current;
        private static readonly FieldInfo? pendingRevision=AccessTools.Field(typeof(FightManager),"pendingActionIntentBatchRevision");
        private static readonly FieldInfo? pendingJson=AccessTools.Field(typeof(FightManager),"pendingActionIntentBatchJson");
        private readonly AdventureRecordService records;
        private readonly Harmony patches=new Harmony(PatchId);
        private FightManager? entering;
        internal bool StartWasObserved=>RoundSourceReady&&entering!=null&&ReferenceEquals(entering,FightManager.Instance);
        internal bool RoundSourceReady {get;}
        internal bool Remote=>NetworkClient.active&&!NetworkServer.active;
        internal bool UnitTurnHasStarted
        {
            get
            {
                var fight=FightManager.Instance;
                return fight!=null&&!fight.IsFake&&(fight.fightType==FightType.Player||fight.fightType==FightType.Partner||fight.fightType==FightType.Enemy||fight.fightType==FightType.OtherTurn);
            }
        }
        internal string Level=>FightManager.Instance?.level??"";
        internal string GameBuild=>CurrentGameBuild;
        internal static string CurrentGameBuild
        {
            get
            {
                string id=typeof(FightManager).Module.ModuleVersionId.ToString("N");
                return id=="96686a7cda254a3d848ddcd902a18d24"?"25641160":id;
            }
        }
        internal string RulesVersion=>"records/1 simulation/1 game/"+GameBuild;
        internal static string OwnCareer=>RoleTable.Instance?.Career?.data?.Localize("Name")??"";
        internal static string ModeTitle()
        {
            var save=GameSaveManager.GetNowSave();if(save==null)return "";
            return Adventure.Modes.NativeModes.RecordedModeTitle(save);
        }
        internal (string Id,string Name)? SaveIdentity(string host)
        {
            var save=GameSaveManager.GetNowSave();
            if(save==null||string.IsNullOrWhiteSpace(save.Name)||string.IsNullOrWhiteSpace(save.CreatedTime))return null;
            return (RecordJson.Key("adventure",host,save.Name,save.CreatedTime),save.Name);
        }
        internal NativeRecordHooks(AdventureRecordService records,Action<string> log)
        {
            this.records=records;current=this;
            try
            {
                Patch(typeof(Fight_Start),"Init",nameof(Entering),null,nameof(Entered));
                Patch(typeof(FightManager),"RpcApplyActionIntentBatch",null,nameof(Batch));
                if(pendingRevision!=null&&pendingJson!=null)Patch(typeof(FightManager),"TryApplyPendingActionIntentBatch",nameof(Pending),nameof(Applied));
                RoundSourceReady=true;
            }
            catch(Exception ex){Diag.For(log, "records.round-source-unavailable")?.Write(("reason", ex.GetBaseException()));}
            Optional(typeof(Fight_Win),"Init",nameof(Win));
            Optional(typeof(Fight_Escape),"Init",nameof(Escape));
            Optional(typeof(Fight_Loss),"Init",nameof(Loss));
            void Optional(Type type,string method,string hook,bool after=false)
            {
                try{Patch(type,method,after?null:hook,after?hook:null);}
                catch(Exception ex){Diag.For(log, "records.observer-unavailable")?.Write(("target", method), ("reason", ex.GetBaseException()));}
            }
            Optional(typeof(UIManager),"ShowPopUpDamage",nameof(Damage));
            Optional(typeof(EffectManager),"InternalPlayEffect",nameof(Effect));
            Optional(typeof(FightUI),"UpdateCardItemPos",nameof(Layout),true);
            Optional(typeof(CardItem),"HandleSelectModeClick",nameof(SelectCard));
            Optional(typeof(CardItem),"EffectOfThrowCard",nameof(ThrowCard));
            Optional(typeof(CardItem),"EffectOfBurnCard",nameof(BurnCard));
            Optional(typeof(SkillItem),"TrueUse",nameof(Skill));
            Optional(typeof(AttackCardItem),"BeginLineMode",nameof(BeganAim),true);
            Optional(typeof(AttackCardItem),"CancelLineMode",nameof(CancelAim),true);
            Optional(typeof(AttackCardItem),"CommitOrCancelFromKeyboard",nameof(CancelAim),true);
            Optional(typeof(CommonCardItem),"OnBeginDrag",nameof(Drag));
            Optional(typeof(CommonCardItem),"OnEndDrag",nameof(Dragged));
            foreach(var type in new[]{typeof(CommonCardItem),typeof(AttackCardItem)})
            {
                Optional(type,"TrueUse",nameof(UseCard));
                Optional(type,"DrawEffect",nameof(Draw));
            }
            try{Patch(typeof(MapManager),"MapUIStart",null,nameof(Map));}
            catch(Exception ex){Diag.For(log, "records.map-source-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void Damage(string __0,string __1,StatusManager __2,UnityEngine.Vector2 __3,string __4)
            =>current?.records.Popup(__0,__1,__2,__3,__4);
        private static void Effect(IStatusManager __0,List<IStatusManager> __1,string __2)=>current?.records.PlayEffect(__0,__1,__2);
        private static void Layout(FightUI __instance)=>current?.records.CardLayout(__instance);
        private static void Skill(SkillItem __instance)=>current?.records.Decision("skill",__instance.dataConfig?.InstanceID??"");
        private static void SelectCard(CardItem __instance)=>current?.records.Decision("select",__instance.dataConfig?.InstanceID??"");
        private static void UseCard(CardItem __instance)
        {
            if(__instance is AttackCardItem attack)current?.records.EndAim(attack);
            // A TrueUse prefix is only an attempt. CardNetwork publishes the actual payment and selected target.
            current?.records.Decision("attempt",__instance.dataConfig?.InstanceID??"");
            current?.records.CardMotion(__instance,"Attempt");
        }
        private static void BeganAim(AttackCardItem __instance,bool __result){if(__result)current?.records.Aim(__instance);}
        private static void CancelAim(AttackCardItem __instance)=>current?.records.EndAim(__instance);
        private static void Drag(CardItem __instance)=>current?.records.CardMotion(__instance,"Drag");
        private static void Dragged(CardItem __instance)=>current?.records.EndDrag(__instance);
        private static void Draw(CardItem __instance)=>current?.records.CardMotion(__instance,"Draw");
        private static void ThrowCard(CardItem __instance)=>current?.records.CardMotion(__instance,"Throw");
        private static void BurnCard(CardItem __instance)=>current?.records.CardMotion(__instance,"Burn");
        private void Patch(Type owner,string name,string? before,string? after,string? finish=null)
        {
            var method=AccessTools.Method(owner,name)??throw new MissingMethodException(owner.FullName,name);
            HarmonyMethod? Hook(string? key)=>key==null?null:new HarmonyMethod(typeof(NativeRecordHooks),key);
            patches.Patch(method,prefix:Hook(before),postfix:Hook(after),finalizer:Hook(finish));
        }
        private static void Entering()
        {
            var hook=current;var fight=FightManager.Instance;
            if(hook!=null)hook.entering=fight!=null&&!fight.IsFake?fight:null;
        }
        private static void Entered(){if(current!=null)current.entering=null;}
        // This RPC is emitted by the server once for an entire DOAllAction pass, before any member acts.
        private static void Batch(FightManager __instance,int __0,string __1)
        {
            if(__instance!=null&&__instance.isServer&&!__instance.IsFake&&ReferenceEquals(__instance,FightManager.Instance))current?.records.RoundBatch(__0,__1);
        }
        private static void Pending(FightManager __instance,out string? __state)
        {
            __state=null;
            if(__instance==null||__instance.isServer||__instance.IsFake||!ReferenceEquals(__instance,FightManager.Instance))return;
            if(pendingRevision?.GetValue(__instance) is int revision&&revision>0&&pendingJson?.GetValue(__instance) is string json&&json.Length>0)
                __state=AdventureRecordService.BatchKey(revision,json);
        }
        private static void Applied(bool __result,string? __state)
        {
            if(__result&&__state!=null)current?.records.ObserveLocalBatch(__state);
        }
        private static void Win()=>current?.records.BattleEnded("Win");
        private static void Escape()=>current?.records.BattleEnded("Escape");
        private static void Loss()=>current?.records.BattleEnded("Loss");
        private static void Map(MapManager __instance)
        {
            if(__instance!=null&&ReferenceEquals(__instance,MapManager.Instance))current?.records.ObserveNativeMap(__instance);
        }
        public void Dispose()
        {
            if(ReferenceEquals(current,this)){current=null;patches.UnpatchAll(PatchId);}
            entering=null;
        }
    }
}
