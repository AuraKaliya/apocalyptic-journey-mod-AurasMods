using System;
using Aura.Core.Hosting.Bootstrap;

namespace Aura.Networking.Tests
{
    internal static class WorkshopDecisionChecks
    {
        internal static void Run()
        {
            var old=new Version(1,0,0);
            var next=new Version(2,0,0);
            WorkshopReleaseState Evidence(bool proven,bool cached,bool pending,uint published,uint installed,string? cacheDigest,Version? version)=>
                WorkshopStartupDecision.Compare(proven,cached,pending,published,installed,"aaa",cacheDigest,old,version);
            Check(Evidence(false,true,true,20,10,"bbb",next)==WorkshopReleaseState.Unavailable,"different app/item or failed query cannot offer an update");
            Check(Evidence(true,true,false,0,10,"bbb",next)==WorkshopReleaseState.Unavailable,"missing publication timestamp is unverified");
            Check(Evidence(true,true,false,20,20,"aaa",old)==WorkshopReleaseState.Current,"exact cached current publication");
            Check(Evidence(true,true,false,20,20,"bbb",next)==WorkshopReleaseState.UpdateAvailable,"verified Steam cache differs from the installed release");
            Check(Evidence(true,false,false,20,0,null,null)==WorkshopReleaseState.DownloadToVerify &&
                Evidence(true,true,true,20,20,null,null)==WorkshopReleaseState.DownloadToVerify &&
                Evidence(true,true,false,21,20,null,null)==WorkshopReleaseState.DownloadToVerify,"Steam cache state requests verification, separate from a known changed release");
            Check(Evidence(true,true,false,20,20,null,null)==WorkshopReleaseState.Unavailable &&
                Evidence(true,true,false,20,20,"older",new Version(0,9,0))==WorkshopReleaseState.Current,"unknown cached bytes and older installed workshop copies remain distinct");
            var model=new WorkshopStartupDecision();
            int failed=model.BeginCheck();model.FinishCheck(failed,false,false);
            Check(model.CanContinue && model.State==WorkshopDecisionState.Unavailable && !model.BeginUpdate(),"failed query offers retry and installed-only continuation");
            int retry=model.BeginCheck();model.FinishCheck(failed,true,true);
            Check(!model.CanContinue && model.State==WorkshopDecisionState.Checking,"old Steam callback cannot authorize the new round");
            model.FinishCheck(retry,true,true);
            Check(model.State==WorkshopDecisionState.Offered && model.ContinueInstalled() && !model.ContinueInstalled() && !model.BeginUpdate(),
                "declining a known update uses currently installed packages exactly once");
            var accepted=new WorkshopStartupDecision();int round=accepted.BeginCheck();accepted.FinishCheck(round,true,true);
            Check(accepted.BeginUpdate() && !accepted.BeginUpdate() && !accepted.ContinueInstalled(),"one explicit consent starts a single installation");
            accepted.FinishUpdate(true,true);
            Check(accepted.State==WorkshopDecisionState.RestartRequired && !accepted.CanContinue && accepted.BeginCheck()==0,
                "installed files whose old contents were consumed require restarting");
            Check(!accepted.ContinueVerified(null) && !accepted.ContinueVerified(()=>false) && accepted.State==WorkshopDecisionState.RestartRequired &&
                accepted.ContinueVerified(()=>true) && !accepted.CanContinue,"older bridge and failed evidence keep restart required; verified subset requires explicit support");
            var noUpdate=new WorkshopStartupDecision();noUpdate.FinishCheck(noUpdate.BeginCheck(),false,true);
            Check(noUpdate.State==WorkshopDecisionState.Current && noUpdate.ContinueInstalled(),"known current publication allows installed startup");
            var interrupted=new WorkshopStartupDecision();interrupted.FinishCheck(interrupted.BeginCheck(),true,true);
            Check(interrupted.BeginUpdate(),"update accepted");interrupted.FinishUpdate(false,false);
            Check(interrupted.State==WorkshopDecisionState.Unavailable && interrupted.BeginCheck()>1,"failed installation allows independent recheck");
            var identical=new WorkshopStartupDecision();identical.FinishCheck(identical.BeginCheck(),true,true);Check(identical.BeginUpdate(),"download authorized");
            int diskWrites=0;
            bool wrote=WorkshopStartupDecision.InstallIfChanged("Terrias",old,"aaa","Terrias",old,"aaa",()=>diskWrites++);
            identical.FinishUpdate(wrote,true,!wrote);
            Check(!wrote && diskWrites==0 && identical.State==WorkshopDecisionState.Current && identical.ContinueInstalled(),"identical downloaded and locally installed release causes zero disk writes and no restart");
            Console.WriteLine("Startup decision passed with injected Steam publication evidence: available, current, unverified, decline, retry, old callback and restart.");
        }
        private static void Check(bool okay,string message){if(!okay)throw new InvalidOperationException(message);}
    }
}
