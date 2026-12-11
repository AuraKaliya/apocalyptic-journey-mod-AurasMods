using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Framework.Capabilities;

/// <summary>One registry per runtime generation. Core handlers are bound to the consuming session,
/// never to a privileged global session. Only immutable declarations are shared across callers.</summary>
internal sealed class CapabilityRegistry
{
    private readonly Dictionary<(string,int),Entry> published = new();
    // Opaque synchronous handlers can call other bound handles outside the declared projection graph.
    private static readonly AsyncLocal<Entry?> Executing = new();
    private static readonly Regex LocalName = new(@"\A[A-Z][a-zA-Z0-9]*(\.[A-Z][a-zA-Z0-9]*)+\z",RegexOptions.CultureInvariant);

    internal IBusinessCapabilities Bind(SessionAccess access, GameBindings game)
    {
        access.OnClose(() =>
        {
            foreach(var pair in published.Where(p=>p.Value.Owner?.Access==access).ToArray())
            {
                pair.Value.Retire();
                published.Remove(pair.Key);
            }
        });
        return new Feature(this,access,game);
    }

    private static bool ReadOnly(CapabilityKind kind) => kind is CapabilityKind.Query or CapabilityKind.Selector
        or CapabilityKind.Condition or CapabilityKind.Expression;

    internal abstract class Entry
    {
        internal readonly CapabilityRegistration Registration;
        internal readonly Feature? Owner;
        internal CapabilityDescriptor Spec => Registration.Descriptor;
        internal bool Active { get; private set; }=true;
        protected Entry(CapabilityDescriptor spec, Feature? owner)
        { Registration=new CapabilityRegistration(spec); Owner=owner; }
        internal bool Visible(Feature caller) => Owner==null || Owner==caller ||
            Spec.Visibility==CapabilityVisibility.Public ||
            (Spec.Visibility==CapabilityVisibility.Provider && Owner.Access.Provider.Equals(caller.Access.Provider));
        internal void Retire() { Active=false; Release(); }
        protected abstract void Release();
        internal abstract bool SameHandler(Entry other);
        // Delegates remain strongly typed. Only the heterogeneous index erases their type.
        internal abstract Delegate Compile(Feature caller, Delegate? source);
    }

    private sealed class TypedEntry<TIn,TValue,TOut> : Entry
    {
        private CapabilityCall<TValue,TOut>? handler;
        internal TypedEntry(CapabilityDescriptor spec,Feature? owner,CapabilityCall<TValue,TOut> handler)
            : base(spec,owner) { this.handler=handler; }
        protected override void Release() => handler=null;
        internal override bool SameHandler(Entry other) => other is TypedEntry<TIn,TValue,TOut> t && handler==t.handler;
        internal override Delegate Compile(Feature caller,Delegate? source)
        {
            var previous=(CapabilityCall<TIn,TValue>?)source;
            CapabilityCall<TValue,TOut> leaf=Invoke;
            if(previous==null) return leaf;
            return (CapabilityCall<TIn,TOut>)(input =>
            {
                var value=previous(input);
                return value.IsSuccess ? Invoke(value.Value) : Result<TOut>.Failure(value.Error);
            });

            Result<TOut> Invoke(TValue input)
            {
                var access=caller.Access;
                var run=handler;
                if(!Active || run==null || Owner?.Access.IsActive==false)
                    return Result<TOut>.Failure(CoreErrorCode.StaleRevision,"能力已更新或撤销，请重新绑定。");
                // A successful upstream result may carry an unknown condition or an absent score.
                if(previous==null && input is null)return Result<TOut>.Failure(CoreErrorCode.InvalidInput,"缺少能力输入。");
                var parent=Executing.Value;
                if(Owner!=null)Executing.Value=this;
                try
                {
                    // Existing Core writes perform their own staging, authority, scope and intent checks.
                    // Provider projections run synchronously under the existing read-only callback guard.
                    using var guard=Owner==null ? null : ExecutionGuard.Restrict(Owner.Access);
                    return run(input) ?? Result<TOut>.Failure(CoreErrorCode.InvalidInput,"处理器未返回结果。");
                }
                catch(Exception ex)
                {
                    access.ReportCapability(Spec.Key.Id,Spec.Key.Major,ex);
                    if((Spec.Effects&CapabilityEffects.Management)!=0)
                        return Result<TOut>.Failure(CoreErrorCode.SourceUnavailable,Spec.Key.Id+" 登记结果未确认，请核对原声明。"+ex.GetBaseException().Message);
                    if(Spec.Effects!=CapabilityEffects.None)
                        return Result<TOut>.Failure(CoreErrorCode.NeedsReconciliation,Spec.Key.Id+
                            " 可能已有步骤生效，请按原意图或原操作核对。"+ex.GetBaseException().Message);
                    return Result<TOut>.Failure(CoreErrorCode.SourceUnavailable,Spec.Key.Id+" · "+ex.GetBaseException().Message);
                }
                finally { if(Owner!=null)Executing.Value=parent; }
            }
        }
    }

