using System;
using Aura.Core.GUI;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation
{
    internal sealed class ViewHost
    {
        internal sealed class View
        {
            internal readonly ViewId Id;
            internal ViewDefinition Definition;
            internal ViewRegistration Handle;
            internal readonly Dictionary<SessionAccess,Binding> Owners = new Dictionary<SessionAccess,Binding>();
            internal SessionAccess? ActiveOwner {get;private set;}
            internal void SelectOwner()=>ActiveOwner=Owners.Where(p=>Equivalent(p.Value.Definition,Definition))
                .OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).Select(p=>p.Key).FirstOrDefault();
            internal View(ViewId id,ViewDefinition definition)
            { Id=id; Definition=definition; Handle=new ViewRegistration(id,1); }
        }
        internal sealed class Binding
        {
            internal readonly ViewDefinition Definition;
            internal readonly long Revision;
            internal readonly Func<ViewContext,ViewComponent> Render;
            internal readonly Func<ViewContext,ViewAction,Result<Unit>>? Activate;
            internal Binding(ViewDefinition definition,long revision,Func<ViewContext,ViewComponent> render,Func<ViewContext,ViewAction,Result<Unit>>? activate)
            {Definition=definition;Revision=revision;Render=render; Activate=activate;}
        }
        internal sealed class Instance
        {
            internal readonly View View;
            internal readonly SessionAccess Owner;
            internal readonly ViewContext Context;
            internal readonly ViewComponent Root;
            internal readonly Dictionary<string,ViewComponent> Components;
            internal HashSet<(string Provider,string Id)>? Templates;
            internal int Gestures;
            internal bool RefreshPending;
            internal ViewComponent? DirectoryExit;
            internal readonly ViewComponent? OpenField;
            internal Instance(View view,SessionAccess owner,ViewContext context,ViewComponent root,Dictionary<string,ViewComponent> components)
            {View=view; Owner=owner; Context=context; Root=root; Components=components;
                OpenField=components.Values.FirstOrDefault(x=>x.Resource=="detail.select"&&x.Children.Count==2&&x.Children[1].Resource=="detail.dropdown");}
        }
        private readonly ScopeCatalog scopes;
        private readonly Action<string> log;
        private readonly Dictionary<ViewId,View> catalog=new Dictionary<ViewId,View>();
        private readonly Dictionary<(ViewId,ScopeRef),Instance> mounted=new Dictionary<(ViewId,ScopeRef),Instance>();
        // A model refresh invalidates a binding, but may leave the same visible window open.
        private readonly Dictionary<(ViewId Id,ScopeRef Scope),long> visibleBindings = new();
        private readonly Dictionary<ViewId,ViewId> replacements=new Dictionary<ViewId,ViewId>();
        private readonly Dictionary<ViewId,string> conflicts=new Dictionary<ViewId,string>();
        private long nextGeneration;
        internal long Revision { get; private set; }
        private string language="zh-CN";
        private int objects=3,resources=12;
        private bool compactCards;
        internal void DetailCapacity(int objectCount,int resourceCount,bool compact=false)
        {
            if(objects==objectCount&&resources==resourceCount&&compactCards==compact)return;
            bool change=compactCards!=compact;compactCards=compact;
            objects=objectCount;resources=resourceCount;
            foreach(var view in mounted.Values.Where(i=>i.Components.Values.Any(v=>v.Resource is "detail.subject" or "detail.material"||change&&(v.Placement?.Style=="Card"||v.Key=="SavedWorks"||v.Key=="TemplateGrid")))
                .Select(i=>i.View).Distinct().ToArray())Refresh(view,true);
        }
        internal string Language
        {
            get=>language;
            set
            {
                if(string.IsNullOrWhiteSpace(value)||language==value)return;
                language=value;
                foreach(var view in mounted.Values.Select(m=>m.View).Distinct().ToArray())Refresh(view,true);
            }
        }
        internal readonly GuiCatalog Gui;
        internal Func<Instance,bool>? MapInteractive,FloatingInteractive;
        internal GuiNavigation? Navigation;
        internal readonly Library.ArchiveCatalog Archives = new Library.ArchiveCatalog();
        internal ViewHost(ScopeCatalog scopes,Action<string> log)
        {this.scopes=scopes;this.log=log;scopes.Released+=DropScope;
            Gui=new GuiCatalog(scopes,log);
            Gui.FindDetail=route=>catalog.TryGetValue(new ViewId(route.Item.Owner.Provider,route.Entry.DetailView!),out var view)?view:null;
            Gui.Changed+=GuiChanged;
            Gui.TemplateChanged+=TemplateChanged;
        }
        internal void RefreshMarket(Instance source)
        {
            if(IsCurrent(source)&&MarketPage.TryGet(source.Root,out _))Refresh(source.View,true);
        }
        internal void RefreshSurface(ViewSurface surface)
        {
            foreach(var view in catalog.Values.Where(v=>v.Definition.Mount.Surface==surface).ToArray())
                Refresh(view,true);
        }
        private GuiCatalog.Route? lastDetail;
        private void GuiChanged()
        {
            // A shared view id and scope do not identify a particular opening.
            var prior=lastDetail;
            lastDetail=Gui.Detail;
            if(prior!=null&&prior!=lastDetail)
            {
                var key=(new ViewId(prior.Item.Owner.Provider,prior.Entry.DetailView!),prior.Context.Scope);
                mounted.Remove(key);
                Closed(key);
            }
            Revision++;
        }
        private void TemplateChanged(string provider,string id)
        {
            foreach(var view in mounted.Values.Where(v=>v.Templates?.Contains((provider,id))==true).Select(i=>i.View).Distinct().ToArray())
                Refresh(view,true);
        }
        internal IViewApi Bind(SessionAccess access)=>new Service(this,access);
        internal void Close()
        {
            scopes.Released-=DropScope;Gui.Changed-=GuiChanged;Gui.TemplateChanged-=TemplateChanged;Gui.Close();
            foreach(var key in visibleBindings.Keys.ToArray()) Closed(key);
            catalog.Clear();mounted.Clear();replacements.Clear();conflicts.Clear();
        }
        internal IReadOnlyList<ViewInspection> Inspect(SessionAccess reader,ScopeRef scope)
        {
            return mounted.Values.Where(i=>i.Context.Scope.Equals(scope)&&reader.CheckRead(i.Context.Scope).IsSuccess&&i.Root.Kind!=ComponentKind.Hidden)
                .Select(i=>new ViewInspection(i.View.Id.Provider.Value,i.View.Id.LocalId,i.View.Definition.Mount.Surface.ToString(),
                    i.View.Id.LocalId,i.Context.Generation,i.View.Handle.Revision.Value)).ToArray();
        }
        private void DropScope(ScopeRef scope)
        {
            foreach(var key in visibleBindings.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())Closed(key);
            foreach(var key in mounted.Keys.Where(k=>k.Item2.Equals(scope)).ToArray())mounted.Remove(key);
            Revision++;
        }
        private void Rebind(View view)
        {
            view.SelectOwner();
            Refresh(view);
            Gui.DetailBindingChanged(view);
        }
        private void Refresh(View view,bool deferGestures=false)
        {
            if(view.Owners.Count==0)
                foreach(var key in visibleBindings.Keys.Where(k=>k.Id.Equals(view.Id)).ToArray()) Closed(key);
            Records.RecordPerformance.Active?.Count("guiRefresh");
            Diag.For(log,"gui.view.refreshed")?.Write(("provider",view.Id.Provider),("view",view.Id.LocalId),("revision",Revision));
            Diag.Owner(log)?.Measure("gui.refresh",1,0);
            foreach(var key in mounted.Keys.Where(k=>k.Item1.Equals(view.Id)).ToArray())
            {
                var instance=mounted[key];
                if(deferGestures&&instance.Gestures>0)instance.RefreshPending=true;else mounted.Remove(key);
            }
            Revision++;
        }
        internal IDisposable BeginGesture(Instance instance)
        {
            instance.Gestures++;
            return new ReleaseAction(()=>{
                instance.Gestures--;
                if(instance.Gestures==0&&instance.RefreshPending&&IsCurrent(instance)){mounted.Remove((instance.View.Id,instance.Context.Scope));Revision++;}
            });
        }
        internal bool Uses(ViewSurface surface)
        {
            foreach(var view in catalog.Values)
                if((view.Definition.Mount.Surface==surface||surface==ViewSurface.Map&&view.Definition.WindowKind==GuiWindowKind.MapWindow)
                    &&scopes.HasKind(view.Definition.Lifetime))return true;
            return false;
        }
        internal IReadOnlyList<View> Visible(ViewSurface surface,Func<View,bool>? canMount=null)
        {
            var views=catalog.Values.Where(v=>v.Definition.Mount.Surface==surface && (canMount==null||canMount(v))).ToArray();
            var suppressed=new HashSet<ViewId>();
            foreach(var group in views.Where(v=>v.Definition.Replaces.HasValue).GroupBy(v=>v.Definition.Replaces!.Value))
            {
                if(!catalog.ContainsKey(group.Key))continue;
                int top=group.Max(v=>v.Definition.Priority);
                var winners=group.Where(v=>v.Definition.Priority==top).ToArray();
                ViewId? selected=null;
                if(winners.Length==1){selected=winners[0].Id;conflicts.Remove(group.Key);}
                else
                {
                    if(replacements.TryGetValue(group.Key,out var previous) && group.Any(v=>v.Id.Equals(previous)))selected=previous;
                    string contenders=string.Join(",",winners.Select(v=>v.Id.Provider+"/"+v.Id.LocalId).OrderBy(id=>id,StringComparer.Ordinal));
                    if(!conflicts.TryGetValue(group.Key,out var reported)||reported!=contenders)
                        Diag.For(log, "view.replacement-conflict")?.Write(
                            ("target", group.Key.Provider + "/" + group.Key.LocalId), ("candidates", contenders), ("retained", (selected.HasValue?selected.Value.Provider+"/"+selected.Value.LocalId:"original")));
                    conflicts[group.Key]=contenders;
                }
                if(selected.HasValue){replacements[group.Key]=selected.Value;suppressed.Add(group.Key);}
                foreach(var v in group)if(!selected.HasValue || !v.Id.Equals(selected.Value))suppressed.Add(v.Id);
            }
            return views.Where(v=>!suppressed.Contains(v.Id)).OrderBy(v=>v.Id.Provider.Value,StringComparer.Ordinal)
                .ThenBy(v=>v.Id.LocalId,StringComparer.Ordinal).ToArray();
        }
        private static readonly string[] DefaultExitKeys={"Back","Close","close","CloseLibrary","Cancel"};

        // Use the same action to decide whether an extension needs an exit and to handle Esc/B.
        // A disabled declared button still owns the command. Never bypass an in-flight action.
        internal static ViewComponent? BackControl(ViewComponent model,string? definitionKey,
            IReadOnlyDictionary<string,ViewComponent> components)
        {
            if((model.DetailBackKey??definitionKey) is string key&&components.TryGetValue(key,out var target)&&
               (target.Kind==ComponentKind.Button||target.Kind==ComponentKind.Search&&target.Text.Length>0))
                return target;
            foreach(string name in DefaultExitKeys)
                if(components.TryGetValue(name,out var button)&&button.Kind==ComponentKind.Button)return button;
            return null;
        }

        private bool UsesToolboxScope(View view)=>view.Definition.Mount.Surface==ViewSurface.FloatingDetail&&
            view.Definition.Lifetime==ScopeKind.Runtime&&Gui.Detail?.Entry is GuiAdventureReader&&Gui.CanMountDetail(view,null);
        internal IReadOnlyList<ScopeRef> Targets(View view)=>UsesToolboxScope(view)
            ?new[]{Gui.Detail!.Context.Scope}:scopes.OfKind(view.Definition.Lifetime);

        private static bool IsMapLayer(ViewDefinition definition)=>
            definition.Mount.Surface==ViewSurface.Map&&definition.Lifetime==ScopeKind.Adventure&&
            definition.WindowKind==Api.GUI.GuiWindowKind.Native&&!definition.CapturesInput;

        internal Result<Instance> Mount(View view,ScopeRef scope)
        {
            if(!catalog.TryGetValue(view.Id,out var live)||live!=view||!scopes.IsLive(scope)||
                view.Definition.Mount.Surface==ViewSurface.FloatingDetail&&!Gui.CanMountDetail(view,scope)||
                !UsesToolboxScope(view)&&scope.Kind!=view.Definition.Lifetime)
                return Result<Instance>.Failure(CoreErrorCode.ScopeClosed,"View or target scope has closed.");
            if(mounted.TryGetValue((view.Id,scope),out var existing))return Result<Instance>.Success(existing);
            if(view.ActiveOwner is not {} owner)return Result<Instance>.Failure(CoreErrorCode.SourceUnavailable,"View has no active owner.");
            var binding=view.Owners[owner];
            var readable=owner.CheckRead(scope);
            if(!readable.IsSuccess)return Result<Instance>.Failure(readable.Error);
            var ctx=new ViewContext(scope,view.Id,++nextGeneration,Language,objects,resources,compactCards);
            var diagnostics=Diag.Owner(log);
            long started=diagnostics?.MetricsEnabled==true?System.Diagnostics.Stopwatch.GetTimestamp():0;
            try
            {
                ViewComponent model;
                HashSet<(string Provider,string Id)>? templates;
                using(ExecutionGuard.Restrict(owner))model=Gui.Render(binding.Render,ctx,out templates);
                var components=new Dictionary<string,ViewComponent>(StringComparer.Ordinal);
                var pending=new Stack<ViewComponent>();pending.Push(model);
                while(pending.Count>0)
                {
                    var node=pending.Pop();
                    if(node?.Conversation!=null&&(node!=model||binding.Activate==null||
                        view.Definition.WindowKind!=Api.GUI.GuiWindowKind.Hud||view.Definition.Mount.Surface!=ViewSurface.BattleHud||
                        view.Definition.Lifetime!=ScopeKind.Battle))
                        return Result<Instance>.Failure(CoreErrorCode.InvalidInput,"Conversations require a battle HUD.");
                    if(node?.Panel!=null&&(node!=model||!(view.Definition.WindowKind==Api.GUI.GuiWindowKind.MapWindow||
                        IsMapLayer(view.Definition)||
                        view.Definition.Mount.Surface==ViewSurface.Overlay&&view.Definition.CapturesInput&&
                        view.Definition.Mount.Rect.Equals(Api.GUI.GuiControls.DetailBounds))||
                        node.Key!="PanelWindow"||binding.Activate==null))
                        return Result<Instance>.Failure(CoreErrorCode.InvalidInput,"Interactive prefab requires a map or detail window.");
                    if(node==null||string.IsNullOrWhiteSpace(node.Key)||!components.TryAdd(node.Key,node)||
                        !Enum.IsDefined(typeof(ComponentKind),node.Kind)||node.Kind==ComponentKind.SplitColumns&&node.Children.Count!=2||node.Kind==ComponentKind.PixelCanvas && node.Pixels==null ||
                        node.Kind==ComponentKind.Prefab && (node.Template==null||!Gui.Valid(owner,node.Template)||node.Values.Count!=node.Template.Spec.Slots.Count) ||
                        node.Kind==ComponentKind.CardPreview && node.Card==null || node.Kind==ComponentKind.Bitmap && node.Bitmap==null || node.Kind==ComponentKind.Diagram && node.Diagram==null ||
                        double.IsNaN(node.Fraction)||double.IsInfinity(node.Fraction))
                        return Result<Instance>.Failure(CoreErrorCode.InvalidInput,"Invalid or duplicate component key.");
                    if(node.Template is {} template)(templates??=new()).Add((template.Registration.Provider,template.Registration.Id));
                    foreach(var child in node.Children)pending.Push(child);
                }
                // Persistent map decoration may have only a resume button, or no action at all.
                if(model.Panel!=null&&!IsMapLayer(view.Definition)&&
                    (!components.TryGetValue("Close",out var close)||close.Kind!=ComponentKind.Button||!close.Enabled))
                    return Result<Instance>.Failure(CoreErrorCode.InvalidInput,"Panel requires a close action.");
                // A provider may supply just a read-only panel. Once its owner's rail is hidden
                // the host must provide the missing return path for both pointer and keyboard.
                ViewComponent? exit=null;
                if(view.Definition.Mount.Surface==ViewSurface.SettingsDetail&&model.Kind!=ComponentKind.Hidden&&
                    (binding.Activate==null||BackControl(model,view.Definition.BackKey,components)==null))
                {
                    string Key(string name)
                    {
                        string key="Core.Directory."+name;
                        while(components.ContainsKey(key))key+="_";
                        return key;
                    }
                    ViewComponent Add(ViewComponent item){components.Add(item.Key,item);return item;}
                    exit=Add(new ViewComponent(Key("Exit"),ComponentKind.Button,"×",
                        accessibleName:new GuiText("关闭","關閉","Close","閉じる").Resolve(ctx.Language)));
                    var title=Add(GuiControls.Heading(Key("Title"),Gui.InlineTool?.Entry?.LocalizedTitle?.Resolve(ctx.Language)??Gui.InlineTool?.Entry?.Title??""));
                    var bar=Add(GuiControls.DetailHeader(Key("Bar"),title,exit));
                    var body=model.Kind is ComponentKind.Text or ComponentKind.Button
                        ?Add(GuiControls.List(Key("Content"),new[]{model})):model;
                    model=Add(GuiControls.Detail(Key("Root"),GuiDetailLayout.Form,bar,body,backKey:exit.Key));
                }
                var result=new Instance(view,owner,ctx,model,components){Templates=templates,DirectoryExit=exit};
                mounted.Add((view.Id,scope),result);
                if(model.Kind==ComponentKind.Hidden)Closed((view.Id,scope));
                else
                {
                    if(!visibleBindings.ContainsKey((view.Id,scope)))
                        diagnostics?.ViewChanged(view.Id.Provider+"/"+view.Id.LocalId+"/"+scope.InstanceId,true);
                    visibleBindings[(view.Id,scope)]=ctx.Generation;
                }
                Diag.For(log,"gui.view.bound")?.Write(("provider",view.Id.Provider),("module",owner.Module),
                    ("view",view.Id.LocalId),("scope",scope.InstanceId),("binding",ctx.Generation),
                    ("revision",view.Handle.Revision.Value),("components",components.Count),("surface",view.Definition.Mount.Surface));
                if(started!=0)diagnostics!.Measure("gui.bind",1,(System.Diagnostics.Stopwatch.GetTimestamp()-started)*1000d/System.Diagnostics.Stopwatch.Frequency);
                return Result<Instance>.Success(result);
            }
            catch(Exception ex){Diag.For(log, "view.render-failed")?.Write(("provider", view.Id.Provider), ("view", view.Id.LocalId), ("reason", ex.GetBaseException()));
                return Result<Instance>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        }
        internal void Unmount(Instance instance,bool sourceLost=false)
        {
            var key=(instance.View.Id,instance.Context.Scope);
            if(mounted.TryGetValue(key,out var actual))
            {
                if(!ReferenceEquals(actual,instance))return;
                mounted.Remove(key);
            }
            if(visibleBindings.TryGetValue(key,out long generation)&&generation==instance.Context.Generation)Closed(key);
            if(sourceLost&&instance.Root.PanelDismissed is {} dismiss)
            {
                try{using(ExecutionGuard.Restrict(instance.Owner))dismiss();}
                catch(Exception ex){instance.Owner.ReportCallback("gui.panel.dismiss",ex);}
            }
        }
        private void Closed((ViewId Id,ScopeRef Scope) key)
        {
            if(!visibleBindings.Remove(key,out long generation))return;
            Diag.For(log,"gui.view.closed")?.Write(("provider",key.Id.Provider),("view",key.Id.LocalId),
                ("scope",key.Scope.InstanceId),("binding",generation));
            Diag.Owner(log)?.ViewChanged(key.Id.Provider+"/"+key.Id.LocalId+"/"+key.Scope.InstanceId,false);
        }
        internal bool IsCurrent(Instance instance) => scopes.IsLive(instance.Context.Scope) &&
            mounted.TryGetValue((instance.View.Id,instance.Context.Scope),out var actual) && ReferenceEquals(actual,instance);
        internal void PreviewEnded(Instance source,string key,bool played)
        {
            if(!IsCurrent(source)||!source.Owner.CheckRead(source.Context.Scope).IsSuccess||
                !source.Components.TryGetValue(key,out var component)||component.Kind!=ComponentKind.Audio||
                component.PreviewEnded is not {} notify)return;
            try{using var guard=ExecutionGuard.Restrict(source.Owner);notify(played);}
            catch(Exception ex){source.Owner.ReportCallback("gui.preview.ended",ex);}
        }

        internal Result<Unit> Input(Instance source,string key,string? value=null,DiagramGesture? diagram=null)
        {
            var valid=source.Owner.CheckWrite(source.Context.Scope);
            if(!valid.IsSuccess)return valid;
            var definition=source.View.Definition;
            bool detail=definition.Mount.Surface==ViewSurface.FloatingDetail;
            if((definition.WindowKind==Api.GUI.GuiWindowKind.MapWindow||definition.Mount.Surface==ViewSurface.Map&&source.Root.Panel!=null||detail&&Gui.Expanded?.Host==ViewSurface.Map)&&
                MapInteractive?.Invoke(source)!=true)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原地图已被遮挡、切换或正在等待选择。");
            if(detail&&(!Gui.CanMountDetail(source.View,source.Context.Scope)||!Gui.CanSubmitDetail()||FloatingInteractive?.Invoke(source)==false))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"工具小窗已经关闭。");
            if(!mounted.TryGetValue((source.View.Id,source.Context.Scope),out var live)||source!=live)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The component was rebound.");
            // An existing view may expose a dedicated Back key even while a field is open.
            // Resolve that command to the live trigger. Never invoke the covered page action.
            if(value==null&&diagram==null&&source.OpenField is {} active&&key==source.Root.DetailBackKey)
                key=active.Children[0].Key;
            bool Drop(ViewComponent target)=>value!=null&&value!=key&&target.Kind==ComponentKind.Button&&
                source.Components.TryGetValue(value,out var origin)&&
                origin.Kind==ComponentKind.Button&&origin.Enabled&&!origin.Waiting&&((target.Placement?.DragGroup is {Length:>0} group&&origin.Placement?.DragGroup==group)||
                    (target.ReorderGroup!=null&&target.ReorderGroup==origin.ReorderGroup));
            bool Inspect(ViewComponent target)=>value==InventoryCell.InspectAction&&target.Kind==ComponentKind.Button&&
                target.Placement?.AllowInspect==true;
            if(!source.Components.TryGetValue(key,out var component)||!component.Enabled||component.Waiting||
                (diagram!=null ? component.Kind!=ComponentKind.Diagram : value==null ? component.Kind!=ComponentKind.Button :
                    component.Kind is not (ComponentKind.Input or ComponentKind.ConfirmedInput or ComponentKind.Search or ComponentKind.PixelCanvas or ComponentKind.Slider)&&
                    !Drop(component)&&!Inspect(component)))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This component cannot be activated.");
            if(source.OpenField is {} field&&component!=field.Children[0]&&!field.Children[1].Children.Contains(component))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先收起当前选项。");
            if(component==source.DirectoryExit)
            {
                if(Gui.InlineTool?.Owner!=source.Owner||!source.Context.Scope.Equals(Gui.InlineScope)||
                    Gui.InlineTool.Entry?.SettingsView!=source.View.Id.LocalId)
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The directory target has changed.");
                Gui.LeaveTool(false);
                return Result<Unit>.Success(Unit.Value);
            }
            var action=source.View.Owners[source.Owner].Activate;
            if(action==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing action.");
            var diagnostics=Diag.Owner(log);
            using var input=diagnostics?.Correlate(Guid.NewGuid().ToString("N"));
            Diag.For(log,"gui.view.input")?.Write(("provider",source.Owner.Provider),("module",source.Owner.Module),
                ("scope",source.Context.Scope.InstanceId),("view",source.View.Id.LocalId),("key",key),("binding",source.Context.Generation));
            try{return action(source.Context,diagram==null?new ViewAction(key,value):new ViewAction(key,diagram))??Result<Unit>.Failure(CoreErrorCode.InvalidInput,"No input result.");}
            catch(Exception ex){return Result<Unit>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        }
        private static bool Valid(ViewDefinition definition)
        {
            if(definition==null||string.IsNullOrWhiteSpace(definition.Id)||string.IsNullOrWhiteSpace(definition.Version)||definition.Mount==null||
                !Enum.IsDefined(typeof(ViewSurface),definition.Mount.Surface)||!Enum.IsDefined(typeof(ScopeKind),definition.Lifetime))return false;
            if(definition.WindowKind==Api.GUI.GuiWindowKind.MapWindow&&
                (definition.Lifetime!=ScopeKind.Adventure||definition.Mount.Surface!=ViewSurface.Overlay))return false;
            var r=definition.Mount.Rect;
            return !new[]{r.Left,r.Bottom,r.Right,r.Top,r.OffsetLeft,r.OffsetBottom,r.OffsetRight,r.OffsetTop}.Any(x=>float.IsNaN(x)||float.IsInfinity(x)) &&
                definition.Theme.FontSize>0 && (definition.Replaces==null || !string.IsNullOrEmpty(definition.Replaces.Value.LocalId));
        }
        private static bool Equivalent(ViewDefinition a,ViewDefinition b)=>a.Version==b.Version&&a.Lifetime==b.Lifetime&&
            a.Mount.Surface==b.Mount.Surface&&a.Mount.Container==b.Mount.Container&&a.Mount.Rect.Equals(b.Mount.Rect)&&
            a.WindowKind==b.WindowKind && a.BackKey==b.BackKey && a.Style?.Id==b.Style?.Id && a.Style?.Gap==b.Style?.Gap &&
            a.Style?.Padding==b.Style?.Padding && a.Style?.ControlHeight==b.Style?.ControlHeight && a.Style?.Highlight==b.Style?.Highlight &&
            a.Style?.Disabled==b.Style?.Disabled && a.Theme.Foreground==b.Theme.Foreground&&a.Theme.Background==b.Theme.Background&&a.Theme.Accent==b.Theme.Accent&&
            a.Theme.FontSize==b.Theme.FontSize&&a.Replaces.Equals(b.Replaces)&&a.Priority==b.Priority && a.CapturesInput==b.CapturesInput;

        private bool Cycles(ViewId id,ViewDefinition definition)
        {
            var seen=new HashSet<ViewId>{id};
            var target=definition.Replaces;
            while(target.HasValue)
            {
                if(!seen.Add(target.Value))return true;
                target=catalog.TryGetValue(target.Value,out var view)?view.Definition.Replaces:null;
            }
            return false;
        }

        private sealed class Service : IViewApi, IGuiSource
        {
            private readonly ViewHost host;
            private readonly SessionAccess owner;
            public IGuiApi Gui => host.Gui.Bind(owner);
            private readonly HashSet<View> leases=new HashSet<View>();
            internal Service(ViewHost host,SessionAccess owner)
            {this.host=host;this.owner=owner;owner.OnClose(()=>{foreach(var v in leases.ToArray())Release(v);});}
            private void Release(View view)
            {
                leases.Remove(view);if(!view.Owners.Remove(owner))return;
                if(view.Owners.Count==0){host.catalog.Remove(view.Id);host.replacements.Remove(view.Id);host.conflicts.Remove(view.Id);}
                else if(!view.Owners.Values.Any(b=>Equivalent(b.Definition,view.Definition)))
                {
                    view.Definition=view.Owners.Values.OrderByDescending(b=>b.Revision).First().Definition;
                    view.Handle=new ViewRegistration(view.Id,view.Handle.Revision.Value+1);
                }
                host.Rebind(view);
            }
            public Result<ViewRegistration> RegisterView(ViewDefinition definition,Func<ViewContext,ViewComponent> render,Func<ViewContext,ViewAction,Result<Unit>>? activate=null)
            {
                var valid=owner.CheckControl();
                if(!valid.IsSuccess)return Result<ViewRegistration>.Failure(valid.Error);
                if(!Valid(definition)||render==null)return Result<ViewRegistration>.Failure(CoreErrorCode.InvalidInput,"Invalid view declaration.");
                var id=new ViewId(owner.Provider,definition.Id);
                if(host.Cycles(id,definition))return Result<ViewRegistration>.Failure(CoreErrorCode.Conflict,"View replacement cycle.");
                if(!host.catalog.TryGetValue(id,out var view))host.catalog.Add(id,view=new View(id,definition));
                else if(!Equivalent(view.Definition,definition))return Result<ViewRegistration>.Failure(CoreErrorCode.Conflict,"View declaration differs.");
                leases.Add(view);
                if(!view.Owners.TryGetValue(owner,out var previous)||!Equivalent(previous.Definition,definition))
                {
                    view.Owners[owner]=new Binding(definition,view.Handle.Revision.Value,render,activate);host.Rebind(view);
                }
                return Result<ViewRegistration>.Success(view.Handle);
            }
            private Result<View> Resolve(ViewRegistration handle,bool declaration=true)
            {
                var control=declaration?owner.CheckControl():owner.CheckRead(owner.Runtime);
                if(!control.IsSuccess)return Result<View>.Failure(control.Error);
                if(handle==null||!host.catalog.TryGetValue(handle.Id,out var view)||!view.Owners.ContainsKey(owner))return Result<View>.Failure(CoreErrorCode.NotAuthorized,"View belongs to another issuer.");
                return ReferenceEquals(view.Handle,handle)?Result<View>.Success(view):Result<View>.Failure(CoreErrorCode.StaleRevision,"View declaration has changed.");
            }
            public Result<ViewRegistration> UpdateView(ViewRegistration handle,ViewDefinition definition,Func<ViewContext,ViewComponent> render,Func<ViewContext,ViewAction,Result<Unit>>? activate=null)
            {
                var found=Resolve(handle);
                if(!found.IsSuccess)return Result<ViewRegistration>.Failure(found.Error);
                if(!Valid(definition)||definition.Id!=handle.Id.LocalId||render==null||definition.Replaces.Equals(handle.Id))return Result<ViewRegistration>.Failure(CoreErrorCode.InvalidInput,"Invalid replacement declaration.");
                var view=found.Value;
                if(host.Cycles(view.Id,definition))return Result<ViewRegistration>.Failure(CoreErrorCode.Conflict,"View replacement cycle.");
                view.Handle=new ViewRegistration(handle.Id,handle.Revision.Value+1);
                view.Definition=definition;view.Owners[owner]=new Binding(definition,view.Handle.Revision.Value,render,activate);
                host.Rebind(view);return Result<ViewRegistration>.Success(view.Handle);
            }
            public Result<Unit> Refresh(ViewRegistration handle)
            {var found=Resolve(handle,false);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);host.Refresh(found.Value,true);return Result<Unit>.Success(Unit.Value);}
            public Result<Unit> Unregister(ViewRegistration handle)
            {var found=Resolve(handle);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);Release(found.Value);return Result<Unit>.Success(Unit.Value);}
        }
    }
}
