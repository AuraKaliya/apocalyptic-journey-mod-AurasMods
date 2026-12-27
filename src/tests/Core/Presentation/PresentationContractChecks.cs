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
        private static void CheckDiagram()
        {
            foreach (var (width,height) in new[]{(520,610),(1040,420),(1300,384),(2560,960)})
            {
                var canvas = new Aura.Core.Presentation.DiagramViewport(width,height);
                Check(Math.Abs(canvas.Width*canvas.Scale-width)<.01 && Math.Abs(canvas.Height*canvas.Scale-height)<.01,
                    "A studio canvas must occupy the full allocated viewport.");
                Check(canvas.Left>=-.01 && canvas.Top>=-.01 &&
                    Math.Abs(canvas.Left+ViewDiagram.ViewWidth*.5-canvas.Width*.5)<.01 &&
                    Math.Abs(canvas.Top+ViewDiagram.ViewHeight*.5-canvas.Height*.5)<.01,
                    "Opening a sidebar changed the world point at the center, or cropped the fitted graph.");
                foreach (var zoom in new[]{.001,1,1.65,3})
                {
                    double px=canvas.ToX(57,-173,zoom), py=canvas.ToY(281,46,zoom);
                    Check(Math.Abs(canvas.FromX(px,-173,zoom)-57)<.00001 && Math.Abs(canvas.FromY(py,46,zoom)-281)<.00001,
                        "Socket hit testing no longer agrees with node placement after zoom/pan.");
                }
            }
            var number = new DiagramPort("out","数值",true,"#FFFF00","Number");
            var amount = new DiagramPort("in","伤害值",false,"#FF00FF","Number");
            var execution = new DiagramPort("in","执行",false,"#FFFF00","Execution");
            Check(number.Accepts(amount) && amount.Accepts(number) && !number.Accepts(execution) && !number.Accepts(number),
                "Wire previews must match direction and signal kind, independently of color.");
        }
        private static void CheckPixelBoard(RoundServices world,IViewApi api,ScopeRef scope,MountSpec mount)
        {
            var camera=new PixelCanvasViewport();
            var rgba=new byte[4*4*4];
            var brush=new PixelCanvas(4,4,rgba,0x123456ff,PixelCanvasGesture.Brush,camera);
            var swatch=new PixelCanvas(4,4,rgba,0,PixelCanvasGesture.Point);
            var crop=new PixelCanvas(4,4,rgba,0,PixelCanvasGesture.Move);
            rgba[0]=77;
            Check(brush.Rgba[0]==0 && swatch.Viewport==null && crop.Viewport==null && camera.ShowGrid,
                "The drawing camera leaked into a swatch, a crop interaction or the immutable pixels.");
            camera.Restore(double.NaN,double.PositiveInfinity,double.NegativeInfinity);
            Check(camera.Zoom==1 && camera.PanX==0 && camera.PanY==0,"Invalid camera coordinates survived recovery.");
            camera.Restore(1,.25,-.125);
            camera.ZoomBy(1);
            Check(Math.Abs(camera.Zoom-1.2)<1e-9 && Math.Abs(camera.PanX-.3)<1e-9 && Math.Abs(camera.PanY+.15)<1e-9,
                "Zooming lost the image position at the center.");
            camera.ZoomBy(int.MaxValue);
            Check(camera.Zoom==8,"The editor allowed unlimited magnification.");
            camera.ZoomBy(int.MinValue);
            Check(camera.Zoom==.5,"The editor allowed a vanishing camera.");
            camera.ShowGrid=false;
            camera.Reset();
            Check(!camera.ShowGrid && camera.PanX==0 && camera.PanY==0 && camera.Zoom==1,
                "Fitting the drawing reset the author's grid choice.");
            var stroke=new Aura.Core.Presentation.PixelStroke();
            var painted=new List<int>();
            void Paint(int x,int y)=>painted.Add(y*4+x);
            stroke.Add(brush,0,0,Paint);
            stroke.Add(brush,1,1,Paint);
            stroke.Add(brush,0,0,Paint);
            string? line=stroke.Complete(brush);
            Check(line=="0,5,10,15" && painted.SequenceEqual(new[]{0,5,10,15}) && stroke.Complete(brush)==null,
                "A fast diagonal skipped cells, revisited the same pixels or submitted twice.");
            stroke.Add(brush,0,0,Paint);stroke.Add(brush,-.1,.1,Paint);stroke.Add(brush,1,0,Paint);
            Check(stroke.Complete(brush)=="0,3","Leaving and reentering drew across an unpainted region.");
            stroke.Add(brush,double.NaN,0,Paint);
            Check(!stroke.Started,"An invalid pointer became a stroke.");
            stroke.Add(brush,.5,.5,Paint);stroke.Clear();
            Check(stroke.Complete(brush)==null,"A cancelled stroke survived pointer release.");
            painted.Clear();
            stroke.Add(swatch,1,0,Paint);stroke.Add(swatch,0,1,Paint);
            Check(stroke.Complete(swatch)=="3","A point gesture failed to keep the first touched cell.");
            stroke.Add(crop,1,0,Paint);stroke.Add(crop,0,1,Paint);
            Check(stroke.Complete(crop)=="-3,3" && painted.Count==0,"A crop or swatch gesture painted the canvas.");

            var received=new List<string>();
            ViewComponent Render(ViewContext ctx)=>new ViewComponent("Sheet",ComponentKind.Column,children:new[]
            {
                new ViewComponent("Draw",new PixelCanvas(4,4,rgba,0,PixelCanvasGesture.Brush,camera)),
                new ViewComponent("Disabled",swatch,false)
            });
            var registration=Ok(api.RegisterView(new ViewDefinition("Board","1",ScopeKind.Battle,mount),Render,
                (_,action)=>{received.Add(action.Value!);return Result<Unit>.Success(Unit.Value);}));
            var board=world.Views.Visible(ViewSurface.BattleHud).Single(v=>v.Id.Equals(registration.Id));
            var first=Ok(world.Views.Mount(board,scope));
            camera.Restore(2,.25,-.25);
            Error(world.Views.Input(first,"Disabled","1"),CoreErrorCode.NotAuthorized);
            Error(world.Views.Input(first,"Draw"),CoreErrorCode.NotAuthorized);
            Ok(world.Views.Input(first,"Draw",line));
            Ok(api.Refresh(registration));
            var next=Ok(world.Views.Mount(board,scope));
            Error(world.Views.Input(first,"Draw","3"),CoreErrorCode.ScopeClosed);
            var rebound=next.Components["Draw"].Pixels!.Viewport!;
            Check(rebound.Zoom==2 && rebound.PanX==.25 && rebound.PanY==-.25 && !rebound.ShowGrid,
                "Rebinding a stroke reset the camera.");
            world.Views.Unmount(next);
            Error(world.Views.Input(next,"Draw","4"),CoreErrorCode.ScopeClosed);
            Ok(api.Unregister(registration));
            Check(received.SequenceEqual(new[]{"0,5,10,15"}),"A retired drawing surface submitted a late stroke.");
        }
        internal static void Run(string root)
        {
            ScenePresentationChecks.Run();
            CheckDiagram();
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
            Check(NativeScopeHooks.AwaitingSteamIdentity(true,"temporary","account")&&
                !NativeScopeHooks.AwaitingSteamIdentity(true,"account","account")&&
                !NativeScopeHooks.AwaitingSteamIdentity(false,"local","Unknown"),"House uses the settled native profile.");
            var books=Ok(a.GetService<ILibraryArchiveApi>());
            Func<Result<ArchiveQuery>> read=()=>Result<ArchiveQuery>.Success((_,_,_)=>Array.Empty<ArchiveLine>());
            Func<IArchiveNavigation,ArchivePages> factory=_=>throw new InvalidOperationException("Registration must not open a book");
            LibraryArchive Book(string path)=>new LibraryArchive("Book","Archive","Find",new[]{"All"},new[]{"Default"},read,
                new ArchiveBook("archive.bundle","Book.prefab",new[]{"Roster"}).WithPages(factory,path));
            Ok(books.Register(Book("Assets/Actions.prefab")));Ok(books.Register(Book("Assets/Actions.prefab")));
            Ok(Ok(b.GetService<ILibraryArchiveApi>()).Register(Book("Assets/Actions.prefab")));
            Error(books.Register(Book("Assets/Other.prefab")),CoreErrorCode.Conflict);
            Error(books.Register(Book("../outside.prefab")),CoreErrorCode.InvalidInput);
            LibraryArchive Home(string id,string file,int right=-156)=>new LibraryArchive(id,"Home","Find",new[]{"All"},new[]{"Default"},read,
                new ArchiveBook("test.bundle","Book.prefab",new[]{"Roster"}).WithPages(factory)
                    .AtHouse(new HouseEntrance(HouseAnchor.Shore,file,6,24,80,-892,right,-112,158)));
            Ok(books.Register(Home("Keeper","Keeper.png")));Ok(books.Register(Home("Keeper","Keeper.png")));
            Error(books.Register(Home("Keeper","Keeper.png",-158)),CoreErrorCode.Conflict);
            Error(books.Register(Home("Escape","../Keeper.png")),CoreErrorCode.InvalidInput);
            Error(books.Register(Home("Narrow","Tiny.png",-800)),CoreErrorCode.InvalidInput);
            Error(Ok(b.GetService<ILibraryArchiveApi>()).Register(Home("Shadow","Other.png")),CoreErrorCode.Conflict);
            Console.WriteLine("pass archive declaration equivalence, provider isolation and template validation");
            var run=world.Scopes.Root;var fight=world.Scopes.Open(ScopeKind.Battle,run,OwnerRef.System,"one");
            var va=Ok(a.GetService<IViewApi>());var vb=Ok(b.GetService<IViewApi>());
            var first=new MountSpec(ViewSurface.BattleHud,new ViewRect(.1f,.2f,.4f,.9f),"Left");
            CheckPixelBoard(world,va,fight,first);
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
            foreach(bool inspect in new[]{false,true})
            {
                var lead=Ok(cb.Request(Ask("lead"),_=>Result<Unit>.Success(Unit.Value)));
                var issued=Ok(ca.Request(Ask("Blueprint/expired"),_=>throw new Exception("Expired choice submitted")));
                ScopeRef? held=issued;
                var tail=Ok(cb.Request(Ask("tail"),_=>Result<Unit>.Success(Unit.Value)));
                IDisposable? reader=null;
                if(inspect){Ok(cb.Cancel(lead));reader=Ok(cb.OpenReadOnly(fight));}
                Check(Ok(ca.Read(issued)).Status==(inspect?ChoiceStatus.Suspended:ChoiceStatus.Queued),"Wrong blueprint fixture");
                Aura.Core.Workshop.Graph.BlueprintExecution.InvalidateChoice(world.Scopes,ref held);
                Aura.Core.Workshop.Graph.BlueprintExecution.InvalidateChoice(world.Scopes,ref held);
                Check(held==null&&!world.Scopes.IsLive(issued)&&Ok(ca.Read(issued)).Status==ChoiceStatus.Invalidated,
                    "Expired blueprint retained its selection");
                if(inspect){Check(Ok(cb.Read(tail)).Status==ChoiceStatus.Suspended,"Inspector lost focus");reader!.Dispose();}
                else{Check(Ok(cb.Read(lead)).Status==ChoiceStatus.Active,"Leading choice lost input");Ok(cb.Cancel(lead));}
                Check(Ok(cb.Read(tail)).Status==ChoiceStatus.Active,"Retired blueprint resurfaced before next valid selection");
                Ok(cb.Cancel(tail));
            }
            int attempts=0;
            var form=Ok(ca.Request(Ask("form",true,false),option=>
            {
                attempts++;
                if(option=="x")throw new Aura.Core.Presentation.ChoiceRouter.RetrySelection("重新选择",new NotSupportedException("Collection is read-only."));
                return Result<Unit>.Success(Unit.Value);
            }));
            var following=Ok(ca.Request(Ask("following",true,false),_=>Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"请先核对手牌")));
            var retry=ca.Confirm(form,"x");
            Error(retry,CoreErrorCode.SourceUnavailable);
            Check(retry.Error.Message=="重新选择"&&Ok(ca.Read(form)).Status==ChoiceStatus.Active&&Ok(ca.Read(following)).Status==ChoiceStatus.Queued,
                "Pre-issue failure lost focus, exposed host details, or skipped to the next effect.");
            Check(Ok(ca.Confirm(form,"y")).Status==ChoiceStatus.Submitted&&attempts==2,"Retry did not complete the original request.");
            Error(ca.Confirm(following,"x"),CoreErrorCode.NeedsReconciliation);
            Check(Ok(ca.Read(following)).Status==ChoiceStatus.Invalidated,"An uncertain write could be repeated.");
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
