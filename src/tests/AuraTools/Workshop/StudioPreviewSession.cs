using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Settings;
using Aura.Core.Simulation;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Core.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

// Shared by the isolated test and the Unity Editor. Only the workshop panel is registered.
// No game boundary, profile, native catalog, warehouse, networking or file picker is installed.
internal sealed class StudioPreviewSession : ICoreSession, IDisposable
{
    private readonly ScopeCatalog scopes;
    private readonly SessionAccess access;
    private readonly SessionAccess templates;

    internal static SessionAccess RegisterTemplates(ScopeCatalog scopes,ContentCatalog content,WorkKind kind=WorkKind.Card)
    {
        DirectoryInfo? repo=new DirectoryInfo(Directory.GetCurrentDirectory());
        while(repo!=null&&!File.Exists(Path.Combine(repo.FullName,"AuraMods.sln")))repo=repo.Parent;
        if(repo==null)throw new InvalidDataException("Missing workshop fixture repository.");
        string root=Path.Combine(repo.FullName,"src","resource","Terrias");
        var files=Directory.EnumerateFiles(Path.Combine(root,"Resources","Workshop"),"*.json").ToDictionary(
            f=>"Resources/Workshop/"+Path.GetFileName(f),
            f=>new PublishedFile(f,"resource",new FileInfo(f).Length,AtomicFileStore.Digest(File.ReadAllBytes(f))));
        if(content.PackageRoot("Terrias")==null)content.AddPackage("Terrias",new Version(1,0,0),root,files);
        var holder=new SessionAccess(scopes,"Terrias","Workshop.Examples",_=>{});
        var api=content.BindResources(holder);
        foreach(var pair in files.Where(p=>Path.GetFileName(p.Key).StartsWith(kind==WorkKind.Card?"Card.":"Emoji.",StringComparison.Ordinal)))
            Take(api.RegisterResource(WorkshopExamples.Describe(
            Path.GetFileNameWithoutExtension(pair.Key),kind,new Version(1,0,0),pair.Value.Digest)));
        return holder;
    }
    private readonly ViewHost views;
    private readonly ContentCatalog content;
    private readonly ChoiceRouter choices;
    private readonly SettingsService settings;
    private readonly SimulationService simulation;
    private readonly WorkshopService workshop;
    private readonly object[] services;
    private readonly IDisposable panel;
    private readonly ViewHost.View overlay;
    private ViewHost.Instance? bound;
    public ProviderId Provider=>access.Provider;
    public ModuleId Module=>access.Module;
    public Result<ScopeRef> GetScope(ScopeKind kind,ScopeRef? parent,OwnerRef owner)=>access.Resolve(kind,parent,owner);
    public Result<T> GetService<T>() where T:class=>services.OfType<T>().FirstOrDefault() is {} service ?
        Result<T>.Success(service):Result<T>.Failure(CoreErrorCode.SourceUnavailable,"预览中没有此服务。");

