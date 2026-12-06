using System;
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
            internal int Gestures;
            internal bool RefreshPending;
            internal Instance(View view,SessionAccess owner,ViewContext context,ViewComponent root,Dictionary<string,ViewComponent> components)
            {View=view; Owner=owner; Context=context; Root=root; Components=components;}
        }
        private readonly ScopeCatalog scopes;
        private readonly Action<string> log;
        private readonly Dictionary<ViewId,View> catalog=new Dictionary<ViewId,View>();
        private readonly Dictionary<(ViewId,ScopeRef),Instance> mounted=new Dictionary<(ViewId,ScopeRef),Instance>();
        private readonly Dictionary<ViewId,ViewId> replacements=new Dictionary<ViewId,ViewId>();
        private readonly Dictionary<ViewId,string> conflicts=new Dictionary<ViewId,string>();
        private long nextGeneration;
        internal long Revision { get; private set; }
        internal ViewHost(ScopeCatalog scopes,Action<string> log)
        {this.scopes=scopes;this.log=log;scopes.Released+=DropScope;}
        internal IViewApi Bind(SessionAccess access)=>new Service(this,access);
        internal void Close(){scopes.Released-=DropScope;catalog.Clear();mounted.Clear();replacements.Clear();conflicts.Clear();}
        internal IReadOnlyList<ViewInspection> Inspect(SessionAccess reader,ScopeRef scope)
        {
            return mounted.Values.Where(i=>i.Context.Scope.Equals(scope)&&reader.CheckRead(i.Context.Scope).IsSuccess&&i.Root.Kind!=ComponentKind.Hidden)
                .Select(i=>new ViewInspection(i.View.Id.Provider.Value,i.View.Id.LocalId,i.View.Definition.Mount.Surface.ToString(),
                    i.View.Id.LocalId,i.Context.Generation,i.View.Handle.Revision.Value)).ToArray();
        }
        private void DropScope(ScopeRef scope)
        {
            foreach(var key in mounted.Keys.Where(k=>k.Item2.Equals(scope)).ToArray())mounted.Remove(key);
            Revision++;
        }
        private void Refresh(View view,bool deferGestures=false)
        {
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
                if(instance.Gestures==0&&instance.RefreshPending&&IsCurrent(instance)){Unmount(instance);Revision++;}
            });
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
                        log("event=view.replacement-conflict target="+group.Key.Provider+"/"+group.Key.LocalId+" candidates="+contenders+" retained="+(selected.HasValue?selected.Value.Provider+"/"+selected.Value.LocalId:"original"));
                    conflicts[group.Key]=contenders;
                }
                if(selected.HasValue){replacements[group.Key]=selected.Value;suppressed.Add(group.Key);}
                foreach(var v in group)if(!selected.HasValue || !v.Id.Equals(selected.Value))suppressed.Add(v.Id);
            }
            return views.Where(v=>!suppressed.Contains(v.Id)).OrderBy(v=>v.Id.Provider.Value,StringComparer.Ordinal)
                .ThenBy(v=>v.Id.LocalId,StringComparer.Ordinal).ToArray();
        }
        internal Result<Instance> Mount(View view,ScopeRef scope)
        {
            if(!catalog.TryGetValue(view.Id,out var live)||live!=view||!scopes.IsLive(scope)||scope.Kind!=view.Definition.Lifetime)
                return Result<Instance>.Failure(CoreErrorCode.ScopeClosed,"View or target scope has closed.");
            if(mounted.TryGetValue((view.Id,scope),out var existing))return Result<Instance>.Success(existing);
            var selected=view.Owners.Where(p=>Equivalent(p.Value.Definition,view.Definition)).OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).First();
            var readable=selected.Key.CheckRead(scope);
            if(!readable.IsSuccess)return Result<Instance>.Failure(readable.Error);
            var ctx=new ViewContext(scope,view.Id,++nextGeneration);
            try
            {
                ViewComponent model;
                using(ExecutionGuard.Restrict(selected.Key))model=selected.Value.Render(ctx);
                var components=new Dictionary<string,ViewComponent>(StringComparer.Ordinal);
                var pending=new Stack<ViewComponent>();pending.Push(model);
                while(pending.Count>0)
                {
                    var node=pending.Pop();
                    if(node==null||string.IsNullOrWhiteSpace(node.Key)||!components.TryAdd(node.Key,node)||
                        !Enum.IsDefined(typeof(ComponentKind),node.Kind)||node.Kind==ComponentKind.PixelCanvas && node.Pixels==null ||
                        node.Kind==ComponentKind.Bitmap && node.Bitmap==null || node.Kind==ComponentKind.Diagram && node.Diagram==null ||
                        double.IsNaN(node.Fraction)||double.IsInfinity(node.Fraction))
                        return Result<Instance>.Failure(CoreErrorCode.InvalidInput,"Invalid or duplicate component key.");
                    foreach(var child in node.Children)pending.Push(child);
                }
                var result=new Instance(view,selected.Key,ctx,model,components);
                mounted.Add((view.Id,scope),result);
                return Result<Instance>.Success(result);
            }
            catch(Exception ex){log("event=view.render-failed provider="+view.Id.Provider+" view="+view.Id.LocalId+" reason="+ex.GetBaseException().Message);
                return Result<Instance>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        }
        internal void Unmount(Instance instance)
        {
            var key=(instance.View.Id,instance.Context.Scope);
            if(mounted.TryGetValue(key,out var actual)&&ReferenceEquals(actual,instance))mounted.Remove(key);
        }
        internal bool IsCurrent(Instance instance) => scopes.IsLive(instance.Context.Scope) &&
            mounted.TryGetValue((instance.View.Id,instance.Context.Scope),out var actual) && ReferenceEquals(actual,instance);
        internal Result<Unit> Input(Instance source,string key,string? value=null,DiagramGesture? diagram=null)
        {
            var valid=source.Owner.CheckWrite(source.Context.Scope);
            if(!valid.IsSuccess)return valid;
            if(!mounted.TryGetValue((source.View.Id,source.Context.Scope),out var live)||source!=live)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"The component was rebound.");
            if(!source.Components.TryGetValue(key,out var component)||!component.Enabled||
                (diagram!=null ? component.Kind!=ComponentKind.Diagram : value==null ? component.Kind!=ComponentKind.Button : component.Kind!=ComponentKind.Input && component.Kind!=ComponentKind.PixelCanvas && component.Kind!=ComponentKind.Slider))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This component cannot be activated.");
            var action=source.View.Owners[source.Owner].Activate;
            if(action==null)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Missing action.");
            try{return action(source.Context,diagram==null?new ViewAction(key,value):new ViewAction(key,diagram))??Result<Unit>.Failure(CoreErrorCode.InvalidInput,"No input result.");}
            catch(Exception ex){return Result<Unit>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        }
        private static bool Valid(ViewDefinition definition)
        {
            if(definition==null||string.IsNullOrWhiteSpace(definition.Id)||string.IsNullOrWhiteSpace(definition.Version)||definition.Mount==null||
                !Enum.IsDefined(typeof(ViewSurface),definition.Mount.Surface)||!Enum.IsDefined(typeof(ScopeKind),definition.Lifetime))return false;
            var r=definition.Mount.Rect;
            return !new[]{r.Left,r.Bottom,r.Right,r.Top,r.OffsetLeft,r.OffsetBottom,r.OffsetRight,r.OffsetTop}.Any(x=>float.IsNaN(x)||float.IsInfinity(x)) &&
                definition.Theme.FontSize>0 && (definition.Replaces==null || !string.IsNullOrEmpty(definition.Replaces.Value.LocalId));
        }
        private static bool Equivalent(ViewDefinition a,ViewDefinition b)=>a.Version==b.Version&&a.Lifetime==b.Lifetime&&
            a.Mount.Surface==b.Mount.Surface&&a.Mount.Container==b.Mount.Container&&a.Mount.Rect.Equals(b.Mount.Rect)&&
            a.Theme.Foreground==b.Theme.Foreground&&a.Theme.Background==b.Theme.Background&&a.Theme.Accent==b.Theme.Accent&&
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

        private sealed class Service : IViewApi
        {
            private readonly ViewHost host;
            private readonly SessionAccess owner;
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
                host.Refresh(view);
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
                    view.Owners[owner]=new Binding(definition,view.Handle.Revision.Value,render,activate);host.Refresh(view);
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
                host.Refresh(view);return Result<ViewRegistration>.Success(view.Handle);
            }
            public Result<Unit> Refresh(ViewRegistration handle)
            {var found=Resolve(handle,false);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);host.Refresh(found.Value,true);return Result<Unit>.Success(Unit.Value);}
            public Result<Unit> Unregister(ViewRegistration handle)
            {var found=Resolve(handle);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);Release(found.Value);return Result<Unit>.Success(Unit.Value);}
        }
    }
}
