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
    private long searchSession;
    private string role="",search="",notice="",name="默认";
    private OrdinaryStartValidation validation=OrdinaryStartValidation.Empty;
    private bool catalogVerified;
    internal OrdinaryStartPanel(ICoreSession session,ToolPreferences tools)
    {
        this.tools=tools;setup=(IConfiguredStartApi)session.GetService<IOrdinaryStartApi>().Value;
        scopes=session.GetService<IScopeLifecycle>().Value;views=session.GetService<IViewApi>().Value;
        settings=session.GetService<ISettingsApi>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        directory=(IGuiSettingsDirectory)((IGuiSource)views).Gui;
        active=new ConfiguredStartFile(session);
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
        var data=active.Load();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        workspace=data.Value;draft=ConfiguredStartFile.Copy(workspace.Draft);
        owner=scopes.LocalPlayer;role=search=notice="";editor=null;selectRole=false;page=0;searchSession++;afterDraft=overwrite=null;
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
    private ViewComponent Bind(ViewComponent control,Action work)
    {if(control.Enabled)actions[control.Key]=_=>work();return control;}
    private ViewComponent ActionBtn(string key,string title,Action work,bool enabled=true)=>
        Bind(GuiControls.Action(key,title,enabled),work);
    private ViewComponent PrimaryBtn(string key,string title,Action work,bool enabled=true)=>
        Bind(GuiControls.Primary(key,title,enabled),work);
    private ViewComponent DangerBtn(string key,string title,Action work,bool enabled=true)=>
        Bind(GuiControls.Danger(key,title,enabled),work);
    private ViewComponent ChoiceBtn(string key,string title,bool selected,Action work,bool enabled=true)=>
        Bind(GuiControls.Choice(key,title,selected,enabled),work);
    private ViewComponent CheckBoxBtn(string key,string title,bool selected,Action work,bool enabled=true)=>
        Bind(GuiControls.CheckBox(key,title,selected,enabled),work);
    private ViewComponent SearchBox(string key,string query,string prompt,Action<string> work)
    {actions[key]=work;return GuiControls.Search(key,query,prompt,searchSession);}
    private ViewComponent Input(string key,string title,string text,Action<string> work,ComponentKind kind=ComponentKind.Input)
    {actions[key]=work;return new ViewComponent(key,kind,text,accessibleName:title);}
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if((draft==null&&interruption==null)||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer)||!actions.TryGetValue(action.Key,out var work))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人开局页面已经改变。");
        var view=interruption==null?panel:fallback;
        work(action.Value??"");return views.Refresh(view);
    }
    private static Aura.Core.Api.Content.ContentKind SlotContentKind(StartSlot slot)=>slot switch
    {
        StartSlot.Career=>Aura.Core.Api.Content.ContentKind.Career,
        StartSlot.Familiar=>Aura.Core.Api.Content.ContentKind.Partner,
        StartSlot.Deck=>Aura.Core.Api.Content.ContentKind.Card,
        _=>Aura.Core.Api.Content.ContentKind.Relic
    };
    private OpeningCandidate? FindCandidate(StartSlot slot,string? id)=>
        string.IsNullOrEmpty(id)||catalog==null?null:catalog[slot].FirstOrDefault(c=>c.Id==id);
    private string DisplayName(StartSlot slot,string? id)
    {
        if(string.IsNullOrEmpty(id))return "沿用备战";
        if(id==OrdinaryStartChoice.Random)return "随机揭晓";
        var candidate=FindCandidate(slot,id);
        if(candidate!=null&&!string.IsNullOrWhiteSpace(candidate.Name)&&candidate.Name!=id)return candidate.Name;
        var item=draft?.Label(slot,id)??workspace.Applied.Label(slot,id);
        if(item!=null&&!string.IsNullOrWhiteSpace(item.Name)&&item.Name!=id)return item.Name;
        return "未知"+SlotName(slot);
    }
    private bool IsItemInvalid(StartSlot slot,string id)
    {
        if(string.IsNullOrEmpty(id))return true;
        if(!catalogVerified)return false;
        return FindCandidate(slot,id)==null||draft!.Reason(slot,id,"")!="";
    }
    private bool IsItemRemovable(StartSlot slot,string id)
    {
        if(string.IsNullOrEmpty(id))return true;
        if(!catalogVerified)return false;
        if(FindCandidate(slot,id)==null)return true;
        string fault=draft!.Reason(slot,id,"");
        return fault!=""&&!fault.StartsWith("来源已从",StringComparison.Ordinal);
    }
    private string Title(StartSlot slot,string? id)
    {
        if(string.IsNullOrEmpty(id))return "沿用备战";
        if(id==OrdinaryStartChoice.Random)return "随机揭晓";
        var candidate=FindCandidate(slot,id);
        var fault=draft!.Reason(slot,id,"");
        if(candidate!=null&&fault=="")return DisplayName(slot,id);
        var item=draft.Label(slot,id);
        string source=item?.Source??"";
        string status=catalogVerified?(fault==""?"当前不可用":fault):"待核实";
        return DisplayName(slot,id)+(source==""?"":" · "+source)+"（"+status+"）";
    }
    private string ItemRowLabel(StartSlot slot,IReadOnlyList<string> items,int index,bool deck)
    {
        string id=items[index];
        string baseTitle=Title(slot,id);
        var tags=new List<string>();
        if(!deck&&items.Take(index).Contains(id,StringComparer.Ordinal))tags.Add("重复遗物");
        if(index>=OrdinaryStartValidation.MaxItems)tags.Add("超出上限");
        return tags.Count==0?baseTitle:baseTitle+"（"+string.Join("、",tags)+"）";
    }
    private static string SlotName(StartSlot slot)=>slot switch{StartSlot.Career=>"角色",StartSlot.Familiar=>"使魔",StartSlot.Deck=>"卡牌",_=>"遗物"};
    private void Edit(StartSlot? slot){editor=slot;replaceAt=-1;search="";page=0;notice="";searchSession++;}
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
        if(editor.HasValue)return RenderSlotEditor(model,editor.Value);
        return RenderRange(model);
    }
    private string BuildBanner()
    {
        var detail=validation.Detail();
        var stale=catalogVerified?"":"候选目录暂不可读。可以保存草稿或预设，请重新核对后应用。";
        return string.Join(" ",new[]{notice,detail,stale}.Where(text=>text!=""));
    }
    private ViewComponent RenderRange(StartProfile model)
    {
        string appliedStatus=workspace.Applied.Enabled?"已启用":"未启用";
        string draftStatus=Dirty?" · 草稿有未保存修改":"";
        var header=new ViewComponent("Header",ComponentKind.Column,children:new[]{
            GuiControls.Heading("Title","自定义开局"),
            GuiControls.Label("Status",appliedStatus+draftStatus)});
        var rows=new List<ViewComponent>{
            GuiControls.Section("Range","配置范围"),
            CheckBoxBtn("Enable","应用时启用",model.Enabled,()=>model.Enabled=!model.Enabled),
            GuiControls.Segments("ScopeMode",
                ChoiceBtn("Global","全局配置",!model.PerRole,()=>{model.PerRole=false;role="";}),
                ChoiceBtn("ByRole","按角色配置",model.PerRole,()=>{model.PerRole=true;role="";}))};
        if(model.PerRole)
            rows.Add(ActionBtn("Role","编辑对象 · "+(role==""?"全局默认":Title(StartSlot.Career,role)),()=>{selectRole=true;Edit(StartSlot.Career);}));
        rows.Add(GuiControls.Section("Contents","开局内容"));
        rows.Add(GuiControls.TableRow("Characters",
            ActionBtn("Career","角色 · "+Title(StartSlot.Career,model.Career),()=>Edit(StartSlot.Career)),
            ActionBtn("Familiar","使魔 · "+Title(StartSlot.Familiar,model.Familiar),()=>Edit(StartSlot.Familiar))));
        var loadout=DisplayLoadout(model);
        bool equipment=tools.On(runtime,"StarterDeck");
        rows.Add(GuiControls.TableRow("Equipment",
            ActionBtn("Cards","卡牌 · "+Description(loadout,true),()=>Edit(StartSlot.Deck),equipment),
            ActionBtn("Relics","遗物 · "+Description(loadout,false),()=>Edit(StartSlot.Relics),equipment)));
        if(!equipment)rows.Add(GuiControls.Label("EquipmentDisabled","开局卡牌与遗物编辑已在工具设置中关闭。"));
        rows.Add(GuiControls.Section("PresetSection","预设与生效方案"));
        rows.Add(Input("PresetName","具名预设",name,s=>name=s.Trim()));
        rows.Add(GuiControls.TableRow("Presets",
            ActionBtn("Load","载入具名预设",()=>ProtectDraft(LoadNamed),name!=""),
            ActionBtn("Store","保存具名预设",StoreNamed,name!="")));
        rows.Add(GuiControls.TableRow("Applied",
            ActionBtn("Restore","载入生效方案",()=>ProtectDraft(()=>ReplaceDraft(workspace.Applied)),workspace.AppliedRevision>0),
            ActionBtn("Disable","停用方案",()=>WriteWorkspace(disable:true),workspace.Applied.Enabled)));
        var banner=BuildBanner();
        if(banner!="")rows.Add(GuiControls.Label("Notice",banner));
        var footer=GuiControls.Row("Footer",
            ActionBtn("Back",interruption!=null?"返回备战":"返回妙妙工具",Back),
            ActionBtn("Refresh","重新核对",()=>{RefreshCatalog();notice=catalogVerified?"已刷新备战候选。":"";page=0;}),
            ActionBtn("Save","保存草稿",()=>WriteWorkspace()),
            PrimaryBtn("Apply","应用",()=>WriteWorkspace(apply:true)));
        return GuiControls.Workspace("Window",header,GuiControls.List("Body",rows),footer);
    }
    private void LoadNamed()
    {
        var next=active.ReadPreset(name);
        if(next.IsSuccess){ReplaceDraft(next.Value);return;}
        notice=SafeError(next.Error.FieldPath,next.Error.Message,"没有找到此名称的开局预设。","读取开局预设失败。");
    }
    private string Description(StartLoadout source,bool deck)
    {
        var text=source.Mode(deck) switch
        {"inherit"=>"继承全局","native"=>"沿用备战","empty"=>"明确清空",_=>"替换 "+source.Items(deck).Count+" 项"};
        return validation.HasBlocking(deck?StartSlot.Deck:StartSlot.Relics,role==""?null:role)?text+"（需修正）":text;
    }
    private bool selectRole;
    private int replaceAt=-1;
    private ViewComponent RenderSlotEditor(StartProfile model,StartSlot slot)
    {
        bool multiple=slot is StartSlot.Deck or StartSlot.Relics,deck=slot==StartSlot.Deck;
        var load=DisplayLoadout(model);var items=load.Items(deck);
        if(replaceAt>=items.Count)replaceAt=-1;
        string appliedStatus=workspace.Applied.Enabled?"已启用":"未启用";
        string draftStatus=Dirty?" · 草稿有未保存修改":"";
        var headerChildren=new List<ViewComponent>{
            GuiControls.TableRow("EditTitle",GuiControls.Heading("Title","编辑"+SlotName(slot)+(selectRole?" · 选择对象":"")),
                GuiControls.Label("Status",appliedStatus+draftStatus))};
        if(multiple)
        {
            headerChildren.Add(GuiControls.Segments("Tabs",
                ChoiceBtn("Deck","卡牌",deck,()=>Edit(StartSlot.Deck)),
                ChoiceBtn("Relics","遗物",!deck,()=>Edit(StartSlot.Relics))));
            string currentMode=load.Mode(deck);
            var modes=new List<ViewComponent>();
            void Mode(string key,string title)=>modes.Add(ChoiceBtn("Mode."+key,title,currentMode==key,
                ()=>{KeepLoadout(model,load);replaceAt=-1;load.SetMode(deck,key);}));
            Mode("native","沿用备战");if(role!="")Mode("inherit","继承全局");Mode("empty","明确清空");Mode("replace","替换");
            headerChildren.Add(GuiControls.Segments("Source",modes.ToArray()));
        }
        else
        {
            string currentValue=selectRole?role:(slot==StartSlot.Career?model.Career:model.Familiar);
            headerChildren.Add(GuiControls.Label("PickTitle",(selectRole?"按角色编辑：":"当前"+SlotName(slot)+"：")+
                (selectRole&&role==""?"全局默认":Title(slot,currentValue))));
            void Pick(string id){if(selectRole)role=id;else if(slot==StartSlot.Career)model.Career=id;else model.Familiar=id;selectRole=false;Edit(null);}
            headerChildren.Add(GuiControls.TableRow("Defaults",
                ChoiceBtn("Native",selectRole?"全局默认":"沿用备战",currentValue=="",()=>Pick("")),
                ChoiceBtn("Random","随机揭晓",!selectRole&&currentValue==OrdinaryStartChoice.Random,()=>Pick(OrdinaryStartChoice.Random),
                    !selectRole&&(slot!=StartSlot.Career||tools.On(runtime,"RandomRole")))));
        }
        headerChildren.Add(SearchBox("Search",search,"搜索"+SlotName(slot)+"名称",s=>{search=s;page=0;}));
        var banner=BuildBanner();

        var header=new ViewComponent("Header",ComponentKind.Column,children:headerChildren);

        var found=catalog[slot].Where(c=>c.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0||
            c.Id.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
        int totalPages=Math.Max(1,(found.Length+PageSize-1)/PageSize);
        if(page>=totalPages)page=totalPages-1;
        if(page<0)page=0;

        string currentTarget=selectRole?role:(slot==StartSlot.Career?model.Career:model.Familiar);
        var seenCandidateKeys=new HashSet<string>(StringComparer.Ordinal);
        ViewComponent candidateList;
        if(found.Length==0)
            candidateList=GuiControls.List("Candidates",new[]{GuiControls.Label("CandidatesEmpty",catalogVerified?"没有匹配的候选条目。":"候选目录暂不可用。")});
        else
        {
            int seq=0;
            candidateList=GuiControls.Page("Candidates",found,page,PageSize,candidate=>
            {
                string id=candidate.Id;
                string key="Pick."+id;
                if(!seenCandidateKeys.Add(key))key+="#"+seq;
                seq++;
                bool enabled=!multiple||((items.Count<OrdinaryStartValidation.MaxItems||replaceAt>=0)&&
                    (deck||!items.Contains(id)||replaceAt>=0&&items[replaceAt]==id));
                bool selected=multiple?replaceAt>=0&&items[replaceAt]==id:(!selectRole?currentTarget==id:role==id);
                Action selectAction=()=>AcceptSource(slot,id,()=>{
                    if(multiple)
                    {
                        KeepLoadout(model,load);load.SetMode(deck,"replace");
                        if(replaceAt>=0&&replaceAt<items.Count)items[replaceAt]=id;else items.Add(id);
                        replaceAt=-1;notice="";return;
                    }
                    if(selectRole)role=id;else if(slot==StartSlot.Career)model.Career=id;else model.Familiar=id;
                    selectRole=false;Edit(null);
                });
                var button=multiple&&!selected
                    ?ActionBtn(key,DisplayName(slot,id),selectAction,enabled)
                    :ChoiceBtn(key,DisplayName(slot,id),selected,selectAction,enabled);
                return button.WithArtwork(new SelectionArtwork(SlotContentKind(slot),id));
            });
        }
        if(banner.Length!=0)candidateList=GuiControls.List("Candidates",
            new[]{GuiControls.Label("Notice",banner)}.Concat(candidateList.Children));
        var leftPane=new ViewComponent("LeftPane",ComponentKind.Column,children:new[]{
            GuiControls.Section("CandidatesTitle","候选"+SlotName(slot)+"（"+found.Length+"）"),
            candidateList});

        var rightPane=BuildCurrentPane(model,slot,multiple,deck,load,items,currentTarget);
        var body=GuiControls.SplitColumns("Lists",leftPane,rightPane);
        var footer=new ViewComponent("Footer",ComponentKind.Column,children:new[]{
            GuiControls.Row("Pages",
                ActionBtn("Previous","上一页",()=>page--,page>0),
                GuiControls.Label("PageInfo","第 "+(page+1)+" / "+totalPages+" 页"),
                ActionBtn("Next","下一页",()=>page++,page+1<totalPages)),
            GuiControls.Row("FooterActions",
                ActionBtn("Back","返回配置",Back),
                ActionBtn("Refresh","重新核对",()=>{RefreshCatalog();notice=catalogVerified?"已刷新备战候选。":"";page=0;}),
                ActionBtn("Save","保存草稿",()=>WriteWorkspace()),
                PrimaryBtn("Apply","应用",()=>WriteWorkspace(apply:true)))});
        return GuiControls.Workspace("Window",header,body,footer);
    }
    private ViewComponent BuildCurrentPane(StartProfile model,StartSlot slot,bool multiple,bool deck,StartLoadout load,List<string> items,string currentTarget)
    {
        if(multiple)
        {
            bool replacing=load.Mode(deck)=="replace";
            var paneChildren=new List<ViewComponent>{
                GuiControls.Section("HeldTitle","当前"+SlotName(slot)+"（"+(replacing?items.Count+"/"+OrdinaryStartValidation.MaxItems:Description(load,deck))+"）")};
            var seenRelics=new HashSet<string>(StringComparer.Ordinal);
            var invalidIndexes=new List<int>();
            for(int i=0;i<items.Count;i++)
            {
                string id=items[i];
                bool dup=!deck&&!seenRelics.Add(id);
                if(dup||i>=OrdinaryStartValidation.MaxItems||IsItemRemovable(slot,id))invalidIndexes.Add(i);
            }
            if(replacing&&invalidIndexes.Count>0)
            {
                paneChildren.Add(DangerBtn("ClearInvalid","清理失效项（"+invalidIndexes.Count+"）",()=>{
                    for(int i=invalidIndexes.Count-1;i>=0;i--)items.RemoveAt(invalidIndexes[i]);
                    replaceAt=-1;notice="已清理 "+invalidIndexes.Count+" 项不可用或超限条目。";
                }));
            }
            else if(!replacing&&items.Count>0)
            {
                var dormantBad=items.Select((id,idx)=>(id,idx)).Where(x=>IsItemRemovable(slot,x.id)).Select(x=>x.idx).ToArray();
                if(dormantBad.Length>0)
                {
                    paneChildren.Add(DangerBtn("ClearDormantInvalid","清理暂存失效项（"+dormantBad.Length+"）",()=>{
                        for(int i=dormantBad.Length-1;i>=0;i--)items.RemoveAt(dormantBad[i]);
                        notice="已清理暂存替换清单中的 "+dormantBad.Length+" 项失效条目。";
                    }));
                }
            }
            var heldRows=new List<ViewComponent>{
                GuiControls.Label("SelectedSource",(role==""?"全局":DisplayName(StartSlot.Career,role))+" · "+Description(load,deck)),
                GuiControls.Label("Limits",deck?"最多 150 张，可重复。":"最多 150 件，不能重复。前 6 件装备，其余进入背包。")};
            if(!replacing)
            {
                heldRows.Add(GuiControls.Label("CurrentModeNote","当前为「"+Description(load,deck)+"」模式"+(items.Count>0?"，已保留 "+items.Count+" 项替换清单":"")+"。"));
            }
            else if(items.Count==0)
            {
                heldRows.Add(GuiControls.Label("CurrentEmpty","当前替换清单为空，请从左侧选择添加或切换模式。"));
            }
            else
            {
                for(int index=0;index<items.Count;index++)
                {
                    int at=index;
                    string itemId=items[at];
                    string tag=deck?"#"+(at+1):(at<6?"装备 "+(at+1):"背包 "+(at+1));
                    var itemBtn=ChoiceBtn("Replace."+at,ItemRowLabel(slot,items,at,deck),replaceAt==at,()=>{
                        replaceAt=replaceAt==at?-1:at;notice=replaceAt<0?"":"从候选中选择，替换第 "+(at+1)+" 项。";});
                    if(FindCandidate(slot,itemId)!=null)
                        itemBtn=itemBtn.WithArtwork(new SelectionArtwork(SlotContentKind(slot),itemId));
                    heldRows.Add(GuiControls.Row("Line."+at,
                        GuiControls.Label("SlotTag."+at,tag),
                        itemBtn,
                        ActionBtn("Remove."+at,"移除",()=>{items.RemoveAt(at);if(replaceAt==at)replaceAt=-1;else if(replaceAt>at)replaceAt--;})));
                }
            }
            paneChildren.Add(GuiControls.List("Current",heldRows));
            return new ViewComponent("RightPane",ComponentKind.Column,children:paneChildren);
        }
        if(selectRole)
        {
            var paneChildren=new List<ViewComponent>{
                GuiControls.Section("RolesTitle","已配置角色（"+model.Roles.Count+"）")};
            var absentRoles=model.Roles.Where(r=>IsItemRemovable(StartSlot.Career,r.Role)).ToArray();
            if(absentRoles.Length>0)
            {
                paneChildren.Add(DangerBtn("ClearAbsentRoles","清理不可用角色（"+absentRoles.Length+"）",()=>{
                    foreach(var r in absentRoles)
                    {
                        model.Roles.Remove(r);
                        if(role==r.Role)role="";
                    }
                    notice="已清理 "+absentRoles.Length+" 个不可用角色配置。";
                }));
            }
            var roleRows=new List<ViewComponent>();
            if(model.Roles.Count==0)
                roleRows.Add(GuiControls.Label("RolesEmpty","暂无按角色配置，可从左侧选择角色添加。"));
            else
            {
                for(int index=0;index<model.Roles.Count;index++)
                {
                    var entry=model.Roles[index];
                    string entryId=entry.Role;
                    var editBtn=ChoiceBtn("EditRole."+index,Title(StartSlot.Career,entryId),role==entryId,
                        ()=>{role=entryId;selectRole=false;Edit(null);});
                    if(FindCandidate(StartSlot.Career,entryId)!=null)
                        editBtn=editBtn.WithArtwork(new SelectionArtwork(Aura.Core.Api.Content.ContentKind.Career,entryId));
                    roleRows.Add(GuiControls.Row("RoleRow."+index,
                        editBtn,
                        ActionBtn("RemoveRole."+index,"移除该角色配置",()=>{model.Roles.Remove(entry);if(role==entryId)role="";})));
                }
            }
            paneChildren.Add(GuiControls.List("Current",roleRows));
            return new ViewComponent("RightPane",ComponentKind.Column,children:paneChildren);
        }
        var singleChildren=new List<ViewComponent>{
            GuiControls.Section("CurrentTitle","当前"+SlotName(slot)+"（"+(string.IsNullOrEmpty(currentTarget)||currentTarget==OrdinaryStartChoice.Random?"0":"1")+"/1）")};
        var singleRows=new List<ViewComponent>();
        var currentBtn=ChoiceBtn("CurrentSelection",Title(slot,currentTarget),true,()=>{});
        if(FindCandidate(slot,currentTarget)!=null)
            currentBtn=currentBtn.WithArtwork(new SelectionArtwork(SlotContentKind(slot),currentTarget));
        singleRows.Add(currentBtn);
        if(!string.IsNullOrEmpty(currentTarget)&&currentTarget!=OrdinaryStartChoice.Random&&IsItemInvalid(slot,currentTarget))
        {
            if(FindCandidate(slot,currentTarget)!=null&&draft!.Reason(slot,currentTarget,"").StartsWith("来源已从",StringComparison.Ordinal))
                singleRows.Add(PrimaryBtn("AcceptCurrentSource","改为当前来源",()=>AcceptSource(slot,currentTarget,()=>{RefreshCatalog();notice="已更新为当前来源。";})));
            singleRows.Add(DangerBtn("ClearCurrentInvalid","重置为沿用备战",()=>{
                if(slot==StartSlot.Career)model.Career="";else model.Familiar="";
                notice="已重置为沿用备战。";
            }));
        }
        singleChildren.Add(GuiControls.List("Current",singleRows));
        return new ViewComponent("RightPane",ComponentKind.Column,children:singleChildren);
    }
}
