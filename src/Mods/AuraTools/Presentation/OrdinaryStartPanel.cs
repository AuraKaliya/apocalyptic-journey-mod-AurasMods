using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal sealed class OrdinaryStartPanel : IDisposable
{
    private const int PageSize=8;
    private readonly IConfiguredStartApi setup;
    private readonly IViewApi views;
    private readonly IScopeLifecycle scopes;
    private readonly ISettingsApi settings;
    private readonly ToolPreferences tools;
    private readonly ConfiguredStartFile active;
    private readonly OrdinaryStartPresets presets;
    private readonly ScopeRef runtime;
    private readonly IGuiSettingsDirectory directory;
    private readonly Dictionary<string,Action<string>> actions=new(StringComparer.Ordinal);
    private ViewRegistration panel=null!;
    private IDisposable? registered;
    private StartProfile? draft;
    private OwnerRef? owner;
    private IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> catalog=null!;
    private StartSlot? editor;
    private int page;
    private string role="",search="",notice="",name="默认";
    private OrdinaryStartValidation validation=OrdinaryStartValidation.Empty;
    private bool catalogVerified;
    internal OrdinaryStartPanel(ICoreSession session,ToolPreferences tools)
    {
        this.tools=tools;setup=(IConfiguredStartApi)session.GetService<IOrdinaryStartApi>().Value;
        scopes=session.GetService<IScopeLifecycle>().Value;views=session.GetService<IViewApi>().Value;
        settings=session.GetService<ISettingsApi>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        directory=(IGuiSettingsDirectory)((IGuiSource)views).Gui;
        active=new ConfiguredStartFile(session);presets=new OrdinaryStartPresets(session);
    }
    internal Result<Unit> Register()
    {
        var source=setup.RegisterProfile("CustomStart",ReadOwnProfile);
        if(!source.IsSuccess)return Result<Unit>.Failure(source.Error);registered=source.Value;
        var detail=views.RegisterView(new ViewDefinition("CustomStart","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native,"Back"),Render,Click);
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);panel=detail.Value;
        var route=((IGuiSource)views).Gui.Register(new GuiEntry("OrdinaryStart","自定义开局",GuiArea.Settings,_=>Close(),true,order:10,group:"妙妙工具",settingsView:"CustomStart"),
            _=>Open(),_=>scopes.HasLocalPlayer);
        return route.IsSuccess?Ok():Result<Unit>.Failure(route.Error);
    }
    private Result<ConfiguredOpening?> ReadOwnProfile()
    {
        var data=active.Read();if(!data.IsSuccess)return Result<ConfiguredOpening?>.Failure(data.Error);
        var model=data.Value;if(!model.Enabled)return Result<ConfiguredOpening?>.Success(null);
        bool equipment=tools.On(runtime,"StarterDeck"),random=tools.On(runtime,"RandomRole");
        string? career=model.Career==""||model.Career=="?"&&!random?null:model.Career;
        return Result<ConfiguredOpening?>.Success(new ConfiguredOpening(model.Revision,career,r=>model.Resolve(r,equipment,random)));
    }
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    private Result<Unit> Open()
    {
        var data=active.Read();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        var choices=setup.ReadCatalog();
        if(!choices.IsSuccess){catalogVerified=false;notice="";return Result<Unit>.Failure(choices.Error);}
        draft=data.Value;catalog=choices.Value;catalogVerified=true;owner=scopes.LocalPlayer;role=search=notice="";editor=null;selectRole=false;page=0;
        validation=CheckDraft();
        return views.Refresh(panel);
    }
    private void Close(){owner=null;draft=null;actions.Clear();if(panel!=null)views.Refresh(panel);}
    public void Dispose(){registered?.Dispose();Close();}
    private static ViewComponent Text(string key,string label)=>new(key,ComponentKind.Text,label);
    private ViewComponent Button(string key,string title,Action work,bool enabled=true)
    {if(enabled)actions[key]=_=>work();return new ViewComponent(key,ComponentKind.Button,title,enabled:enabled);}
    private ViewComponent Input(string key,string title,string text,Action<string> work,ComponentKind kind=ComponentKind.Input)
    {actions[key]=work;return new ViewComponent(key,kind,text,accessibleName:title);}
    private static ViewComponent Row(string key,params ViewComponent[] children)=>new(key,ComponentKind.Row,children:children);
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if(draft==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer)||!actions.TryGetValue(action.Key,out var work))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人开局页面已经改变。");
        work(action.Value??"");return views.Refresh(panel);
    }
    private string Title(StartSlot slot,string? id)=>string.IsNullOrEmpty(id)?"沿用备战":id=="?"?"随机揭晓":
        catalog[slot].FirstOrDefault(c=>c.Id==id)?.Name??id!+"（无效）";
    private static string SlotName(StartSlot slot)=>slot switch{StartSlot.Career=>"角色",StartSlot.Familiar=>"使魔",StartSlot.Deck=>"卡牌",_=>"遗物"};
    private void Edit(StartSlot? slot){editor=slot;search="";page=0;notice="";}
    private OrdinaryStartValidation CheckDraft()=>OrdinaryStartValidation.Check(draft!,catalog,tools.On(runtime,"StarterDeck"),tools.On(runtime,"RandomRole"));
    private void Save()
    {
        // Departure re-checks on the host, but the panel checks the candidates it actually read so problems surface before saving.
        var choices=setup.ReadCatalog();
        catalogVerified=choices.IsSuccess;
        if(choices.IsSuccess)catalog=choices.Value;
        validation=CheckDraft();
        var result=active.Save(runtime,draft!);
        // Render appends validation.Detail() and the unverified note, so the list stays current while the player keeps editing.
        notice=result.IsSuccess?(catalogVerified?(validation.Blocked?"已保存草稿；请先修正下列不能启程的项目。":
            validation.HasAdvisory?"已保存；有部分配置当前不会使用。":"已保存，新开世界推演时生效。"):
            "已保存草稿；候选目录读取失败，本次未能验证，不能确认可启程，请重新打开核对。"):result.Error.Message;
    }
    private ViewComponent Render(ViewContext ctx)
    {
        actions.Clear();
        if(draft==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))return new ViewComponent("Hidden",ComponentKind.Hidden);
        var model=draft;validation=CheckDraft();var rows=new List<ViewComponent>{Text("Title","自定义开局")};
        if(editor.HasValue)Editor(rows,model,editor.Value);
        else
        {
            rows.Add(Text("Range","配置范围"));
            rows.Add(Row("Scope",Button("Enable",model.Enabled?"☑ 已启用":"☐ 启用开局方案",()=>model.Enabled=!model.Enabled),
                Button("Global",model.PerRole?"全局配置":"● 全局配置",()=>{model.PerRole=false;role="";}),
                Button("ByRole",model.PerRole?"● 按角色配置":"按角色配置",()=>{model.PerRole=true;role="";})));
            rows.Add(Text("Contents","开局内容"));
            rows.Add(Row("Characters",Button("Career","角色 · "+Title(StartSlot.Career,model.Career),()=>Edit(StartSlot.Career)),
                Button("Familiar","使魔 · "+Title(StartSlot.Familiar,model.Familiar),()=>Edit(StartSlot.Familiar))));
            if(model.PerRole)rows.Add(Button("Role","编辑对象 · "+(role==""?"全局默认":Title(StartSlot.Career,role)),()=>{selectRole=true;Edit(StartSlot.Career);}));
            var loadout=role==""?model.Global:model.Role(role);
            bool equipment=tools.On(runtime,"StarterDeck");
            rows.Add(Row("Equipment",Button("Cards","卡牌 · "+Description(loadout,true),()=>Edit(StartSlot.Deck),equipment),
                Button("Relics","遗物 · "+Description(loadout,false),()=>Edit(StartSlot.Relics),equipment)));
            rows.Add(Button("Import","载入原 MOD 开局配置",()=>{
                var imported=ImportedStartChoices.Read(settings,runtime,catalog,role==""?model.Career:role,model.Familiar);
                if(imported.IsSuccess){LoadEquipment(loadout,imported.Value);notice="已载入草稿。";validation=CheckDraft();}else notice=imported.Error.Message;
            },equipment));
            rows.Add(Input("PresetName","具名预设",name,s=>name=s.Trim()));
            rows.Add(Row("Presets",Button("Load","载入具名预设",LoadNamed,name!=""),Button("Store","保存具名预设",()=>{
                var saved=active.Save(runtime,model,name);notice=saved.IsSuccess?"已保存整份开局方案。":saved.Error.Message;},name!="")));
        }
        var detail=validation.Detail();
        var stale=catalogVerified?"":"候选目录未刷新，清单可能过期。";
        var banner=string.Join(" ",new[]{notice,detail,stale}.Where(text=>text!=""));
        if(banner!="")rows.Add(Text("Notice",banner));
        var footer=Row("Footer",Button("Back",editor.HasValue?"返回配置":"返回妙妙工具",()=>{if(editor.HasValue){selectRole=false;Edit(null);}else directory.ReturnFromTool();}),
            Button("Save","保存开局方案",Save));
        return new ViewComponent("Window",ComponentKind.Column,children:new[]{new ViewComponent("Body",ComponentKind.Scroll,children:rows),footer});
    }
    private void LoadNamed()
    {
        var next=active.Read(name);
        var previous=draft!;
        if(next.IsSuccess)draft=next.Value;
        else
        {
            if(next.Error.FieldPath!="systemFile.missing"){notice=next.Error.Message;return;}
            var old=presets.Load(name);
            if(!old.IsSuccess){notice=old.Error.Message;return;}
            draft=new StartProfile{Enabled=previous.Enabled,Career=old.Value.Career??"",Familiar=old.Value.Familiar??""};
            LoadEquipment(draft.Global,old.Value);
        }
        draft.Revision=previous.Revision;role="";notice="已载入草稿，保存后生效。";validation=CheckDraft();
    }
    private static void LoadEquipment(StartLoadout target,OrdinaryStartChoice source)
    {
        target.Cards=source.Deck?.ToList()??new();target.CardsMode=source.Deck==null?"native":target.Cards.Count==0?"empty":"replace";
        target.Relics=source.Relics?.ToList()??new();target.RelicsMode=source.Relics==null?"native":target.Relics.Count==0?"empty":"replace";
    }
    private string Description(StartLoadout source,bool deck)
    {
        var text=source.Mode(deck) switch
        {"inherit"=>"继承全局","native"=>"沿用备战","empty"=>"明确清空",_=>"替换 "+source.Items(deck).Count+" 项"};
        return validation.HasBlocking(deck?StartSlot.Deck:StartSlot.Relics,role==""?null:role)?text+"（需修正）":text;
    }
    private bool selectRole;
    private void Editor(List<ViewComponent> rows,StartProfile model,StartSlot slot)
    {
        bool multiple=slot is StartSlot.Deck or StartSlot.Relics,deck=slot==StartSlot.Deck;
        var load=role==""?model.Global:model.Role(role);var items=load.Items(deck);
        if(multiple)
        {
            rows.Add(Row("Tabs",Button("Deck","卡牌",()=>Edit(StartSlot.Deck)),Button("Relics","遗物",()=>Edit(StartSlot.Relics))));
            rows.Add(Text("SelectedSource",(role==""?"全局":Title(StartSlot.Career,role))+" · "+Description(load,deck)));
            var modes=new List<ViewComponent>();
            void Mode(string key,string title)=>modes.Add(Button("Mode."+key,title,()=>load.SetMode(deck,key)));
            Mode("native","沿用备战");if(role!="")Mode("inherit","继承全局");Mode("empty","明确清空");Mode("replace","替换");
            rows.Add(new ViewComponent("Source",ComponentKind.Row,children:modes));
        }
        else
        {
            rows.Add(Text("PickTitle",selectRole?"按角色编辑":SlotName(slot)));
            void Pick(string id){if(selectRole)role=id;else if(slot==StartSlot.Career)model.Career=id;else model.Familiar=id;selectRole=false;Edit(null);}
            rows.Add(Row("Defaults",Button("Native",selectRole?"全局默认":"沿用备战",()=>Pick("")),
                Button("Random","随机揭晓",()=>Pick("?"),!selectRole&&(slot!=StartSlot.Career||tools.On(runtime,"RandomRole")))));
        }
        rows.Add(Input("Search","搜索名称或 ID",search,s=>{search=s;page=0;},ComponentKind.Search));
        var found=catalog[slot].Where(c=>c.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0||c.Id.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        var candidates=new List<ViewComponent>{Text("CandidatesTitle","候选"+SlotName(slot)+" · "+found.Length)};
        foreach(var candidate in found.Skip(page*PageSize).Take(PageSize))
        {
            string id=candidate.Id;
            candidates.Add(Button("Pick."+id,candidate.Name,()=>{
                if(multiple){load.SetMode(deck,"replace");items.Add(id);return;}
                if(selectRole)role=id;else if(slot==StartSlot.Career)model.Career=id;else model.Familiar=id;
                selectRole=false;Edit(null);
            },!multiple||items.Count<150));
        }
        candidates.Add(Row("Pages",Button("Previous","上一页",()=>page--,page>0),Button("Next","下一页",()=>page++,(page+1)*PageSize<found.Length)));
        var left=new ViewComponent("Candidates",ComponentKind.Column,children:candidates);
        if(!multiple){rows.Add(left);return;}
        var held=new List<ViewComponent>{Text("HeldTitle","当前"+SlotName(slot)+" · "+(load.Mode(deck)=="replace"?items.Count.ToString():Description(load,deck)))};
        if(load.Mode(deck)=="replace")
            foreach(var group in items.GroupBy(id=>id))
            {
                string id=group.Key;
                held.Add(Button("Remove."+id,Title(slot,id)+" ×"+group.Count()+"　−",()=>items.Remove(id)));
            }
        rows.Add(Row("Lists",left,new ViewComponent("Current",ComponentKind.Column,children:held)));
    }
}