    internal static Entry Native<TIn,TOut>(CapabilityDescriptor spec,CapabilityCall<TIn,TOut> handler)
        => new TypedEntry<TIn,TIn,TOut>(spec,null,handler);

    internal static Entry Projection<TIn,TValue,TOut>(CapabilityDescriptor spec,CapabilityCall<TValue,TOut> handler)
        => new TypedEntry<TIn,TValue,TOut>(spec,null,handler);

    internal sealed class Feature : IBusinessCapabilities
    {
        private readonly CapabilityRegistry registry;
        private readonly GameBindings game;
        internal readonly SessionAccess Access;
        internal Feature(CapabilityRegistry registry,SessionAccess access,GameBindings game)
        { this.registry=registry; Access=access; this.game=game; }
        public IBusinessCapabilities CreateFeature()=>new Feature(registry,Access,game);

        private Entry? Find(CapabilityKey key)
        {
            var table=key.Provider=="Core" ? game.Entries : registry.published;
            return table.TryGetValue((key.Id,key.Major),out var e) ? e : null;
        }

        public Result<IReadOnlyList<CapabilityDescriptor>> List()
        {
            var check=Access.CheckRead(Access.Runtime);
            if(!check.IsSuccess)return Result<IReadOnlyList<CapabilityDescriptor>>.Failure(check.Error);
            var items=game.Entries.Values.Concat(registry.published.Values)
                .Where(e=>Resolve(e.Spec.Key).IsSuccess).Select(e=>e.Spec)
                .OrderBy(d=>d.Key.Id,StringComparer.Ordinal).ThenBy(d=>d.Key.Major).ToArray();
            return Result<IReadOnlyList<CapabilityDescriptor>>.Success(Array.AsReadOnly(items));
        }

        // Re-evaluate the entire chain on binding. A replacement cannot widen a private source
        // or turn an apparently pure projection into a write. No graph lookup on the call path.
        private Result<List<Entry>> Resolve(CapabilityKey key)
        {
            var chain=new List<Entry>();
            while(true)
            {
                var entry=Find(key);
                if(entry==null || !entry.Visible(this))
                    return Result<List<Entry>>.Failure(CoreErrorCode.CapabilityUnavailable,"能力或依赖未开放 · "+key.Id+" v"+key.Major);
                var spec=entry.Spec;
                if(!spec.Key.Matches(key))
                    return Result<List<Entry>>.Failure(CoreErrorCode.InvalidInput,"输入输出类型不匹配 · "+key.Id);
                if(chain.Count!=0)
                {
                    var parent=chain[chain.Count-1];
                    if(!entry.Visible(parent.Owner??this) || parent.Spec.Visibility>spec.Visibility ||
                        !ReadOnly(spec.Key.Kind) || spec.Effects!=CapabilityEffects.None)
                        return Result<List<Entry>>.Failure(CoreErrorCode.NotAuthorized,"组合超出依赖的读取范围 · "+key.Id);
                }
                chain.Add(entry);
                if(spec.Source==null)return Result<List<Entry>>.Success(chain);
                key=spec.Source;
            }
        }

        public Result<CapabilityCall<TIn,TOut>> Bind<TIn,TOut>(CapabilityKey<TIn,TOut> key)
        {
            var check=Access.CheckRead(Access.Runtime);
            if(!check.IsSuccess)return Result<CapabilityCall<TIn,TOut>>.Failure(check.Error);
            if(key==null)return Result<CapabilityCall<TIn,TOut>>.Failure(CoreErrorCode.InvalidInput,"缺少能力引用。");
            var path=Resolve(key);
            if(!path.IsSuccess)return Result<CapabilityCall<TIn,TOut>>.Failure(path.Error);
            Delegate? call=null;
            for(int i=path.Value.Count-1;i>=0;i--)call=path.Value[i].Compile(this,call);
            var invoke=(CapabilityCall<TIn,TOut>)call!;
            var entries=path.Value.ToArray();
            return Result<CapabilityCall<TIn,TOut>>.Success(input=>
            {
                var live=Access.CheckRead(Access.Runtime);
                if(!live.IsSuccess)return Result<TOut>.Failure(live.Error);
                foreach(var entry in entries)
                    if(!entry.Active || entry.Owner?.Access.IsActive==false)
                        return Result<TOut>.Failure(CoreErrorCode.StaleRevision,"依赖已更新或撤销 · "+entry.Spec.Key.Id);
                var executing=Executing.Value;
                if(executing!=null)
                {
                    // Only compiled Project edges may compose capabilities. A captured delegate
                    // must not bypass the dependency's visibility, side effects or cycle checks.
                    var reason=entries.Contains(executing)?CoreErrorCode.Conflict:CoreErrorCode.NotAuthorized;
                    return Result<TOut>.Failure(reason,"未声明的嵌套调用，请显式登记投影 · "+executing.Spec.Key.Id+" → "+key.Id);
                }
                return invoke(input);
            });
        }

