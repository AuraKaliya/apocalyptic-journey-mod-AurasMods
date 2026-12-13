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

internal sealed partial class OrdinaryStartPanel : IDisposable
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
        support=(IConfiguredStartSupport)setup;
        var overlay=views.RegisterView(new ViewDefinition("StartBlocked","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,new ViewRect(.13f,.12f,.87f,.88f)),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Back"),RenderFallback,Click);
        if(!overlay.IsSuccess)return Result<Unit>.Failure(overlay.Error);fallback=overlay.Value;
        var watch=support.RegisterPreparation("CustomStart",PrepareProfile,Blocked);
        if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);alerts=watch.Value;
        var observer=scopes.Observe(OnScope);
        if(!observer.IsSuccess)return Result<Unit>.Failure(observer.Error);scopeEvents=observer.Value;
        var detail=views.RegisterView(new ViewDefinition("CustomStart","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native,"Back"),Render,Click);
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);panel=detail.Value;
        var route=((IGuiSource)views).Gui.Register(new GuiEntry("OrdinaryStart","自定义开局",GuiArea.Settings,_=>LeaveTool(),true,order:10,group:"妙妙工具",settingsView:"CustomStart"),
            _=>Open(),_=>scopes.HasLocalPlayer);
        return route.IsSuccess?Ok():Result<Unit>.Failure(route.Error);
    }
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    private Result<Unit> Open()
    {
        var data=ReadWorkspace();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        workspace=data.Value;draft=ConfiguredStartFile.Copy(workspace.Draft);
        owner=scopes.LocalPlayer;role=search=notice="";editor=null;selectRole=false;page=0;afterDraft=overwrite=null;
        RefreshCatalog();saved=ConfiguredStartFile.Encode(draft);ReconnectDraft();
        return interruption==null?views.Refresh(panel):Ok();
    }
    private void Close()
    {
        owner=null;draft=null;afterDraft=overwrite=null;actions.Clear();
        if(panel!=null)views.Refresh(panel);
    }
    private StartLoadout DisplayLoadout(StartProfile model)=>role==""?model.Global:
        model.Roles.FirstOrDefault(r=>r.Role==role)??new StartLoadout{Role=role,CardsMode="inherit",RelicsMode="inherit"};
    private static void KeepLoadout(StartProfile model,StartLoadout load)
    {
        if(load!=model.Global&&!model.Roles.Contains(load))model.Roles.Add(load);
    }
    private void Back()
    {
        if(editor.HasValue){selectRole=false;Edit(null);return;}
        ProtectDraft(()=>{if(interruption!=null)HideFallback();else directory.ReturnFromTool();});
    }
    public void Dispose(){preferenceEvents?.Dispose();scopeEvents?.Dispose();alerts?.Dispose();registered?.Dispose();interruption=null;Close();}
    private static ViewComponent Text(string key,string label)=>new(key,ComponentKind.Text,label);
    private ViewComponent Button(string key,string title,Action work,bool enabled=true)
    {if(enabled)actions[key]=_=>work();return new ViewComponent(key,ComponentKind.Button,title,enabled:enabled);}
    private ViewComponent Input(string key,string title,string text,Action<string> work,ComponentKind kind=ComponentKind.Input)
    {actions[key]=work;return new ViewComponent(key,kind,text,accessibleName:title);}
    private static ViewComponent Row(string key,params ViewComponent[] children)=>new(key,ComponentKind.Row,children:children);
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if((draft==null&&interruption==null)||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer)||!actions.TryGetValue(action.Key,out var work))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人开局页面已经改变。");
        var view=interruption==null?panel:fallback;
        work(action.Value??"");return views.Refresh(view);
    }
    private string Title(StartSlot slot,string? id)
    {
        if(string.IsNullOrEmpty(id))return "沿用备战";
        if(id=="?")return "随机揭晓";
        var candidate=catalog[slot].FirstOrDefault(c=>c.Id==id);
        var fault=draft!.Reason(slot,id,"");
        if(candidate!=null&&fault=="")return candidate.Name;
        var item=draft.Label(slot,id);
        string source=item?.Source is {Length:>0}?item.Source:item?.Pack??"";
        string savedName=item?.Name is {Length:>0}?item.Name+" · ":"";
        return savedName+id+(source==""?"":" · "+source)+"（"+(catalogVerified?(fault==""?"当前不可用":fault):"待核实")+"）";
    }
    private static string SlotName(StartSlot slot)=>slot switch{StartSlot.Career=>"角色",StartSlot.Familiar=>"使魔",StartSlot.Deck=>"卡牌",_=>"遗物"};
    private void Edit(StartSlot? slot){editor=slot;replaceAt=-1;search="";page=0;notice="";}
    private OrdinaryStartValidation CheckDraft()=>catalogVerified?Validate(draft!,catalog):OrdinaryStartValidation.Empty;
    private ViewComponent Render(ViewContext ctx)
    {
        if(interruption!=null||draft==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        return RenderEditor();
    }
    private ViewComponent RenderEditor()
    {
        actions.Clear();
        if(afterDraft!=null||overwrite!=null)return Confirm();
        var model=draft!;validation=CheckDraft();
        string status=workspace.Pending?"旧方案待处理":workspace.Applied.Enabled?"生效版本 "+workspace.AppliedRevision:"未启用";
        var rows=new List<ViewComponent>{Text("Title","自定义开局 · "+status+(Dirty?" · 草稿有修改":""))};
        if(workspace.Pending)rows.Add(Text("Legacy","旧开局记录已保留。修正并应用，或停用方案后再准备。"));
        if(editor.HasValue)Editor(rows,model,editor.Value);
        else
        {
            rows.Add(Text("Range","配置范围"));
            rows.Add(Row("Scope",Button("Enable",model.Enabled?"☑ 应用时启用":"☐ 应用时启用",()=>model.Enabled=!model.Enabled),
                Button("Global",model.PerRole?"全局配置":"● 全局配置",()=>{model.PerRole=false;role="";}),
                Button("ByRole",model.PerRole?"● 按角色配置":"按角色配置",()=>{model.PerRole=true;role="";})));
            rows.Add(Text("Contents","开局内容"));
            rows.Add(Row("Characters",Button("Career","角色 · "+Title(StartSlot.Career,model.Career),()=>Edit(StartSlot.Career)),
                Button("Familiar","使魔 · "+Title(StartSlot.Familiar,model.Familiar),()=>Edit(StartSlot.Familiar))));
            if(model.PerRole)rows.Add(Button("Role","编辑对象 · "+(role==""?"全局默认":Title(StartSlot.Career,role)),()=>{selectRole=true;Edit(StartSlot.Career);}));
            var loadout=DisplayLoadout(model);
            bool equipment=tools.On(runtime,"StarterDeck");
            rows.Add(Row("Equipment",Button("Cards","卡牌 · "+Description(loadout,true),()=>Edit(StartSlot.Deck),equipment),
                Button("Relics","遗物 · "+Description(loadout,false),()=>Edit(StartSlot.Relics),equipment)));
            rows.Add(Button("Import","载入原 MOD 开局配置",()=>{
                var imported=ImportedStartChoices.Read(settings,runtime,role==""?model.Career:role,model.Familiar);
                if(!imported.IsSuccess){notice=imported.Error.Message;return;}
                string targetRole=role;
                ProtectDraft(()=>{LoadEquipment(targetRole==""?draft!.Global:draft!.Role(targetRole),imported.Value);RefreshCatalog();notice="已将原清单完整载入编辑区。";});
            },equipment));
            rows.Add(Input("PresetName","具名预设",name,s=>name=s.Trim()));
            rows.Add(Row("Presets",Button("Load","载入具名预设",()=>ProtectDraft(LoadNamed),name!=""),
                Button("Store","保存具名预设",StoreNamed,name!="")));
            rows.Add(Row("Applied",Button("Restore","载入生效方案",()=>ProtectDraft(()=>ReplaceDraft(workspace.Applied)),workspace.AppliedRevision>0),
                Button("Disable","停用方案",()=>WriteWorkspace(disable:true),workspace.Applied.Enabled||workspace.Pending)));
        }
        var detail=validation.Detail();
        var stale=catalogVerified?"":"候选目录暂不可读。可以保存草稿或预设，请重新核对后应用。";
        var banner=string.Join(" ",new[]{notice,detail,stale}.Where(text=>text!=""));
        if(banner!="")rows.Add(Text("Notice",banner));
        var footer=Row("Footer",Button("Back",editor.HasValue?"返回配置":interruption!=null?"返回备战":"返回妙妙工具",Back),
            Button("Refresh","重新核对",()=>{RefreshCatalog();notice=catalogVerified?"已刷新备战候选。":"";page=0;}),
            Button("Save","保存草稿",()=>WriteWorkspace()),Button("Apply","应用",()=>WriteWorkspace(apply:true)));
        return new ViewComponent("Window",ComponentKind.Column,children:new[]{new ViewComponent("Body",ComponentKind.Scroll,children:rows),footer});
    }
    private void LoadNamed()
    {
        var next=active.ReadPreset(name);
        if(next.IsSuccess){ReplaceDraft(next.Value);return;}
        if(next.Error.FieldPath!="systemFile.missing"){notice=next.Error.Message;return;}
        var old=presets.Load(name);
        if(!old.IsSuccess){notice=old.Error.Message;return;}
        var model=new StartProfile{Enabled=draft!.Enabled,Career=old.Value.Career??"",Familiar=old.Value.Familiar??""};
        LoadEquipment(model.Global,old.Value);ReplaceDraft(model);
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
    private int replaceAt=-1;
    private void Editor(List<ViewComponent> rows,StartProfile model,StartSlot slot)
    {
        bool multiple=slot is StartSlot.Deck or StartSlot.Relics,deck=slot==StartSlot.Deck;
        var load=DisplayLoadout(model);var items=load.Items(deck);
        if(multiple)
        {
            rows.Add(Text("Limits",deck?"最多 150 张，重复卡牌保留顺序。":"最多 150 件，不能重复。前 6 件装备，其余进入背包。"));
            rows.Add(Row("Tabs",Button("Deck","卡牌",()=>Edit(StartSlot.Deck)),Button("Relics","遗物",()=>Edit(StartSlot.Relics))));
            rows.Add(Text("SelectedSource",(role==""?"全局":Title(StartSlot.Career,role))+" · "+Description(load,deck)));
            var modes=new List<ViewComponent>();
            void Mode(string key,string title)=>modes.Add(Button("Mode."+key,title,()=>{KeepLoadout(model,load);replaceAt=-1;load.SetMode(deck,key);}));
            Mode("native","沿用备战");if(role!="")Mode("inherit","继承全局");Mode("empty","明确清空");Mode("replace","替换");
            rows.Add(new ViewComponent("Source",ComponentKind.Row,children:modes));
        }
        else
        {
            if(selectRole)
            {
                int index=0;
                foreach(var missing in model.Roles.Where(r=>!catalog[slot].Any(c=>c.Id==r.Role)))
                {
                    var entry=missing;
                    rows.Add(Row("Absent"+index,Button("EditAbsent"+index,Title(slot,entry.Role),()=>{role=entry.Role;selectRole=false;Edit(null);}),
                        Button("RemoveAbsent"+index++,"移除该角色配置",()=>{model.Roles.Remove(entry);if(role==entry.Role)role="";})));
                }
            }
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
            candidates.Add(Button("Pick."+id,candidate.Name,()=>AcceptSource(slot,id,()=>{
                if(multiple)
                {
                    KeepLoadout(model,load);load.SetMode(deck,"replace");
                    if(replaceAt>=0&&replaceAt<items.Count)items[replaceAt]=id;else items.Add(id);
                    replaceAt=-1;notice="";return;
                }
                if(selectRole)role=id;else if(slot==StartSlot.Career)model.Career=id;else model.Familiar=id;
                selectRole=false;Edit(null);
            }),!multiple||((items.Count<OrdinaryStartValidation.MaxItems||replaceAt>=0)&&
                (deck||!items.Contains(id)||replaceAt>=0&&items[replaceAt]==id))));
        }
        candidates.Add(Row("Pages",Button("Previous","上一页",()=>page--,page>0),Button("Next","下一页",()=>page++,(page+1)*PageSize<found.Length)));
        var left=new ViewComponent("Candidates",ComponentKind.Column,children:candidates);
        if(!multiple){rows.Add(left);return;}
        var held=new List<ViewComponent>{Text("HeldTitle","当前"+SlotName(slot)+" · "+(load.Mode(deck)=="replace"?items.Count.ToString():Description(load,deck)))};
        if(load.Mode(deck)=="replace")
            for(int index=0;index<items.Count;index++)
            {
                int at=index;
                held.Add(Row("Line"+index,Button("Replace"+index,(index+1)+" · "+Title(slot,items[index]),()=>{
                    replaceAt=replaceAt==at?-1:at;notice=replaceAt<0?"":"从候选中选择，替换第 "+(at+1)+" 项。";}),
                    Button("Remove"+index,"移除",()=>{items.RemoveAt(at);replaceAt=-1;})));
            }
        rows.Add(Row("Lists",left,new ViewComponent("Current",ComponentKind.Column,children:held)));
    }
}
