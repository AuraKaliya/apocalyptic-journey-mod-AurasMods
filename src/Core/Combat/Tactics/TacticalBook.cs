using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalBook
{
    private readonly Dictionary<string,(SessionAccess Owner,string Source,TacticalKnowledge Entry)> entries=new(StringComparer.Ordinal);
    internal Func<string,string,bool,bool>? Owns;
    private SessionAccess? projectionOwner;
    private CompanionCollectionRegistration? projectionCollection;
    internal Func<SessionAccess,CompanionCollectionRegistration,bool>? Holds;
    internal bool HasProjection=>projectionOwner?.IsActive==true&&projectionCollection!=null&&Holds?.Invoke(projectionOwner,projectionCollection)==true;
    internal string ProjectionProvider=>HasProjection?projectionOwner!.Provider.Value:"";
    internal void WithdrawProjection(SessionAccess owner,CompanionCollectionRegistration collection)
    {
        if(projectionOwner!=owner||projectionCollection!=collection)return;
        projectionOwner=null;projectionCollection=null;ProjectionChanged?.Invoke();
    }
    internal bool SuppliesProjection(SessionAccess owner)=>owner==projectionOwner&&HasProjection;
    internal Action? ProjectionChanged;
    internal int Revision {get;private set;}
    internal ITacticalKnowledgeApi Bind(SessionAccess access)
    {
        var publisher=new Publisher(this,access);
        if(access.Module.Value=="Runtime"&&Files!=null)
            publisher.Discover(Files(access.Provider.Value));
        return publisher;
    }
    internal TacticalKnowledge? Lookup(string id)=>entries.TryGetValue(id,out var item)?item.Entry:null;
    internal string Provider(string id)=>entries.TryGetValue(id,out var item)?item.Owner.Provider.Value:"";
    internal string Describe(string id)=>entries.TryGetValue(id,out var item)?item.Entry.Title+" · "+item.Source+"\n"+item.Entry.Detail:"";
    internal IEnumerable<TacticalKnowledge> Skills(string career)=>entries.Values.Select(x=>x.Entry).Where(k=>career.Length>0&&k.SkillCareer==career);
    private sealed partial class Publisher:ITacticalKnowledgeApi,IKnowledgePublisher
    {
        private readonly TacticalBook book;
        private readonly SessionAccess owner;
        internal Publisher(TacticalBook book,SessionAccess owner){this.book=book;this.owner=owner;}
        public Result<Unit> RegisterProjection(CompanionCollectionRegistration collection)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(owner.IsTool()||collection==null||!collection.Collection.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||
                book.Holds?.Invoke(owner,collection)!=true)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先登记本模块所属的投影来源。");
            if(book.projectionOwner!=null)return book.projectionOwner==owner&&book.projectionCollection==collection?ok:
                Result<Unit>.Failure(CoreErrorCode.Conflict,"已有投影策略来源。");
            book.projectionOwner=owner;book.projectionCollection=collection;
            owner.OnClose(()=>book.WithdrawProjection(owner,collection));
            book.ProjectionChanged?.Invoke();
            return ok;
        }
        public Result<Unit> Register(string version,IReadOnlyList<TacticalKnowledge> items)
        {
            var ready=owner.CheckControl();if(!ready.IsSuccess)return ready;
            if(owner.IsTool())return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"制作工具不能登记战术知识。");
            if(string.IsNullOrWhiteSpace(version)||version.Length>60||items==null)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请提供有效的知识版本和条目。");
            using(ExecutionGuard.Restrict(owner))items=items.Take(513).ToArray();
            ready=owner.CheckControl();if(!ready.IsSuccess)return ready;
            if(items.Count is <1 or >512)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"一次请提供 1 到 512 条知识。");
            string provider=owner.Provider.Value,source=provider+" "+version;
            var unique=new HashSet<string>(StringComparer.Ordinal);
            foreach(var item in items)
            {
                if(item==null||string.IsNullOrWhiteSpace(item.Definition)||!item.Definition.StartsWith(provider+"_",StringComparison.Ordinal)||
                   !unique.Add(item.Definition)||string.IsNullOrWhiteSpace(item.Title)||item.Title.Length>80||
                   string.IsNullOrWhiteSpace(item.Detail)||item.Detail.Length>1200||item.Amount<0||item.Minimum<0||
                   item.Definition.Length>180||item.SkillCareer==null||item.Resource==null||
                   book.Owns?.Invoke(provider,item.Definition,false)==false||
                   item.SkillCareer.Length>0&&(!item.SkillCareer.StartsWith(provider+"_",StringComparison.Ordinal)||
                       book.Owns?.Invoke(provider,item.SkillCareer,true)==false)||
                   item.Minimum>0&&string.IsNullOrWhiteSpace(item.Resource))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"知识条目须属于当前提供者并具有有效的名称与规则。");
                if(book.entries.TryGetValue(item.Definition,out var prior)&&(prior.Owner!=owner||prior.Source!=source||
                    JsonConvert.SerializeObject(prior.Entry)!=JsonConvert.SerializeObject(item)))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"该对象已有其他知识声明。");
            }
            var added=items.Where(i=>!book.entries.ContainsKey(i.Definition)).ToArray();
            if(added.Length==0)return ready;
            foreach(var item in added)book.entries.Add(item.Definition,(owner,source,item));
            book.Updated();
            owner.OnClose(()=>{foreach(var item in added)book.entries.Remove(item.Definition);book.Updated();});
            return ready;
        }
    }
}
