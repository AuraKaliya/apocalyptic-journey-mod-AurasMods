using System;
using System.Collections.Generic;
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

namespace Aura.Adventure.Tests
{
    internal static partial class AdventureEventContractChecks
    {
        private sealed class Window : IEventWindow
        {
            internal int Gold=20,Calls;
            internal Action? OnRun;
            internal Action<EventOption>? Script;
            internal Action<string>? Press;
            internal string Entry="",Exit="";
            public string Definition {get;set;}="event_test";
            public string Node=>"1/1";
            public string Save {get;set;}="profile-run";
            public int Wallet=>Gold;
            public bool IsChoosing {get;set;}=true;
            public bool Ended=>!IsChoosing;
            public bool HasPlainEntry=>Entry.Length==0;
            public void PrepareEntry(){IsChoosing=false;}
            public bool IsPlainExit(EventOption option)=>NativeEventScript.IsPlainExit(option,
                new Dictionary<string,string>{{"2Script",Exit},{"EntryScript",Entry}},new Dictionary<string,string>{{"Choice2","1"}});
            public EventOption[] Options()=>Enumerable.Range(1,4).Select(i=>new EventOption("Game/"+i,"原生"+i,nativeIndex:i)).ToArray();
            public IEnumerable<int> NativeBranches()=>new[]{1,2,3,4};
            public bool HasBranch(string branch)=>branch=="event_shop";
            public void Run(EventOption option){Gold-=option.Gold;Calls++;Script?.Invoke(option);OnRun?.Invoke();}
            public void Show(EventPageModel model,Action<string> choose){Press=choose;}
            public void BindOriginal(EventPageModel model,Action<string> choose){Press=choose;}
            public void FinishTeam(){Calls++;}
            public void Notify(string message){}
            public void Enter(){Calls++;}
        }
        private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new Exception(result.Error.Code+" "+result.Error.Message);
        private static void Check(bool pass,string detail){if(!pass)throw new Exception(detail);}
        internal static void Run(string root)
        {
            var scopes=new ScopeCatalog("event",1,Console.WriteLine){ProfileReady=true};
            var adventure=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"game");
            var actor=new SessionAccess(scopes,"AtlasA","Events",Console.WriteLine);
            var registry=new RegistrationRegistry(scopes.Contains,Console.WriteLine,AdventureEventPoints.BeforeOptions,AdventureEventPoints.AfterChoice);
            var operations=new OperationCoordinator(root,Console.WriteLine);
            var network=new NetworkActionService(scopes,operations,Console.WriteLine);
            var world=new AdventureEventService(scopes,registry,operations,network,root,Console.WriteLine,()=>"profile-run");
            var api=world.Bind(actor);
            var window=new Window();
            var original=window.Options();
            var model=new EventPageModel("a","event",adventure,adventure,actor.LocalPlayer,original,window.NativeBranches());
            Check(model.Snapshot().PageCount==1,"four native slots");
            var fifth=new EventOptionEdit(EventEditKind.Add,option:new EventOption("AtlasA/Fifth","入店","event_shop",3));
            var combo=new[]{new EventOptionEdit(EventEditKind.Remove,"Game/2"),new EventOptionEdit(EventEditKind.Add,option:new EventOption("AtlasA/Bad","未知","missing"))};
            Check(!model.Apply("AtlasA",new[]{new EventChanges(combo)},window.HasBranch).IsSuccess&&model.Options.Count==4&&model.Version==1,"atomic provider rollback");
            Check(!model.Apply("AtlasA",new[]{new EventChanges(new[]{new EventOptionEdit(EventEditKind.Clear)})},window.HasBranch).IsSuccess,"explicit empty needs exit");
            foreach(var policy in new[]{EmptyEventAction.NativeEntry,EmptyEventAction.Branch,EmptyEventAction.Block})
            {
                var empty=new EventPageModel("a","event",adventure,adventure,actor.LocalPlayer,original,window.NativeBranches());
                Ok(empty.Apply("AtlasA",new[]{new EventChanges(new[]{new EventOptionEdit(EventEditKind.Clear)},onEmpty:policy,emptyBranchOrReason:policy==EmptyEventAction.Branch?"event_shop":"关闭")},window.HasBranch));
                Check(empty.OnEmpty==policy&&empty.Options.Count==0,"explicit exit");
            }
            Ok(registry.Bind(actor).RegisterHook(new HookDeclaration("Fifth",scopes.Root,"Fifth","1"),AdventureEventPoints.BeforeOptions,
                ctx=>api.SetEventOptions(ctx.Edit,ctx.Revision,new EventChanges(new[]{fifth}))));
            Check(world.Open(window),"render modified page");
            var page=Ok(api.GetEventOptions(adventure,actor.LocalPlayer));
            Check(page.PageCount==2&&page.Options[4].Id=="AtlasA/Fifth"&&page.Options[1].NativeIndex==2,"fifth slot and native index");
            Check(!api.GetEventOptions(adventure,new OwnerRef(OwnerKind.Player,"guest")).IsSuccess,"private event");
            window.OnRun=world.End;
            var receipt=Ok(api.Choose(page,"AtlasA/Fifth","intent"));
            Check(receipt.WalletBefore==20&&receipt.WalletAfter==17&&receipt.Status==EventChoiceState.Submitted,"native fee and synchronous exit");
            Check(Ok(api.Choose(page,"AtlasA/Fifth","intent")).Operation.Equals(receipt.Operation)&&window.Calls==1,"closed-page retry");
            Check(!api.Choose(page,"Game/1","intent").IsSuccess&&Ok(api.GetChoiceReceipt(adventure,receipt.Operation)).OptionId=="AtlasA/Fifth","payload mismatch");
            var members=new[]{"h","c"};var ballot=new EventBallot();var rule=new EventDecisionSpec(EventDecision.Unanimous);
            Check(Ok(ballot.Vote(rule,"h",members,"c","b"))==null&&Ok(ballot.Vote(rule,"h",members,"h","a"))==null,"disagreement remains open");
            Check(Ok(ballot.Vote(rule,"h",members,"c","a"))=="a"&&Ok(ballot.Vote(rule,"h",members,"h","a"))=="a"&&
                !ballot.Vote(rule,"h",members,"h","b").IsSuccess,"members can revise until the one final decision");
            var remaining=new EventBallot();Ok(remaining.Vote(rule,"h",members,"h","b"));
            Check(remaining.Resolve(rule,"h",new[]{"h"})=="b","disconnect recomputes quorum");
            Check(!new EventBallot().Vote(new EventDecisionSpec(EventDecision.Host),"h",members,"c","a").IsSuccess,"host policy");
            world.Close();
            var restored=new AdventureEventService(scopes,registry,operations,network,root,Console.WriteLine,()=>"profile-run");
            Check(Ok(restored.Bind(actor).GetChoiceReceipt(adventure,receipt.Operation)).WalletAfter==17,"receipt recovered from the same save after service restart");
            restored.Close();network.Close();actor.Close();
            CheckContinuations(root);
        }
    }
}