    private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);

    public StudioPreviewSession(Assembly runtime,string root,string sample)
        :this(runtime,root,sample,null) { }

    public StudioPreviewSession(Assembly runtime,string root,string sample,Func<string,Tuple<int,int,byte[]>>? loadImage)
    {
        // The caller owns this one fresh private directory for the lifetime of a single preview.
        if(!Path.IsPathFullyQualified(root)||Directory.Exists(root))throw new ArgumentException("Expected a fresh preview workspace.");
        Directory.CreateDirectory(root);
        void Log(string _) { }
        scopes=new ScopeCatalog("studio-preview",1,Log);
        access=new SessionAccess(scopes,"AuraTools","Runtime",Log);
        views=new ViewHost(scopes,Log);
        choices=new ChoiceRouter(scopes,Log);
        var operations=new OperationCoordinator(root,Log);
        var files=new SystemFileStore(root,operations,Log);
        settings=new SettingsService(scopes,operations,files,Log);
        content=new ContentCatalog(root,Log);
        // A fixture supplies visible data only. AttachNative would also register the game's native battle observers.
        simulation=new SimulationService(scopes,sample=="CardStudioSnapshot"?new StudioBattleExample():null);
        if(sample=="CardStudioSnapshot")
        {
            var adventure=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"example");
            scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"preview");
        }
        workshop=new WorkshopService(root,scopes,content,files,operations,simulation,Log);
        if(sample is "CardStudioStatuses" or "CardStudioReplacement" or "CardStudioScene" or "CardStudioPracticeStatuses" or "CardStudioStatusPaging" or "CardStudioRebind")
        {
            var table=new Aura.Tests.ContentTableFixture();
            string[] names={"灼烧","余烬","寒意","易伤","破甲","守护","虚弱","回响"};
            string[] descriptions={"回合结束时受到等同层数的伤害。","下一次攻击额外造成 2 点伤害。","行动开始时减少 1 层。","下一次受到的伤害增加。","失去 2 点护盾。","抵挡下一次攻击。","下一次攻击伤害降低。","重复上一个效果。"};
            for(int i=0;i<names.Length;i++)table.AdditionalRows.Add(new NativeDefinition(ContentKind.Buff,"sampleBuff"+i,ContentSource.Game,"Game",
                Aura.Tests.ContentTableFixture.Fields("Id","sampleBuff"+i,"Name",names[i],"Description",descriptions[i])));
            if(sample is "CardStudioStatusPaging" or "CardStudioRebind")
                for(int i=0;i<101;i++)
                    table.AdditionalRows.Add(new NativeDefinition(ContentKind.Buff,"sampleBuffPage"+i,ContentSource.Game,"Game",
                        Aura.Tests.ContentTableFixture.Fields("Id","sampleBuffPage"+i,"Name","测试状态"+i.ToString("D3"),"Alias","试验匹配","Description","批量状态")));
            content.AttachNative(table);
            workshop.AttachStatusSource(id=>id.StartsWith("sampleBuff",StringComparison.Ordinal)?new string('b',64):null);
        }
        else if(sample=="CardStudioTemplates")
        {
            var table=new Aura.Tests.ContentTableFixture();
            table.AdditionalRows.Add(new NativeDefinition(ContentKind.Buff,"buff_burn",ContentSource.Game,"Game",
                Aura.Tests.ContentTableFixture.Fields("Id","buff_burn","Name","灼烧")));
            content.AttachNative(table);
            workshop.AttachStatusSource(id=>id=="buff_burn"?new string('b',64):null);
        }
        var api=workshop.Bind(access);
        var media=new StudioPreviewMedia(loadImage);
        content.AddPackage("AuraTools",new Version(1,0,0),root,new Dictionary<string,PublishedFile>());
        templates=RegisterTemplates(scopes,content);
        workshop.RecoverProfile();
        var collection=new StudioCollectionExamples(api,media,content);
        services=new object[]{collection,access,views.Bind(access),content.Bind(access),choices.Bind(access),media,
            settings.Bind(access),operations.Bind(access),simulation.Bind(access),api};
        const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
        var type=runtime.GetType("AuraTools.Presentation.WorkshopPanel",true)!;
        panel=(IDisposable)Activator.CreateInstance(type,flags,null,new object[]{this},null)!;
        try
        {
            Take((Result<Unit>)type.GetMethod("Register",flags)!.Invoke(panel,null)!);
            overlay=views.Visible(ViewSurface.Overlay).Single(v=>v.Id.LocalId=="Workshop");
            bool example=StudioCollectionExamples.Matches(sample);
            if(sample=="CardStudioCompact")views.DetailCapacity(3,12,true);
            if(example)
            {
                if(sample=="CardStudioLibraryCompact")views.DetailCapacity(3,12,true);
                collection.Seed(sample);
                if(sample is "CardStudioDamage" or "CardStudioEditorDamage")
                {
                    var id=Take(api.OpenDraft(WorkKind.Card,"sample2")).Resource;
                    var file=new Aura.Core.Api.State.SystemFileId(sample=="CardStudioDamage"?WorkshopFiles.Draft:WorkshopFiles.Editor,id.LocalId,access.LocalPlayer);
                    string path=Path.Combine(root,SystemFileStore.Relative("Core.Workshop",file));
                    if(!File.Exists(path))throw new InvalidDataException("Missing isolated example");
                    File.WriteAllText(path,"{");
                }
            }
            else if(sample!="CardStudioWelcome")StudioCanvasChecks.Seed(api,sample,media);
            Enter();
            if(example)collection.Select(this,sample);
            else if(sample!="CardStudioWelcome")StudioCanvasChecks.Select(this,sample);
        }
        catch(Exception error){Dispose();throw new InvalidDataException(sample+" / "+error.Message,error);}
    }

    internal void ChangeStatusSource()=>workshop.AttachStatusSource(id=>new string('c',64));

    public void Enter()
    {
        var route=views.Gui.Routes(GuiArea.Settings).Single(r=>r.Key=="AuraTools/Workshop");
        Take(views.Gui.Invoke(route));
        bound=Take(views.Mount(overlay,scopes.Root));
    }

    internal ViewHost.Instance Current=>bound??throw new ObjectDisposedException(nameof(StudioPreviewSession));
    public object? Diagram()=>Current.Components.TryGetValue("Diagram",out var part)?part.Diagram:null;
    public object Pixels(string key)=>Current.Components[key].Pixels!;
    public bool Visible()=>Current.Root.Kind!=ComponentKind.Hidden;
    public string Snapshot()=>CardStudioChecks.Serialize(Current.Root,false);
    public string Geometry()=>Newtonsoft.Json.JsonConvert.SerializeObject(Diagram());

    // Rendering probe only. This is intentionally much larger than the gallery examples and never
    // installed as a work or a template. One collapsed group publishes 630 individually editable rows.
    public static ViewDiagram DenseDiagram(double scale)
    {
        const int count=630;
        var ports=Enumerable.Range(0,count).Select(i=>new DiagramPort("n"+i+"/value","数值",false,"#5FCBE8","Number",i));
        var fields=Enumerable.Range(0,count).Select(i=>new DiagramField("n"+i+"/value",i,"伤害值","6","number",port:"n"+i+"/value"));
        var node=new DiagramNode("group:large","多参数组合","",92,48,320,80+36*count,true,ports,
            style:"group",icon:"Layers",fields:fields,folded:true,group:"large");
        return new ViewDiagram(new[]{node},Array.Empty<DiagramLink>(),0,0,scale);
    }

    // Keep actions that need a live host or access to external files out of the editor.
    public static bool Available(string key)=>key is not ("ConfirmCraft" or "ExportPng" or "BrowseImports");

    public void Send(string key,string? value=null,object? gesture=null)
    {
        if(!Available(key))throw new InvalidOperationException("Unsupported preview command "+key);
        var result=views.Input(Current,key,value,(DiagramGesture?)gesture);
        if(!result.IsSuccess)throw new InvalidOperationException(key+" / "+result.Error.Message+" / "+string.Join(" ",Current.Components.Values.Where(c=>c.Key is "StudioMessage" or "Hint/CandidateCount" or "Hint/NoMatching" or "Head/Trial" or "PracticeName").Select(c=>c.Text)));
        bound=Take(views.Mount(overlay,scopes.Root));
    }

    public bool Submit(object gesture)
    {
        // A rejected gesture (for example, copying an empty selection) must not replace the clipboard.
        var result=views.Input(Current,"Diagram",diagram:(DiagramGesture)gesture);
        bound=Take(views.Mount(overlay,scopes.Root));
        return result.IsSuccess;
    }

    // Json.NET has no setting for the readonly DiagramPoint struct. Rehydrate bends explicitly.
    // The batch capture goes through the exported file, while live input uses the bound ViewDiagram.
    public static ViewDiagram ReadDiagram(string json)
    {
        var source=JObject.Parse(json)["Items"]!.Single(part=>(string?)part["Key"]=="Diagram")["Diagram"]!;
        var links=source["Links"]!.Select(w=>new DiagramLink((string)w["From"]!,(string)w["Output"]!,(string)w["To"]!,(string)w["Input"]!,
            w["Points"]!.Select(p=>new DiagramPoint((double)p["X"]!,(double)p["Y"]!)),(bool)w["Highlighted"]!,(bool)w["Muted"]!));
        var graph=new ViewDiagram(source["Nodes"]!.ToObject<DiagramNode[]>()!,links,(double)source["OriginX"]!,
            (double)source["OriginY"]!,(double)source["Scale"]!,(string)source["ClipboardPrefix"]!,
            source["Catalog"]!.ToObject<DiagramNodeType[]>()!,source["Frames"]!.ToObject<DiagramFrame[]>()!,
            source["Legend"]!.ToObject<DiagramPort[]>()!);
        if(!JToken.DeepEquals(source,JToken.FromObject(graph)))throw new InvalidDataException("Blueprint export lost fields, ports or layout.");
        return graph;
    }

    public void Dispose()
    {
        bound=null;
        panel.Dispose();
        templates.Close();
        access.Close();
        views.Close();
        choices.Close();
        workshop.Close();
        settings.Close();
        simulation.Close();
        content.Close();
        scopes.Close(scopes.Root);
    }
}
