using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Events;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests
{
    internal static partial class AdventureEventContractChecks
    {
        private sealed class EventSession : IDisposable
        {
            internal readonly Window View=new Window {Definition="event_20",Exit="\n PlayerInfo.EndEvent(); ",Gold=100};
            internal readonly AdventureEventService Service;
            internal readonly IEventApi Api;
            internal readonly ScopeRef Adventure;
            internal readonly List<string> Presented=new List<string>();
            internal int After;
            private readonly SessionAccess actor;
            private readonly NetworkActionService network;
            internal EventPage Page=>Ok(Api.GetEventOptions(Adventure,actor.LocalPlayer));
            internal EventSession(string root,EventChanges? edits=null,bool single=false,string member="",EventSession? server=null)
            {
                var scopes=new ScopeCatalog("events",1,Console.WriteLine){ProfileReady=true};
                if(single){View.Definition="event_2";View.Exit="";}
                if(member.Length!=0)
                {
                    scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,member);
                    scopes.Authority=()=>server==null;
                    View.Save="";
                }
                Adventure=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"game");
                actor=new SessionAccess(scopes,"AtlasA","Events",Console.WriteLine);
                var registry=new RegistrationRegistry(scopes.Contains,Console.WriteLine,AdventureEventPoints.BeforeOptions,AdventureEventPoints.AfterChoice);
                var ops=new OperationCoordinator(root,Console.WriteLine);
                network=new NetworkActionService(scopes,ops,Console.WriteLine);
                Service=new AdventureEventService(scopes,registry,ops,network,root,Console.WriteLine,()=>View.Save);
                if(member.Length!=0)
                {
                    if(server==null){network.SetServer(true);network.SetMembers(member,new[]{member,"guest"});}
                    var sender=new NetworkActionService.Sender(member,server==null,()=>true);
                    network.SetClient(json=>(server??this).network.ReceiveFromClient(sender,json,network.ReceiveFromHost));
                    network.Hello(); // receive scope tokens
                    network.Hello(); // advertise the bound scopes before projections are sent
                }
                Service.PresentedChoice+=(_,_,op)=>Presented.Add(op);
                Api=Service.Bind(actor);
                var hooks=registry.Bind(actor);
                if(edits!=null)
                    Ok(hooks.RegisterHook(new HookDeclaration("Options",scopes.Root,"Options","1"),AdventureEventPoints.BeforeOptions,
                        c=>Api.SetEventOptions(c.Edit,c.Revision,edits)));
                Ok(hooks.RegisterHook(new HookDeclaration("Observe",scopes.Root,"Observe","1"),AdventureEventPoints.AfterChoice,
                    _=>{After++;return Result<StepPlan>.Success(StepPlan.Empty);}));
                View.Script=option=>
                {
                    if(option.NativeIndex==2)View.IsChoosing=false;
                    else View.Gold-=20;
                };
                Check(Service.Open(View)==(edits!=null),"native and edited event windows");
                if(edits==null)Service.BindOriginal(View);
            }
            internal void Tick()=>network.FrameTick();
            internal void ShareSave(){View.Save="profile-run";network.ProjectionsChanged();}
            internal EventChoiceReceipt Choose(string id,string intent)=>Ok(Api.Choose(Page,id,intent));
            public void Dispose(){Service.Close();network.Close();actor.Close();}
        }

        private static void CheckContinuations(string root)
        {
            const string buy="Game/1",exit="Game/2";
            var personal=new EventChanges(decision:new EventDecisionSpec());
            string PathFor(string name)=>Directory.CreateDirectory(Path.Combine(root,name)).FullName;
            using(var s=new EventSession(PathFor("clicks"),personal))
            {
                var v=s.View;
                long revision=s.Page.Revision.Value;
                v.OnRun=()=>v.Press!(buy);
                v.Press!(buy);v.Press(buy);
                Check(v.Calls==2&&v.Gold==60&&s.Page.Revision.Value>revision,"a second click is a new choice, a nested click is not");
                v.Press(exit);v.Press(buy);
                Check(v.Calls==3&&v.Gold==60&&!v.IsChoosing&&s.Presented.Distinct().Count()==3&&s.After==3,"one exit and one notification per click");
            }
            using(var s=new EventSession(PathFor("retries")))
            {
                var first=s.Page;
                var receipt=s.Choose(buy,"one");
                Check(Ok(s.Api.Choose(first,buy,"one")).Operation.Equals(receipt.Operation)&&s.View.Calls==1,"explicit retry reads the original receipt");
                Check(!s.Api.Choose(first,exit,"stale").IsSuccess&&!s.Api.Choose(s.Page,buy,"one").IsSuccess,"old revision and reused intent");
                s.View.OnRun=()=>s.Service.LockChoice(s.View,1);
                var again=s.Choose(buy,"two");
                Check(again.WalletAfter==60&&again.WalletBefore==80&&!again.Operation.Equals(receipt.Operation),"separate wallet deltas");
                Check(first.Options[0].DisabledReason==null&&s.Page.Options[0].DisabledReason!=null&&!s.Api.Choose(s.Page,buy,"locked").IsSuccess,"LockChoice and immutable snapshot");
                s.Choose(exit,"exit");
                Check(!s.Api.Choose(s.Page,"Game/3","late").IsSuccess&&s.View.Calls==3,"EndEvent keeps the view alive only for Entry");
            }
            using(var s=new EventSession(PathFor("terminal")))
            {
                s.View.OnRun=()=>s.View.IsChoosing=false;
                s.Choose(buy,"limit");
                Check(!s.Api.Choose(s.Page,exit,"late").IsSuccess&&s.View.Calls==1,"automatic terminal branch cannot run twice");
            }
            using(var s=new EventSession(PathFor("child"),personal))
            {
                var old=s.View.Press!;
                var next=new Window {Definition="event_Sub_1_2"};
                s.View.OnRun=()=>s.Service.Open(next);
                old(buy);old(exit);
                Check(s.Page.EventId==next.Definition&&s.View.Calls==1&&next.Calls==0,"late click cannot target a child");
                next.Press!(buy);next.Press(buy);
                Check(next.Calls==1,"one-shot page without a verified exit stays submitted");
            }
            using(var s=new EventSession(PathFor("team"),new EventChanges(decision:new EventDecisionSpec(EventDecision.Host))))
            {
                s.Choose(buy,"host");
                Check(s.View.Ended&&!s.Api.Choose(s.Page,exit,"second").IsSuccess&&s.View.Calls==1,"offline host has one decision and an exit");
            }
            var hostRule=new EventChanges(decision:new EventDecisionSpec(EventDecision.Host));
            using(var host=new EventSession(PathFor("host"),hostRule,member:"host"))
            using(var guest=new EventSession(PathFor("guest"),hostRule,member:"guest",server:host))
            {
                Ok(host.Api.SubmitTeamChoice(host.Page,buy,"vote"));
                host.Tick();guest.Tick();
                Check(host.View.Calls==0&&guest.View.Calls==0,"pending save does not consume the team decision");
                host.View.IsChoosing=false;
                host.ShareSave();host.Tick();
                Check(host.View.Calls==0,"wait for the native host view");
                host.View.IsChoosing=true;host.Tick();host.Tick();
                Check(host.View.Calls==1&&host.View.Ended&&host.View.Gold==80,"host executes once then reaches Entry");
                guest.Tick();
                Check(guest.View.Calls==0&&guest.Service.SaveIdentity()=="profile-run","guest waits for its own save verification");
                guest.View.Save=guest.Service.SaveIdentity();guest.Tick();guest.Tick();
                Check(guest.View.Calls==1&&guest.View.Gold==100,"guest follows once without repeating the host script");
            }
            using(var host=new EventSession(PathFor("personal-host"),member:"host"))
            using(var guest=new EventSession(PathFor("personal-guest"),member:"guest",server:host))
            {
                guest.View.Press!(buy);
                Check(guest.View.Calls==0,"unmodified buttons cannot bypass a delayed save projection");
                host.ShareSave();guest.View.Save=guest.Service.SaveIdentity();guest.Tick();
                guest.View.Press(buy);guest.View.Press(exit);
                Check(guest.View.Ended&&guest.View.Calls==2&&guest.View.Gold==80,"personal event proceeds after the host identity arrives");
            }
            var rename=new EventChanges(new[]{new EventOptionEdit(EventEditKind.Replace,exit,new EventOption(exit,"离开",nativeIndex:2),0)});
            string changed=PathFor("renamed");
            using(var s=new EventSession(changed,rename))
            {
                s.View.Press!(buy);s.View.Press(exit);
                Check(s.View.Calls==2&&s.View.Ended,"rename and reorder do not remove the native exit");
            }
            using(var s=new EventSession(changed,rename))
            {
                s.View.Press!(buy);s.View.Press(exit);
                Check(s.View.Calls==1&&s.View.Ended&&s.View.Gold==100&&s.After==0,"renamed pure exit remains valid on reload");
            }
            string single=PathFor("single");
            using(var s=new EventSession(single,single:true))
            {
                s.View.OnRun=()=>s.View.IsChoosing=false;s.View.Press!(buy);
                Check(s.View.Ended&&s.View.Gold==80,"terminal one-shot choice");
            }
            using(var s=new EventSession(single,single:true))
                Check(s.View.Ended&&s.View.Calls==0&&s.After==0,"restore Entry after proven completion without replaying a single-use script");
            string delayed=PathFor("delayed-entry");
            using(var s=new EventSession(delayed,single:true,member:"host"))
            {
                s.ShareSave();s.Tick();s.View.OnRun=()=>s.View.IsChoosing=false;s.View.Press!(buy);
                Check(s.View.Ended&&s.View.Calls==1,"record one-shot event after a delayed save");
            }
            using(var s=new EventSession(delayed,single:true,member:"host"))
            {
                s.ShareSave();
                Check(!s.Api.Choose(s.Page,buy,"too-early").IsSuccess,"an API call cannot consume the pending save");
                s.View.Press!(buy);s.Tick();
                Check(s.View.Ended&&s.View.Calls==0&&s.After==0,"click before next frame restores only the Entry button");
            }
            using(var s=new EventSession(PathFor("exit-failure")))
            {
                var script=s.View.Script;s.View.Script=_=>{};
                Check(s.Choose(exit,"no-end").Status==EventChoiceState.NeedsReconciliation&&s.After==0,"script return alone cannot prove exit");
                s.View.Script=script;
                s.Choose(exit,"retry");
                Check(s.View.Ended&&s.View.Calls==2&&s.After==0,"retry only the safe exit after a failed EndEvent");
            }
            CheckEventRecovery(PathFor("saved"),PathFor("uncertain"));
        }

        private static void CheckEventRecovery(string saved,string uncertain)
        {
            const string buy="Game/1",exit="Game/2";
            OperationId first;
            using(var s=new EventSession(saved))first=s.Choose(buy,"prior").Operation;
            var file=Directory.EnumerateFiles(Path.Combine(saved,"Events"),"*.json").Single();
            var legacy=JObject.Parse(File.ReadAllText(file));
            legacy.Remove("entryReady");
            legacy["before"]=150;legacy["after"]=140;
            File.WriteAllText(file,legacy.ToString());
            string original=File.ReadAllText(file);
            using(var s=new EventSession(saved))
            {
                Check(s.Page.Options[0].DisabledReason!=null&&s.Page.Options[1].DisabledReason==null,"previous format 1 choice permits only leaving");
                Check(!s.Api.Choose(s.Page,buy,"replay").IsSuccess,"do not reconstruct payments on restore");
                s.View.Entry="PlayerInfo.StartLevel();";
                Check(!s.Api.Choose(s.Page,exit,"entry").IsSuccess,"an entry script is not a safe recovery");
                s.View.Entry="";s.View.Exit="PlayerInfo.Money++;PlayerInfo.EndEvent();";
                Check(!s.Api.Choose(s.Page,exit,"effect").IsSuccess,"revalidate the exit script before execution");
                s.View.Exit="PlayerInfo.EndEvent();";
                var left=s.Choose(exit,"recover");
                Check(left.Status==EventChoiceState.Submitted&&s.View.Calls==1&&!s.View.IsChoosing&&s.View.Gold==100&&s.After==0&&s.Presented.Count==0,
                    "recovery uses only native EndEvent without reward observers");
                Check(File.ReadAllText(file)==original&&Ok(s.Api.GetChoiceReceipt(s.Adventure,first)).WalletAfter==140,"keep first receipt intact");
            }
            var paid=new EventOptionEdit(EventEditKind.Replace,exit,new EventOption(exit,"收费离开",gold:1,nativeIndex:2));
            using(var s=new EventSession(saved,new EventChanges(new[]{paid})))
                Check(!s.Api.Choose(s.Page,exit,"paid").IsSuccess&&s.View.Calls==0,"an edited exit cannot spend money on recovery");
            using(var s=new EventSession(uncertain))
            {
                s.View.OnRun=()=>throw new InvalidOperationException("failed after payment");
                var failed=s.Choose(buy,"ambiguous");
                Check(failed.Status==EventChoiceState.NeedsReconciliation&&s.After==0&&s.View.Gold==80,"preserve an uncertain result");
                Check(!s.Api.Choose(s.Page,buy,"again").IsSuccess&&s.View.Calls==1,"do not replay partial effects");
            }
            using(var s=new EventSession(uncertain))
            {
                Check(!s.Api.Choose(s.Page,buy,"reopen").IsSuccess,"durable guard on uncertain result");
                s.Choose(exit,"leave");
                Check(s.View.Gold==100&&s.View.Calls==1&&s.After==0,"a verified pure exit is safe even after interruption");
            }
            File.WriteAllText(file,original.Replace("profile-run","another-save"));
            using(var s=new EventSession(saved))
                Check(!s.Api.Choose(s.Page,exit,"foreign").IsSuccess&&s.View.Calls==0&&!s.Api.GetChoiceReceipt(s.Adventure,first).IsSuccess,"reject mismatched receipt identity");
        }
    }
}
