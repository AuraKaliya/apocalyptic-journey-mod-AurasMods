using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

internal sealed class WitchArchive:IDisposable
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
    private readonly IViewApi views;
    private readonly IChoiceApi choices;
    private readonly Dictionary<ResourceId,PublishedResourceRef> originalArt=new Dictionary<ResourceId,PublishedResourceRef>();
    private ScopeRef runtime;
    private ViewRegistration? panel;
    private IDisposable? contentChanged,originalChoice;
    private DefinitionId? selected;
    private bool open,background;
    private string info="";
    internal WitchArchive(ICoreSession session)
    {
        this.session=session;catalog=session.GetService<IContentApi>().Value;resources=session.GetService<IResourceApi>().Value;
        views=session.GetService<IViewApi>().Value;choices=session.GetService<IChoiceApi>().Value;
    }
    internal Result<Unit> Register(ScopeRef scope)
    {
        runtime=scope;
        foreach(var asset in WitchArchiveResources.All)
        {
            var add=resources.RegisterResource(asset);
            if(!add.IsSuccess)
            {
                if(asset.Kind==ResourceKind.Text)return Result<Unit>.Failure(add.Error);
                continue;
            }
            if(asset.Kind==ResourceKind.Image)
            {
                var id=new ResourceId(session.Provider,asset.LocalId);
                originalArt[id]=new PublishedResourceRef(id,asset.Version,asset.Sha256);
            }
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
        var window=views.RegisterView(new ViewDefinition("WitchArchive","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Overlay,
            new ViewRect(.14f,.08f,.86f,.9f)),capturesInput:true),Render,Select);
        if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);panel=window.Value;
        foreach(var surface in new[]{ViewSurface.Menu,ViewSurface.Codex})
        {
            var entry=views.RegisterView(new ViewDefinition("OpenWitchArchive"+surface,"1",ScopeKind.Runtime,
                new MountSpec(surface,new ViewRect(.025f,.43f,.185f,.495f))),ctx=>new ViewComponent("Open",ComponentKind.Button,Label(ctx.Scope,"Name")),(ctx,a)=>Open(ctx.Scope));
            if(!entry.IsSuccess)return Result<Unit>.Failure(entry.Error);
        }
        var subscription=catalog.Observe(Query(),_=>{if(open&&panel!=null)views.Refresh(panel);});
        if(!subscription.IsSuccess)return Result<Unit>.Failure(subscription.Error);contentChanged=subscription.Value;return Ok();
    }
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    private ContentQuery Query()=>new ContentQuery(runtime,ContentKind.Text,session.Provider);
    private static string Field(ContentSnapshot row,string name)=>row.Effective.TryGetValue(name,out var value)?value:"";
    private ContentSnapshot[] Current()
    {
        var all=catalog.ListContributions(Query());if(!all.IsSuccess){info=all.Error.Message;return Array.Empty<ContentSnapshot>();}
        return all.Value.Rows.Where(row=>Field(row,"Archive")=="WitchArchive").OrderBy(row=>int.TryParse(Field(row,"Order"),out var n)?n:int.MaxValue)
            .ThenBy(row=>row.Id.LocalId,StringComparer.Ordinal).ToArray();
    }
    private Result<Unit> Open(ScopeRef scope)
    {
        Close();if(choices.HasPendingInput)
        {
            var guard=choices.OpenReadOnly(scope);if(!guard.IsSuccess)return Result<Unit>.Failure(guard.Error);originalChoice=guard.Value;
        }
        open=true;background=false;var rows=Current();selected=rows.Length==0?(DefinitionId?)null:rows[0].Id;return views.Refresh(panel!);
    }
    private void Close(){open=false;selected=null;originalChoice?.Dispose();originalChoice=null;info="";}
    public void Dispose(){Close();contentChanged?.Dispose();}
    private string Label(ScopeRef scope,string key)
    {
        var row=catalog.ResolveContent(new DefinitionId(session.Provider,ContentKind.Text,"ArchiveLabels"),scope);
        return row.IsSuccess?Localized(row.Value,key):key;
    }
    private bool AvailableArt(string value)
    {
        if(!ResourceId.TryParse(value,out var id)||!originalArt.TryGetValue(id,out var expected))return false;
        var now=resources.ResolveResource(id,runtime);return now.IsSuccess&&now.Value.Identity.Equals(expected);
    }
    private static string Localized(ContentSnapshot row,string field)
    {
        string locale=row.Locale.Replace('_','-').ToLowerInvariant();
        string key=locale.StartsWith("ja")||locale.StartsWith("jp")?"ja":locale.StartsWith("en")?"en":locale=="zh-tw"||locale=="zh-hk"||locale=="zh-mo"||locale.StartsWith("zh-hant")?"zh-Hant":"zh-Hans";
        foreach(var lang in (key=="zh-Hans"?new[]{key,"zh-Hant","en","ja"}:new[]{key,"zh-Hans","en","zh-Hant","ja"}).Distinct())
            if(row.Effective.TryGetValue(field+"_"+lang,out var text)&&!string.IsNullOrWhiteSpace(text))return text;
        return Field(row,field);
    }
    private Result<Unit> Select(ViewContext ctx,ViewAction action)
    {
        if(!open||!ctx.Scope.Equals(runtime))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原档案窗口已关闭。");
        if(action.Key=="close")Close();
        else if(action.Key=="basic"||action.Key=="background")background=action.Key=="background";
        else if(action.Key.StartsWith("pick.",StringComparison.Ordinal))
        {var item=Current().FirstOrDefault(row=>row.Id.LocalId==action.Key.Substring(5));if(item!=null)selected=item.Id;}
        return views.Refresh(panel!);
    }
    private ViewComponent Render(ViewContext ctx)
    {
        if(!open||!ctx.Scope.Equals(runtime))return new ViewComponent("Hidden",ComponentKind.Hidden);
        var rows=Current();var current=rows.FirstOrDefault(e=>selected.HasValue&&e.Id.Equals(selected.Value));
        var items=new List<ViewComponent>{new ViewComponent("title",ComponentKind.Text,Label(ctx.Scope,"Name"))};
        if(rows.Length!=0)items.Add(new ViewComponent("index",ComponentKind.Row,children:rows.Select(row=>
        {
            var tile=new List<ViewComponent>();string avatar=Field(row,"Avatar");
            if(AvailableArt(avatar))
                tile.Add(new ViewComponent("avatar."+row.Id.LocalId,ComponentKind.Image,Localized(row,"Name"),resource:avatar));
            tile.Add(new ViewComponent("pick."+row.Id.LocalId,ComponentKind.Button,Localized(row,"Name")));
            return new ViewComponent("entry."+row.Id.LocalId,ComponentKind.Column,children:tile);
        })));
        if(current!=null)
        {
            string name=Localized(current,"Name"),title=Localized(current,"Title");
            var job=catalog.ResolveNative(ContentKind.Career,Field(current,"Career"),runtime,current.Locale);
            if(job.IsSuccess){if(!string.IsNullOrWhiteSpace(job.Value.Name))name=job.Value.Name;string nativeTitle=job.Value.Localize("Title");if(nativeTitle.Length>0)title=nativeTitle;}
            items.Add(new ViewComponent("identity",ComponentKind.Text,name+"　"+title));
            string portrait=Field(current,"Portrait");
            if(AvailableArt(portrait))
                items.Add(new ViewComponent("portrait",ComponentKind.Image,name,resource:portrait));
            items.Add(new ViewComponent("sections",ComponentKind.Row,children:new[]{new ViewComponent("basic",ComponentKind.Button,Label(ctx.Scope,"Basic")),
                new ViewComponent("background",ComponentKind.Button,Label(ctx.Scope,"BackgroundTab"))}));
            items.Add(new ViewComponent("body",ComponentKind.Text,Localized(current,background?"Background":"Description")));
        }
        else items.Add(new ViewComponent("missing",ComponentKind.Text,info.Length>0?info:Label(ctx.Scope,"Empty")));
        items.Add(new ViewComponent("close",ComponentKind.Button,Label(ctx.Scope,"Close")));return new ViewComponent("scroll",ComponentKind.Scroll,children:items);
    }
}