        public Result<CapabilityRegistration> RegisterRead<TIn,TOut>(CapabilityDescriptor descriptor,
            CapabilityCall<TIn,TOut> handler,CapabilityRegistration? replace=null)
        {
            if(descriptor?.Key is not CapabilityKey<TIn,TOut> || descriptor.Source!=null || handler==null ||
                descriptor.Implementation!=ImplementationKind.CustomHandler)
                return Invalid("只读处理器的类型或实现形态不匹配。");
            return Publish(new TypedEntry<TIn,TIn,TOut>(descriptor,this,handler),replace);
        }

        public Result<CapabilityRegistration> Project<TIn,TValue,TOut>(CapabilityDescriptor descriptor,
            CapabilityKey<TIn,TValue> source,CapabilityCall<TValue,TOut> project,CapabilityRegistration? replace=null)
        {
            if(descriptor?.Key is not CapabilityKey<TIn,TOut> || source==null || project==null ||
                descriptor.Implementation!=ImplementationKind.Composite || descriptor.Source?.Matches(source)!=true)
                return Invalid("投影输入、来源或输出类型不匹配。");
            return Publish(new TypedEntry<TIn,TValue,TOut>(descriptor,this,project),replace);
        }

        private static Result<CapabilityRegistration> Invalid(string message)
            =>Result<CapabilityRegistration>.Failure(CoreErrorCode.InvalidInput,message);

        private Result<CapabilityRegistration> Publish(Entry next,CapabilityRegistration? replace)
        {
            var check=Access.CheckControl();
            if(!check.IsSuccess)return Result<CapabilityRegistration>.Failure(check.Error);
            var spec=next.Spec;
            var key=spec.Key;
            if(key.Kind==CapabilityKind.Condition && key.Output!=typeof(bool) && key.Output!=typeof(bool?))
                return Invalid("条件仅支持 bool 或 bool?，空值表示未知。");
            if(key.Provider!=Access.Provider.Value || string.Equals(key.Provider,"Core",StringComparison.OrdinalIgnoreCase) ||
                key.Provider.Contains("/"))
                return Result<CapabilityRegistration>.Failure(CoreErrorCode.NotAuthorized,"只能登记本提供者的能力。");
            if(key.Major<1 || !LocalName.IsMatch(key.LocalId??"") || string.IsNullOrWhiteSpace(spec.Title) ||
                !Enum.IsDefined(typeof(CapabilityDomain),spec.Domain) || !Enum.IsDefined(typeof(CapabilityLevel),spec.Level) ||
                !Enum.IsDefined(typeof(CapabilityVisibility),spec.Visibility) ||
                !ReadOnly(key.Kind) || spec.Effects!=CapabilityEffects.None)
                return Invalid("只读声明的身份、性质、范围或副作用无效。");
            var old=Find(key);
            if(replace!=null && old?.Registration!=replace)
                return Result<CapabilityRegistration>.Failure(CoreErrorCode.StaleRevision,"原登记已失效。");
            if(old!=null)
            {
                if(old.Owner!=this || !old.Spec.Key.Matches(key))
                    return Result<CapabilityRegistration>.Failure(CoreErrorCode.Conflict,"该身份已属于其他功能或签名。");
                if(spec.Equivalent(old.Spec) && old.SameHandler(next))
                    return Result<CapabilityRegistration>.Success(old.Registration);
                if(replace==null)return Result<CapabilityRegistration>.Failure(CoreErrorCode.Conflict,"请使用原登记凭据显式更新。");
            }
            if(registry.published.Keys.Any(k=>k.Item1!=key.Id && StringComparer.OrdinalIgnoreCase.Equals(k.Item1,key.Id)))
                return Invalid("能力身份不能只以大小写区分。");
            if(spec.Source!=null)
            {
                var dependency=Resolve(spec.Source);
                if(!dependency.IsSuccess)return Result<CapabilityRegistration>.Failure(dependency.Error);
                var path=dependency.Value;
                if(path.Any(e=>e==old))
                    return Invalid("循环依赖 · "+key.Id+" → "+string.Join(" → ",path.Select(e=>e.Spec.Key.Id)));
                if(path.Count>=64)return Invalid("投影链过深。");
                if(path.Any(e=>spec.Visibility>e.Spec.Visibility || !ReadOnly(e.Spec.Key.Kind) || e.Spec.Effects!=CapabilityEffects.None))
                    return Result<CapabilityRegistration>.Failure(CoreErrorCode.NotAuthorized,"只读组合不能扩大来源权限或包含动作。");
            }
            registry.published[(key.Id,key.Major)]=next;
            old?.Retire();
            return Result<CapabilityRegistration>.Success(next.Registration);
        }

        public Result<Unit> Unregister(CapabilityRegistration registration)
        {
            var check=Access.CheckControl();
            if(!check.IsSuccess)return check;
            if(registration==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"缺少登记凭据。");
            var key=registration.Descriptor.Key;
            var entry=Find(key);
            if(entry?.Registration!=registration)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"登记已失效。");
            if(entry.Owner!=this)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"只能撤销本功能的声明。");
            registry.published.Remove((key.Id,key.Major));
            entry.Retire();
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
