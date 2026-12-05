using System;
using System.Reflection;
using Data.Save;
using HarmonyLib;
using Mirror;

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
            catch(Exception ex){log("event=records.round-source-unavailable reason="+ex.GetBaseException().Message);}
            try{Patch(typeof(MapManager),"MapUIStart",null,nameof(Map));}
            catch(Exception ex){log("event=records.map-source-unavailable reason="+ex.GetBaseException().Message);}
        }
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
