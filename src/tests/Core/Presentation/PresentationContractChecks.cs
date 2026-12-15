using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Content.Tests
{
    internal static class PresentationContractChecks
    {
        private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
        private static void Check(bool correct,string reason){if(!correct)throw new InvalidOperationException(reason);}
        private static void Error<T>(Result<T> result,CoreErrorCode code)=>Check(!result.IsSuccess&&result.Error.Code==code,"Expected "+code);
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference CompleteTransientChoice(IChoiceApi choices,ScopeRef scope,int index)
        {
            var captured=new byte[16384];
            var weak=new WeakReference(captured);
            var request=new ChoiceRequest("transient"+index,scope,"一次交互",new[]{new ChoiceOption("ok","确认")});
            var handle=Ok(choices.Request(request,_=>{captured[0]++;return Result<Unit>.Success(Unit.Value);},_=>captured[1]++));
            Ok(choices.Confirm(handle,"ok"));
            Check(Ok(choices.Read(handle)).Status==ChoiceStatus.Submitted,"A finished interaction lost its receipt.");
            return weak;
        }
        internal static void Run(string root)
        {
            var anchor=new ViewComponent("Status",ComponentKind.Text,"状态");
            var row=new[]{"one","value"};
            var table=new Aura.Core.Api.GUI.HoverTable("详情",new[]{"名称","效果"},new[]{row});
            var attached=anchor.WithHoverTable(table);
            row[0]="changed";
            Check(anchor.Hover==null&&attached.Key==anchor.Key&&attached.Hover?.Rows.Single()[0]=="one",
                "A hover table must copy its cells and keep the original control declaration immutable.");
            var log=new List<string>();
            var world=new RoundServices("content",1,root,line=>{log.Add(line);Console.WriteLine(line);});
            var a=world.Bind("One","Views");var b=world.Bind("Two","Views");
            var fields=new Dictionary<string,string>{{"slot","flower"}};
            var plain=new ArchiveLine("record","","");var filtered=plain.WithFacets(fields);fields.Clear();
            Check(plain.Facets.Count==0&&filtered.Facets["slot"]=="flower","Book filters retain an immutable copy.");
            var books=Ok(a.GetService<ILibraryArchiveApi>());
            Func<Result<ArchiveQuery>> read=()=>Result<ArchiveQuery>.Success((_,_,_)=>Array.Empty<ArchiveLine>());
            Func<IArchiveNavigation,ArchivePages> factory=_=>throw new InvalidOperationException("Registration must not open a book");
            LibraryArchive Book(string path)=>new LibraryArchive("Book","Archive","Find",new[]{"All"},new[]{"Default"},read,
                new ArchiveBook("archive.bundle","Book.prefab",new[]{"Roster"}).WithPages(factory,path));
            Ok(books.Register(Book("Assets/Actions.prefab")));Ok(books.Register(Book("Assets/Actions.prefab")));
            Ok(Ok(b.GetService<ILibraryArchiveApi>()).Register(Book("Assets/Actions.prefab")));
            Error(books.Register(Book("Assets/Other.prefab")),CoreErrorCode.Conflict);
            Error(books.Register(Book("../outside.prefab")),CoreErrorCode.InvalidInput);
            Console.WriteLine("pass archive declaration equivalence, provider isolation and template validation");
            var run=world.Scopes.Root;var fight=world.Scopes.Open(ScopeKind.Battle,run,OwnerRef.System,"one");
            var va=Ok(a.GetService<IViewApi>());var vb=Ok(b.GetService<IViewApi>());
            var first=new MountSpec(ViewSurface.BattleHud,new ViewRect(.1f,.2f,.4f,.9f),"Left");
            var second=new MountSpec(ViewSurface.BattleHud,new ViewRect(1,1,1,1,-200,-82,16,-4),"ClockBoard");
            var ordinary=GuiControls.Action("regular","应用").WithAction(GuiActionRole.Standard,true,true,GuiControlSize.Large);
            Check(Aura.Core.Presentation.CommonControls.UsesTemplate(ordinary,false,false)&&
                !Aura.Core.Presentation.CommonControls.UsesTemplate(GuiControls.Action("regular","应用"),false,false)&&ordinary.Waiting&&ordinary.Selected&&ordinary.ControlSize==GuiControlSize.Large,
                "A standard button ignored explicit feedback or sizing.");
            Check(GuiControls.SettingsToggle("switch",true).Resource==GuiControls.SettingsToggle("switch",false).Resource,
                "Toggle state invalidated the control's visual identity.");
            var clicks=0;
            var source=GuiControls.Choice("Submit","应用",true);
            var waiting=source.WithAction(GuiActionRole.Primary,waiting:true,size:GuiControlSize.Large);
            Check(!source.Waiting&&source.Selected&&source.ActionRole==GuiActionRole.Choice&&
                waiting.ControlSize==GuiControlSize.Large&&waiting.Waiting&&!waiting.Selected,
                "Changing action state mutated the previous snapshot.");
            try{anchor.WithAction(GuiActionRole.Primary);throw new InvalidOperationException("Text accepted a button role.");}
            catch(ArgumentException){}
            try{source.WithAction((GuiActionRole)300);throw new InvalidOperationException("Unknown role accepted.");}
            catch(ArgumentException){}
            ViewComponent Render(ViewContext ctx)=>new ViewComponent("Root",ComponentKind.Row,children:new[]{
                new ViewComponent("Count",ComponentKind.Text,ctx.Scope.InstanceId),new ViewComponent("Change",ComponentKind.Button,"变更"),waiting});
            var alpha=Ok(va.RegisterView(new ViewDefinition("Count","1",ScopeKind.Battle,first),Render,(ctx,action)=>{clicks++;return Result<Unit>.Success(Unit.Value);}));
            var beta=Ok(vb.RegisterView(new ViewDefinition("Count","1",ScopeKind.Battle,second,new ViewTheme("#FFFFFF","#000000","#227799",18)),Render));
            var both=world.Views.Visible(ViewSurface.BattleHud);
            Check(both.Count==2 && both[0].Definition.Mount.Container!=both[1].Definition.Mount.Container,"Independent HUD positions collapsed");
            var old=Ok(world.Views.Mount(both[0],fight));Ok(world.Views.Input(old,"Change"));
            Error(world.Views.Input(old,"Submit"),CoreErrorCode.NotAuthorized);
            Ok(va.Refresh(alpha));
            Check(!world.Views.IsCurrent(old),"A late texture/audio callback could target a refreshed binding.");
            Error(world.Views.Input(old,"Change"),CoreErrorCode.ScopeClosed);
            var rebound=Ok(world.Views.Mount(both[0],fight));
            Check(rebound.Context.Generation!=old.Context.Generation&&clicks==1,"Recycled binding accepted stale input.");
            world.Views.Language="en";
            Error(world.Views.Input(rebound,"Change"),CoreErrorCode.ScopeClosed);
            var localized=Ok(world.Views.Mount(both[0],fight));
            world.Views.Language="en";
            Check(localized.Context.Language=="en"&&world.Views.IsCurrent(localized)&&clicks==1,
                "Language changes must expire old callbacks exactly once.");
            world.Views.Language="zh-CN";
            beta=Ok(vb.UpdateView(beta,new ViewDefinition("Count","2",ScopeKind.Battle,second,replaces:alpha.Id,priority:1),Render));
            Check(world.Views.Visible(ViewSurface.BattleHud).Single().Id.Equals(beta.Id),"Provider replacement did not win");
            Check(world.Views.Visible(ViewSurface.BattleHud,v=>!v.Id.Equals(beta.Id)).Single().Id.Equals(alpha.Id),"A replacement with no live mount hid its original.");
            var extra=world.Bind("Three","Third");
            var ve=Ok(extra.GetService<IViewApi>());
            var competing=Ok(ve.RegisterView(new ViewDefinition("Alternative","1",ScopeKind.Battle,first,replaces:alpha.Id,priority:1),Render));
            Check(world.Views.Visible(ViewSurface.BattleHud).Single().Id.Equals(beta.Id) &&
                log.Count(l=>l.Contains("event=view.replacement-conflict"))==1,"Ambiguous replacement lost its previous winner or diagnostic.");
            world.Views.Visible(ViewSurface.BattleHud);
            Check(log.Count(l=>l.Contains("event=view.replacement-conflict"))==1,"Repeated polling duplicated the conflict diagnostic.");
            Ok(ve.Unregister(competing));extra.Close();
            Error(va.UpdateView(alpha,new ViewDefinition("Count","2",ScopeKind.Battle,first,replaces:beta.Id),Render),CoreErrorCode.Conflict);
            Ok(vb.Unregister(beta));
            Check(world.Views.Visible(ViewSurface.BattleHud).Single().Id.Equals(alpha.Id),"Removing replacement did not restore original.");
            var otherModule=world.Bind("One","Sibling");
            var sibling=Ok(otherModule.GetService<IViewApi>());
            Ok(sibling.RegisterView(new ViewDefinition("Count","1",ScopeKind.Battle,first),ctx=>new ViewComponent("Sibling",ComponentKind.Text)));
            var v2=Ok(va.UpdateView(alpha,new ViewDefinition("Count","2",ScopeKind.Battle,first),ctx=>new ViewComponent("New",ComponentKind.Text)));
            Check(Ok(world.Views.Mount(world.Views.Visible(ViewSurface.BattleHud).Single(),fight)).Root.Key=="New","An old renderer handled the updated declaration.");
            Ok(va.Unregister(v2));
            Check(Ok(world.Views.Mount(world.Views.Visible(ViewSurface.BattleHud).Single(),fight)).Root.Key=="Sibling","Remaining module lost its view when the updater detached.");
            otherModule.Close();
            var ca=Ok(a.GetService<IChoiceApi>());var cb=Ok(b.GetService<IChoiceApi>());
            var statuses=new List<ChoiceStatus>();int accepted=0;
            ChoiceRequest Ask(string id,bool cancel=true,bool retry=true)=>new ChoiceRequest(id,fight,"请选择",new[]{new ChoiceOption("x","X"),new ChoiceOption("y","Y")},cancel,retry);
            var a1=Ok(ca.Request(Ask("A",false),option=>{accepted++;return Result<Unit>.Success(Unit.Value);},s=>statuses.Add(s.Status)));
            var b1=Ok(cb.Request(Ask("B"),option=>Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"gone")));
            Check(Ok(ca.Read(a1)).Status==ChoiceStatus.Active&&Ok(cb.Read(b1)).Status==ChoiceStatus.Queued,"Choice ordering failed.");
            Error(ca.Cancel(a1),CoreErrorCode.NotAuthorized);
            Error(cb.Confirm(a1,"x"),CoreErrorCode.NotAuthorized);
            var panel=Ok(cb.OpenReadOnly(fight));
            Check(Ok(ca.Read(a1)).Status==ChoiceStatus.Suspended,"Opening an inspector did not suspend the original choice.");
            Error(ca.Confirm(a1,"x"),CoreErrorCode.Conflict);panel.Dispose();
            Check(Ok(ca.Confirm(a1,"x")).Status==ChoiceStatus.Submitted&&accepted==1&&Ok(cb.Read(b1)).Status==ChoiceStatus.Active,"Input transfer failed.");
            Error(ca.Confirm(a1,"x"),CoreErrorCode.Conflict);
            Error(cb.Confirm(b1,"x"),CoreErrorCode.SourceUnavailable);
            Check(Ok(cb.Read(b1)).Status==ChoiceStatus.Active,"Retryable target loss closed choice.");
            Ok(cb.Cancel(b1));
            var released=Enumerable.Range(0,20).Select(i=>CompleteTransientChoice(cb,run,i)).ToArray();
            GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
            Check(released.All(reference=>!reference.IsAlive),"Terminal choices retained callback closures.");
            var invalid=Ok(cb.Request(Ask("no-reselect",true,false),_=>Result<Unit>.Failure(CoreErrorCode.StaleRevision,"target changed")));
            Error(cb.Confirm(invalid,"y"),CoreErrorCode.StaleRevision);Check(Ok(cb.Read(invalid)).Status==ChoiceStatus.Invalidated,"Invalid target stayed active.");
            world.Scopes.Close(fight);
            Error(world.Views.Input(rebound,"Change"),CoreErrorCode.ScopeClosed);
            Error(ca.Read(a1),CoreErrorCode.ScopeClosed);
            Check(!ca.HasPendingInput&&statuses.SequenceEqual(new[]{ChoiceStatus.Active,ChoiceStatus.Suspended,ChoiceStatus.Active,ChoiceStatus.Submitted}),"Focus or old observer leaked.");
            a.Close();b.Close();world.Close();
            MediaRestorationChecks.Run(root);
        }
    }
}
