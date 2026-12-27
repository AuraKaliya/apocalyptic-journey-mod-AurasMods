using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class EndingBalance
    {
        public int Money,Truth,Level,Experience,Runs;
        internal static EndingBalance Read(GameRuntimeData data)=>new EndingBalance{Money=data.Money,Truth=data.Truth,Level=data.Level,Experience=data.Exp,Runs=data.playCount};
        internal EndingBalance Expected(int money,int score)=>new EndingBalance{Money=checked(Money+money),Truth=checked(Truth+score),
            Level=checked(Level+(score+Experience)/100),Experience=(score+Experience)%100,Runs=checked(Runs+1)};
        internal bool SameAwards(EndingBalance b)=>Money==b.Money&&Truth==b.Truth&&Level==b.Level&&Experience==b.Experience;
    }
    internal sealed class EndingPayment
    {
        public int Schema=1,Score,Coins;
        public bool NativeReleased,NativeGrantSaved;
        public EndingStash? Stash;
        public EndingBalance? Observed;
        public string Operation="",Run="",Player="",Mode="",Ending="",Status="",Reason="";
        public EndingBalance Before=null!,After=null!;
    }
    internal sealed partial class AdventureModeService
    {
        internal IModeSettlementApi BindSettlement(SessionAccess access)=>new EndingQuery(this,access);
        private sealed class EndingQuery:IModeSettlementApi
        {
            private readonly AdventureModeService service;
            private readonly SessionAccess access;
            internal EndingQuery(AdventureModeService service,SessionAccess access){this.service=service;this.access=access;}
            public Result<ModeSettlementReceipt> GetSettlement(string operation)
            {
                var allowed=access.CheckRead(access.Runtime);if(!allowed.IsSuccess)return Result<ModeSettlementReceipt>.Failure(allowed.Error);
                if(!access.IsProfileReady||!ValidOperation(operation))return Result<ModeSettlementReceipt>.Failure(CoreErrorCode.InvalidInput,"A loaded player and an original ending operation are required.");
                try
                {
                    var p=service.FindPayment(access.LocalPlayer.Id,operation);
                    return p==null?Result<ModeSettlementReceipt>.Failure(CoreErrorCode.SourceUnavailable,"This player has no such ending receipt."):
                        Result<ModeSettlementReceipt>.Success(new ModeSettlementReceipt(p.Operation,p.Run,p.Player,p.Ending,p.Status,p.Reason,p.Score,p.Coins,
                            p.Before.Money,p.After.Money,p.Before.Truth,p.After.Truth,p.Before.Runs,p.After.Runs,
                            p.Observed?.Money,p.Observed?.Truth,p.Observed?.Runs));
                }
                catch(Exception ex){return Result<ModeSettlementReceipt>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
            }
        }
        private static bool ValidOperation(string? id)=>id!=null&&id.Length==64&&id.All(Uri.IsHexDigit);
        private string PaymentPath(string player,string operation)=>AtomicFileStore.Resolve(FinaleRoot,"Modes/Settlement/"+AtomicFileStore.Key(player)+"/"+operation+".json");
        internal EndingPayment? FindPayment(string player,string operation)
        {
            if(!ValidOperation(operation))throw new InvalidDataException("Invalid ending operation.");
            string path=PaymentPath(player,operation);byte[] bytes;
            try{bytes=File.ReadAllBytes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
            var p=JsonConvert.DeserializeObject<EndingPayment>(AtomicFileStore.ReadUtf8(bytes));
            if(p==null||p.Schema!=1||p.Operation!=operation||p.Player!=player||p.Before==null||p.After==null||string.IsNullOrEmpty(p.Run)||
                string.IsNullOrEmpty(p.Mode)||p.Score<0||p.Ending!="Hidden"&&p.Ending!="Standard"&&p.Ending!="Evacuation"||
                p.Status!="Prepared"&&p.Status!="AssetsSaved"&&p.Status!="Completed"&&p.Status!="NeedsReconciliation")
                throw new InvalidDataException("The original personal ending receipt is incomplete.");
            if(p.Status=="AssetsSaved"||p.Status=="Completed")p.NativeGrantSaved=true;
            var expected=p.Before.Expected(p.Coins,p.Score);
            if(!expected.SameAwards(p.After)||expected.Runs!=p.After.Runs)throw new InvalidDataException("The frozen native award is inconsistent.");
            return p;
        }
        internal void WritePayment(EndingPayment p)
        {
            AtomicFileStore.Write(PaymentPath(p.Player,p.Operation),AtomicFileStore.Utf8(JsonConvert.SerializeObject(p,Formatting.None)));
            Diag.For(Log, "mode.settlement")?.Write(
                ("run", p.Run), ("player", p.Player), ("operation", p.Operation),
                ("ending", p.Ending), ("status", p.Status), ("coins", p.Coins),
                ("score", p.Score), ("before", p.Before.Money + "/" + p.Before.Truth + "/" + p.Before.Runs), ("after", p.After.Money + "/" + p.After.Truth + "/" + p.After.Runs),
                ("reason", p.Reason));
        }
    }
    internal sealed partial class NativeModes
    {
        private GameExitUI? payingScreen;
        private GameExitUI? closingScreen;
        private GameExitUI? originalSelection;
        private bool executingReturn;
        private EndingPayment? paying;
        private const string Claimed="__SettlementRewardClaimed";
        private static readonly System.Reflection.FieldInfo ExitClosed=AccessTools.Field(typeof(GameExitUI),"hasClosed");
        private bool ReadyToSettle()=>World.IsRemote||GameSaveManager.GetNowSave() is not {} save||CanSaveOriginal(save);
        private static bool BeforeReturn(GameExitUI __instance)
        {
            var h=current;
            if(h==null)return true;
            if(!h.ReadyToSettle())return false;
            if(ReferenceEquals(__instance,h.payingScreen)&&h.paying?.Status=="Completed")return false;
            if(!h.exitPages.TryGetValue(__instance,out var original))
            {
                if(h.World.IsRemote&&(CurrentRoute(out _)?.Finale!=null||ActiveExpedition()!=null)&&h.LocalFinale() is FinalePhase observer&&
                    observer.Stage=="Settlement"&&!observer.Participating&&ReferenceEquals(UIManager.Instance?.GetUI<GameExitUI>("GameExitUI"),__instance))
                {GameApp.Instance.ReturnToMenu();__instance.Close();return false;}
                return true;
            }
            if(!h.World.Owns(original.Lifetime)||GameExitUI.loss||!ReferenceEquals(UIManager.Instance?.GetUI<GameExitUI>("GameExitUI"),__instance))return false;
            try{return h.BeginNativePayment(__instance,original);}
            catch(Exception ex){h.FinaleError(ex);return false;}
        }
        private bool BeginNativePayment(GameExitUI screen,PageLease original)
        {
            if((bool)ExitClosed.GetValue(screen))return false;
            var state=LocalFinale();
            if(state==null||state.Stage!="Settlement"||state.Run!=original.Run||state.Operation!=original.Operation||!World.HostAccess.IsProfileReady||
                RoleTable.Instance==null||screen.gameRuntimeData==null||boundMap==null||boundMap.Level!=(state.Ending=="Evacuation"?state.Depth:32))return false;
            if(!World.IsRemote)
            {
                var actual=World.VerifiedFinaleMembers();
                if(actual.Length==0||state.Members.Count==0||state.Members.Intersect(actual).Any(m=>m!=World.LocalMember&&!state.Ready.Contains(m)))
                {UIManager.Instance?.ShowTip("正在核对原房间玩家与尚未完成的个人结算。");return false;}
            }
            var profile=screen.gameRuntimeData;string player=World.LocalMember;
            var payment=World.FindPayment(player,state.Operation);var balance=EndingBalance.Read(profile);
            bool alreadyClaimed=!World.IsRemote&&GameSaveManager.GetValue<bool>(Claimed);
            if(payment==null)
            {
                if(alreadyClaimed)throw new InvalidOperationException("The host has already claimed a native reward; the personal baseline is unavailable.");
                AccessTools.Method(typeof(GameExitUI),"EvalutaeAnimation").Invoke(screen,null);
                int coins=Math.Min(RoleTable.Instance.Money,1000);
                payment=new EndingPayment{Operation=state.Operation,Run=state.Run,Player=player,Mode=state.Mode,Ending=state.Ending,
                    Before=balance,After=balance.Expected(coins,screen.TrueCount),Coins=coins,Score=screen.TrueCount,Status="Prepared",
                    Stash=EndingStash.Capture(profile),Observed=balance};
                World.WritePayment(payment);
                originalSelection=screen;
            }
            if(payment.Run!=state.Run||payment.Mode!=state.Mode||payment.Ending!=state.Ending)return false;
            if(payment.Status=="Completed"){LeavePaidWindow(screen,state);return false;}
            // An original native post-award boundary attests achievements and the profile save. Currency equality alone cannot prove them.
            if(payment.NativeGrantSaved&&balance.SameAwards(payment.After))
            {
                if(!World.IsRemote&&!alreadyClaimed)WriteModeColumn(GameSaveManager.GetNowSave(),Claimed,bool.TrueString);
                CompleteClosing(screen,payment,ReferenceEquals(screen,originalSelection));
                LeavePaidWindow(screen,state);return false;
            }
            if(payment.NativeGrantSaved||alreadyClaimed||!balance.SameAwards(payment.Before)||balance.Runs!=payment.Before.Runs||
                payment.NativeReleased&&payment.Before.SameAwards(payment.After))
            {Unresolved(payment,"The saved profile and original native reward boundary cannot be reconciled automatically.");return false;}
            AccessTools.Method(typeof(GameExitUI),"EvalutaeAnimation").Invoke(screen,null);
            if(screen.TrueCount!=payment.Score||Math.Min(RoleTable.Instance.Money,1000)!=payment.Coins)
            {Unresolved(payment,"The current native score or carried money differs from the frozen award.");return false;}
            payment.NativeReleased=true;payment.Status="Prepared";payment.Reason="";World.WritePayment(payment);
            payingScreen=screen;paying=payment;executingReturn=true;return true;
        }
        private void Unresolved(EndingPayment p,string reason)
        {if(p.Status!="NeedsReconciliation"||p.Reason!=reason){p.Status="NeedsReconciliation";p.Reason=reason;World.WritePayment(p);}UIManager.Instance?.ShowTip(reason);}
        private void LeavePaidWindow(GameExitUI screen,FinalePhase state)
        {
            World.ConfirmFinale(state);
            if(!World.IsRemote){state.Stage="Settled";PersistFinale(state);}
            GameApp.Instance.ReturnToMenu();screen.Close();
        }
        private static bool FlushNativeAward(GameExitUI __instance)
        {
            var h=current;if(h==null||!ReferenceEquals(__instance,h.payingScreen))return true;
            h.FlushPayment();
            WriteModeColumn(GameSaveManager.GetNowSave(),Claimed,bool.TrueString);return false;
        }
        private static void FlushPendingAward()
        {
            var h=current;if(h?.payingScreen==null||h.paying==null||!h.executingReturn)return;
            h.FlushPayment();h.CompleteClosing(h.payingScreen,h.paying,ReferenceEquals(h.payingScreen,h.originalSelection));
            var state=h.LocalFinale();if(state!=null&&h.World.IsRemote)h.World.ConfirmFinale(state);
        }
        private void FlushPayment()
        {
            var screen=payingScreen;var p=paying;
            if(screen==null||p==null||p.Status!="Prepared"||!exitPages.TryGetValue(screen,out var original)||!World.Owns(original.Lifetime)||
                World.LocalMember!=p.Player||!ReferenceEquals(UIManager.Instance?.GetUI<GameExitUI>("GameExitUI"),screen))return;
            var actual=EndingBalance.Read(screen.gameRuntimeData);
            p.Observed=actual;
            if(!actual.SameAwards(p.After)||actual.Runs!=p.Before.Runs)
            {Unresolved(p,"The native wallet, experience, truth or play count differed after the award.");throw new InvalidDataException(p.Reason);}
            NativeProfileFile.Replace(screen.gameRuntimeData);p.NativeGrantSaved=true;p.Status="AssetsSaved";World.WritePayment(p);
        }
        private void CompleteClosing(GameExitUI screen,EndingPayment p,bool original)
        {
            if(!p.NativeGrantSaved||p.Stash==null||p.Player!=World.LocalMember||!exitPages.TryGetValue(screen,out var page)||page.Operation!=p.Operation)
                throw new InvalidOperationException("The original personal safebox or native award evidence is unavailable.");
            var profile=screen.gameRuntimeData;var actual=EndingBalance.Read(profile);p.Observed=actual;
            if(!actual.SameAwards(p.After)||actual.Runs!=p.Before.Runs&&actual.Runs!=p.After.Runs)
            {Unresolved(p,"The original personal reward or play count cannot be verified.");throw new InvalidDataException(p.Reason);}
            if(actual.Runs==p.After.Runs&&p.Stash.Actual(profile)!=p.Stash.After)
            {Unresolved(p,"The original run count advanced without matching original safebox evidence.");throw new InvalidDataException(p.Reason);}
            p.Stash.Apply(profile,original);
            profile.playCount=p.After.Runs;NativeProfileFile.Replace(profile);
            p.Observed=EndingBalance.Read(profile);p.Status="Completed";p.Reason="Original native award, safebox and play count were durably recorded before leaving.";
            World.WritePayment(p);ExitClosed.SetValue(screen,false);
        }
        private static Exception? RecoverFailedExit(GameExitUI __instance,Exception? __exception)
        {
            var h=current;if(h==null||!ReferenceEquals(__instance,h.payingScreen))return __exception;
            h.executingReturn=false;if(__exception==null)return null;
            ExitClosed.SetValue(__instance,false);
            if(h.paying!=null)try{h.Unresolved(h.paying,__exception.GetBaseException().Message);}catch{}
            h.FinaleError(__exception);return null;
        }
        private static void BeforeNativeExit(GameExitUI __instance)
        {
            var h=current;if(h==null||!h.exitPages.TryGetValue(__instance,out _))return;
            h.closingScreen=__instance;ExitClosed.SetValue(__instance,false);
        }
        private static bool ProtectUnfinishedEnding(GameServer __instance)
        {
            var h=current;var screen=h?.closingScreen??h?.payingScreen;
            if(h!=null&&ReferenceEquals(__instance,GameServer.Instance)&&!h.ReadyToSettle())return false;
            if(h==null||ReferenceEquals(screen,null)||!h.exitPages.TryGetValue(screen!,out var page)||
                !ReferenceEquals(__instance,page.Server)||page.Run!=SaveKey())return true;
            try{return h.World.FindPayment(h.World.LocalMember,page.Operation)?.Status=="Completed";}
            catch(Exception ex){h.FinaleError(ex);return false;}
        }
        private static void AfterNativeExit(GameExitUI __instance)
        {
            var h=current;if(h!=null&&ReferenceEquals(h.closingScreen,__instance))h.closingScreen=null;
            var p=h?.paying;
            if(h==null||p==null||!ReferenceEquals(h.payingScreen,__instance))return;
            try
            {
                if(p.Status!="Completed")Diag.For(h.World.Log, "mode.settlement-resume-required")?.Write(("operation", p.Operation), ("reason", p.Status));
            }
            catch(Exception ex){h.FinaleError(ex);}
            finally{h.paying=null;h.payingScreen=null;h.originalSelection=null;h.executingReturn=false;}
        }
    }
}
