using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

internal sealed partial class WitchArchive
{
    [DataContract] private sealed class Manifest
    {
        [DataMember(Name="schema")] public int Schema=0;
        [DataMember(Name="labels")] public Dictionary<string,string> Labels=new Dictionary<string,string>();
        [DataMember(Name="entries")] public Entry[] Entries=Array.Empty<Entry>();
    }
    [DataContract] private sealed class Entry
    {
        [DataMember(Name="id")] public string Id="";
        [DataMember(Name="fields")] public Dictionary<string,string> Fields=new Dictionary<string,string>();
    }
    private readonly ICoreSession session;
    private readonly IContentApi catalog;
    private readonly IResourceApi resources;
    private readonly Dictionary<ResourceId,PublishedResourceRef> originalArt=new Dictionary<ResourceId,PublishedResourceRef>();
    private ScopeRef runtime;
    internal WitchArchive(ICoreSession session)
    {
        this.session=session;catalog=session.GetService<IContentApi>().Value;resources=session.GetService<IResourceApi>().Value;
    }
    internal Result<Unit> Register(ScopeRef scope)
    {
        runtime=scope;
        RegisterLinkedImages();
        foreach(var asset in WitchAppearanceResources.All)
            resources.RegisterResource(asset);
        foreach(var asset in WitchArchiveResources.All)
        {
            // A failed registration still pins the intended image. The reader must never use a different
            // release, the career screen, or a personal outfit for an unavailable archive illustration.
            if(asset.Kind==ResourceKind.Image)
            {
                var id=new ResourceId(session.Provider,asset.LocalId);
                originalArt[id]=new PublishedResourceRef(id,asset.Version,asset.Sha256);
            }
            var add=resources.RegisterResource(asset);
            if(!add.IsSuccess && asset.Kind==ResourceKind.Text)return Result<Unit>.Failure(add.Error);
        }
        var text=resources.ResolveResource(new ResourceId(session.Provider,"WitchArchiveText"),scope);
        if(!text.IsSuccess)return Result<Unit>.Failure(text.Error);
        var bytes=resources.ReadPublished(text.Value.Identity,scope);if(!bytes.IsSuccess)return Result<Unit>.Failure(bytes.Error);
        try
        {
            using var input=new MemoryStream(bytes.Value,false);
            var serializer=new DataContractJsonSerializer(typeof(Manifest),new DataContractJsonSerializerSettings{UseSimpleDictionaryFormat=true});
            var data=(Manifest?)serializer.ReadObject(input);
            if(data?.Schema!=1||data.Entries==null||data.Entries.Length==0||data.Entries.Select(r=>r?.Id).Distinct().Count()!=data.Entries.Length)
                return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion,"魔女档案目录无效。");
            if(data.Labels==null||data.Labels.Count==0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"档案缺少界面语言表。");
            var labels=catalog.RegisterContent(new ContentDefinition("ArchiveLabels",ContentKind.Text,data.Labels,requires:new[]{text.Value.Identity}));
            if(!labels.IsSuccess)return Result<Unit>.Failure(labels.Error);
            foreach(var row in data.Entries)
            {
                if(row?.Fields==null||!row.Fields.TryGetValue("Career",out var role)||string.IsNullOrWhiteSpace(role))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"魔女档案缺少原生职业标识。");
                var reg=catalog.RegisterContent(new ContentDefinition("WitchArchive."+row.Id,ContentKind.Text,row.Fields,requires:new[]{text.Value.Identity}));
                if(!reg.IsSuccess)return Result<Unit>.Failure(reg.Error);
            }
        }catch(Exception ex){return Result<Unit>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        var archives=session.GetService<ILibraryArchiveApi>();
        if(!archives.IsSuccess)return Result<Unit>.Failure(archives.Error);
        var book=new ArchiveBook("spiritarchive.bundle",
            "Assets/Terrias/GUI/LibraryBook/Prefabs/Characters/CharacterArchive.prefab",
            new[]{"Profiles","Skills","Story"},order:1).WithPages(nav=>new Pages(this,nav),BookActions.OperationPrefab);
        return archives.Value.Register(new LibraryArchive("Characters","魔女档案","搜索魔女",
            new[]{"全部角色","双主动","双被动"},new[]{"默认顺序","按名称","按称号"},Open,book));
    }

    private Result<ArchiveQuery> Open()
    {
        var all=catalog.ListContributions(new ContentQuery(runtime,ContentKind.Text,session.Provider));
        if(!all.IsSuccess)return Result<ArchiveQuery>.Failure(all.Error);
        var text=new ArchiveText(catalog,runtime);
        var rows=all.Value.Rows.Where(row=>Field(row,"Archive")=="WitchArchive")
            .OrderBy(row=>int.TryParse(Field(row,"Order"),out int order)?order:int.MaxValue)
            .ThenBy(row=>row.Id.LocalId,StringComparer.Ordinal)
            .Select(row=>
            {
                var job=catalog.ResolveNative(ContentKind.Career,Field(row,"Career"),runtime,row.Locale);
                string Read(string field)
                {
                    string current=job.IsSuccess?job.Value.Localize(field):"";
                    return string.IsNullOrWhiteSpace(current)?Localized(row,field):current;
                }
                string name=Read("Name"),title=Read("Title");
                CharacterAppearance Art(string field,ResourceUse use)
                {
                    string key=Field(row,field);
                    return new CharacterAppearance(Field(row,"Career"),use,published:
                        ResourceId.TryParse(key,out var id)&&originalArt.TryGetValue(id,out var expected)?expected:null);
                }
                string action2=Read("Action2"),passive2=Read("Passive2");
                ArchiveDetails Describe()
                {
                    var skills=new[]{text.Skill(Read("Action1"),"主动"),text.Skill(action2,"主动"),
                        text.Skill(Read("Passive1"),"被动"),text.Skill(passive2,"被动")};
                    string body=string.Join("\n\n",skills.Where(s=>s.Length!=0));
                    return new ArchiveDetails(new Dictionary<string,string>
                    {
                        ["Career"]=Field(row,"Career"),
                        ["Description"]=(job.IsSuccess&&Field(job.Value,"SanMax").Length!=0?"初始 SAN 上限　"+Field(job.Value,"SanMax")+"\n":"")+text.Plain(Read("Description")),
                        ["Story"]=Localized(row,"Background"),
                        ["Skills"]=body.Length==0?"技能资料暂不可用":body
                    });
                }
                var line=new ArchiveLine(row.Id.LocalId,name,name,title,null,null,Describe)
                    .WithAppearance(Art("Avatar",ResourceUse.ChoiceIcon),Art("Portrait",ResourceUse.ArchivePortrait));
                return (Line:line,TwoActions:!string.IsNullOrWhiteSpace(action2),TwoPassives:!string.IsNullOrWhiteSpace(passive2));
            }).ToArray();
        return Result<ArchiveQuery>.Success((query,filter,sort)=>
        {
            string key=query.Trim();
            var matches=rows.Where(r=>(filter==0 || (filter==1?r.TwoActions:r.TwoPassives)) &&
                (r.Line.Name.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0 ||
                 r.Line.Note.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0)).Select(r=>r.Line);
            if(sort!=0)matches=matches.OrderBy(r=>sort==1?r.Name:r.Note,StringComparer.CurrentCulture);
            return matches.ToArray();
        });
    }

    private static string Field(ContentSnapshot row,string name)=>row.Effective.TryGetValue(name,out var value)?value:"";
    private static string Localized(ContentSnapshot row,string field)
    {
        string locale=row.Locale.Replace('_','-').ToLowerInvariant();
        string key=locale.StartsWith("ja")||locale.StartsWith("jp")?"ja":locale.StartsWith("en")?"en":locale=="zh-tw"||locale=="zh-hk"||locale=="zh-mo"||locale.StartsWith("zh-hant")?"zh-Hant":"zh-Hans";
        foreach(var lang in (key=="zh-Hans"?new[]{key,"zh-Hant","en","ja"}:new[]{key,"zh-Hans","en","zh-Hant","ja"}).Distinct())
            if(row.Effective.TryGetValue(field+"_"+lang,out var text)&&!string.IsNullOrWhiteSpace(text))return text;
        return Field(row,field);
    }
}
