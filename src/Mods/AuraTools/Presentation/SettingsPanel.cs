using Aura.Core.Api.GUI;
using System;
using Aura.Core.Api.Diagnostics;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using AuraTools.Storage;

namespace AuraTools.Presentation
{
    internal sealed partial class SettingsPanel : IDisposable
    {
        private readonly ISettingsApi settings;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IContentApi content;
        private readonly IResourceApi resources;
        private readonly IScopeLifecycle scopes;
        private readonly IOperationApi operations;
        private readonly INetworkActionApi? network;
        private readonly PresetFiles presets;
        private readonly LegacyPresetReader legacy;
        private readonly IPlayerJsonFiles? picker;
        private IDisposable? fileChoice;
        private ImportedPreset? imported;
        private string? frozenSource;
        private string frozenSourceName="";
        private readonly ScopeRef runtime;
        private ScopeRef context;
        private ScopeRef? inspected;
        private ScopeRef? chosenContext;
        private IDisposable? lifecycleWatch;
        private ViewRegistration? panel;
        private IDisposable? subscription;
        private IDisposable? readOnly,inspectorWatch;
        private string inspectorQuery="";
        private PresetPlan? previewPlan;
        private readonly HashSet<string> selectedPreset=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<SettingWriter,string> groupResults=new Dictionary<SettingWriter,string>();
        private IDisposable? sharedWatch;
        private NetworkTicket? sharedTicket;
        private string? sharedIntent;
        private string[] submittedFields=Array.Empty<string>();
        private string[] rejectedFields=Array.Empty<string>();
        private SettingPreview? media;
        private PublishedResourceRef? playing;
        private string? playingNative;
        private ResourceKind mediaKind;
        private OwnerRef? displayedPlayer;
        private bool open;
        private string presetName="Default";
        private string status="";
        private string query="";

        private readonly ToolPreferences tools;
        private readonly IModuleLogger? diagnostics;
        internal SettingsPanel(ICoreSession session,ToolPreferences tools)
        {
            RegisterDetails();
            var registry=session.GetService<ILogEventRegistry>();
            var logger=session.GetService<IModuleLogger>();
            if(registry.IsSuccess && logger.IsSuccess && registry.Value.Register(new LogEventSpec(
                "settings.saved","AuraTools.Settings",LogCategory.Business,LogLevel.Info,
                new[]{new LogField("preset",LogFieldType.Flag)})).IsSuccess)diagnostics=logger.Value;
            this.tools=tools;
            legacy=new LegacyPresetReader(session);picker=session.GetService<ISystemFileApi>().Value as IPlayerJsonFiles;
            settings=session.GetService<ISettingsApi>().Value;views=session.GetService<IViewApi>().Value;
            choices=session.GetService<IChoiceApi>().Value;content=session.GetService<IContentApi>().Value;
            resources=session.GetService<IResourceApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;
            operations=session.GetService<IOperationApi>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
            var commands=session.GetService<INetworkActionApi>();network=commands.IsSuccess?commands.Value:null;
            context=runtime;
            presets=new PresetFiles(session);
        }
        internal Result<Unit> Register()
        {
            var setting=settings.RegisterSetting(new SettingSpec("ListPublishedResources","在来源页列出已发布资源",SettingValueKind.Boolean,"true"));
            if(!setting.IsSuccess)return Result<Unit>.Failure(setting.Error);
            var main=views.RegisterView(new ViewDefinition("SettingsPanel","2",ScopeKind.Runtime,
                new MountSpec(ViewSurface.SettingsPage,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native),RenderDirectory,DirectoryClick);
            if(!main.IsSuccess)return Result<Unit>.Failure(main.Error);
            panel=main.Value;
            var overlay=views.RegisterView(new ViewDefinition("SourceInspector","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.18f,.12f,.82f,.88f)),GuiControls.SettingsTheme,GuiWindowKind.Inspector,"Close"),
                ctx=>readOnly==null?new ViewComponent("Hidden",ComponentKind.Hidden):Render(ctx),Click);
            if(!overlay.IsSuccess)return Result<Unit>.Failure(overlay.Error);
            inspectorPanel=overlay.Value;
            var gui=((IGuiSource)views).Gui;
            directory=(IGuiSettingsDirectory)gui;
            menuWatch=directory.ObserveTools(()=>{if(homeVisible)Refresh();});
            var launcher=gui.Register(new GuiEntry("Settings","妙妙工具",GuiArea.SettingsHome,LeaveHome,order:0,settingsView:"SettingsPanel")
                .WithLocalizedTitle(new GuiText("妙妙工具","妙妙工具","AuraTools","AuraTools")),
                _=>{homeVisible=true;return Open();});
            if(!launcher.IsSuccess)return Result<Unit>.Failure(launcher.Error);
            var inspector=choices.RegisterInspector("Sources","查看来源",Inspect);
            if(!inspector.IsSuccess)return inspector;
            return Result<Unit>.Success(Unit.Value);
        }
        private Result<IReadOnlyList<ScopeRef>> SceneScopes()
        {
            var active=new List<ScopeRef>();
            var adventures=scopes.Find(ScopeKind.Adventure,runtime,OwnerRef.System);
            if(!adventures.IsSuccess)return Result<IReadOnlyList<ScopeRef>>.Failure(adventures.Error);
            if(adventures.Value.Count>1)return Result<IReadOnlyList<ScopeRef>>.Failure(CoreErrorCode.Conflict,"当前冒险作用域不唯一。");
            if(adventures.Value.Count==1)
            {
                var journey=adventures.Value[0];
                var battles=scopes.Find(ScopeKind.Battle,journey,OwnerRef.System);
                if(!battles.IsSuccess)return Result<IReadOnlyList<ScopeRef>>.Failure(battles.Error);
                if(battles.Value.Count>1)return Result<IReadOnlyList<ScopeRef>>.Failure(CoreErrorCode.Conflict,"当前战斗作用域不唯一。");
                active.AddRange(battles.Value);active.Add(journey);
            }
            var lobbies=scopes.Find(ScopeKind.Lobby,runtime,OwnerRef.System);
            if(!lobbies.IsSuccess)return Result<IReadOnlyList<ScopeRef>>.Failure(lobbies.Error);
            if(lobbies.Value.Count>1)return Result<IReadOnlyList<ScopeRef>>.Failure(CoreErrorCode.Conflict,"当前房间作用域不唯一。");
            active.AddRange(lobbies.Value);active.Add(runtime);
            return Result<IReadOnlyList<ScopeRef>>.Success(active.AsReadOnly());
        }
        private Result<ScopeRef> CurrentScene()
        {
            var active=SceneScopes();
            if(!active.IsSuccess)return Result<ScopeRef>.Failure(active.Error);
            if(chosenContext.HasValue&&active.Value.Contains(chosenContext.Value))return Result<ScopeRef>.Success(chosenContext.Value);
            chosenContext=null;return Result<ScopeRef>.Success(active.Value[0]);
        }
        private void Inspect(ScopeRef request)
        {
            if(readOnly!=null)return;
            var lease=choices.OpenReadOnly(request);
            if(!lease.IsSuccess)return;
            readOnly=lease.Value;inspected=request;inspectorQuery="";
            var player=scopes.LocalPlayer;
            var observer=scopes.Observe(change=>{
                if(change.Kind==ScopeChangeKind.Closed&&change.Scope.Equals(request)||!scopes.HasLocalPlayer||!player.Equals(scopes.LocalPlayer))
                {CloseInspection();Refresh();}
            });
            if(observer.IsSuccess)inspectorWatch=observer.Value;else CloseInspection();
            Refresh();
        }
        private void CloseInspection()
        {inspectorWatch?.Dispose();inspectorWatch=null;readOnly?.Dispose();readOnly=null;inspected=null;inspectorQuery="";}
        private Result<Unit> Open()
        {
            var actual=CurrentScene();
            if(!actual.IsSuccess)return Result<Unit>.Failure(actual.Error);
            open=true;status="";
            var linked=BindContext(actual.Value);
            if(!linked.IsSuccess){Close();return linked;}
            if(lifecycleWatch==null)
            {
                var watch=scopes.Observe(OnScopeChanged);
                if(!watch.IsSuccess){Close();return Result<Unit>.Failure(watch.Error);}
                lifecycleWatch=watch.Value;
            }
            return Refresh();
        }
        private Result<Unit> BindContext(ScopeRef next)
        {
            if(subscription!=null&&context.Equals(next))return Result<Unit>.Success(Unit.Value);
            subscription?.Dispose();subscription=null;editGeneration++;LeaveDetail();status="";
            context=next;displayedPlayer=scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null;
            var watch=settings.ObserveSettings(context,rows=>{settingsSnapshot=rows;OnSettingsChanged();});
            if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
            subscription=watch.Value;return Result<Unit>.Success(Unit.Value);
        }
        private void OnScopeChanged(ScopeChange change)
        {
            if(!open)return;
            if(change.Scope.Kind!=ScopeKind.Battle&&change.Scope.Kind!=ScopeKind.Adventure&&change.Scope.Kind!=ScopeKind.Lobby)return;
            var current=CurrentScene();
            if(current.IsSuccess){var result=BindContext(current.Value);if(!result.IsSuccess)status=result.Error.Message;Refresh();}
            else status=current.Error.Message;
        }
        private void OnSettingsChanged()
        {
            var player=scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null;
            if(!Nullable.Equals(player,displayedPlayer))
            {
                editGeneration++;displayedPlayer=player;ClearDirectory(true);ResetPlan();StopMedia();status="";
            }
            if(open)Refresh();
        }
        private Result<Unit> Refresh()
        {
            if(inspectorPanel!=null)views.Refresh(inspectorPanel);
            return panel==null?Result<Unit>.Success(Unit.Value):views.Refresh(panel);
        }
        private static ViewComponent Button(string key,string text,bool enabled=true)=>new ViewComponent(key,ComponentKind.Button,text,enabled:enabled);
        private static ViewComponent Label(string key,string text)=>new ViewComponent(key,ComponentKind.Text,text);
        private static ViewComponent Row(string key,params ViewComponent[] children)=>new ViewComponent(key,ComponentKind.Row,children:children);
        private ViewComponent Render(ViewContext ctx)
        {
            if(readOnly==null||!inspected.HasValue)return new ViewComponent("Panel",ComponentKind.Hidden);
            var rows=new List<ViewComponent>{GuiControls.Heading("Title","来源查询")};
            var items=new List<ViewComponent>();
            Sources(items,inspected.Value,inspectorQuery);
            rows.Add(new ViewComponent("Body",ComponentKind.Scroll,children:items));
            rows.Add(Button("Close","返回选择"));
            return new ViewComponent("Panel",ComponentKind.Column,children:rows);
        }
        private void Sources(List<ViewComponent> items,ScopeRef sourceScope,string query)
        {
            items.Add(new ViewComponent("Search",ComponentKind.Input,query,accessibleName:"按名称或原生 ID 查找卡牌"));
            var visible=settings.GetEffectiveSetting("AuraTools/ListPublishedResources",sourceScope);
            if(visible.IsSuccess&&visible.Value.EffectiveJson=="true")
            {
                var manifest=resources.GetPublishedManifest(sourceScope);
                if(manifest.IsSuccess)foreach(var entry in manifest.Value.Entries)
                    items.Add(Label("Resource/"+entry.Identity.Id,entry.Identity.Id+"   "+entry.Identity.Version+"   "+entry.Descriptor.Kind));
            }
            if(query.Length==0){items.Add(Label("FindCard","输入卡名或原生 ID 查看卡牌来源。"));return;}
            var cards=content.GetCardTable(new ContentQuery(sourceScope,ContentKind.Card,visible:true));
            if(!cards.IsSuccess){items.Add(Label("CardsError",cards.Error.Message));return;}
            var found=cards.Value.Rows.Where(c=>c.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                (c.NativeId??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            if(found.Length==0)items.Add(Label("NoCards","没有匹配的可见卡牌。"));
            foreach(var card in found)items.Add(Label("Card/"+card.Id,card.Name+"   "+card.NativeId+"   "+card.Id.Provider+" · "+card.Source));
        }
        private void AddPreview(List<ViewComponent> items)
        {
            if(media!=null)
            {
                if(playing==null&&playingNative==null)
                {
                    var ready=settings.CompletePreview(media);
                    if(ready.IsSuccess && GameMedia.TryResolveAddress(ready.Value,out _,out _))playingNative=ready.Value;
                    else if(ready.IsSuccess && ResourceId.TryParse(ready.Value,out var id))
                    {
                        var published=resources.ResolveResource(id,context);
                        if(published.IsSuccess)playing=published.Value.Identity;
                    }
                }
                var current=settings.GetEffectiveSetting(media.Key,context);
                var active=playing.HasValue?resources.ResolveResource(playing.Value.Id,context):null;
                bool sourceMatches=playingNative!=null ? current.IsSuccess && current.Value.EffectiveResourceKind==mediaKind && Display(current.Value.EffectiveJson)==playingNative :
                    playing.HasValue && active!=null && active.IsSuccess && active.Value.Identity.Equals(playing.Value);
                if(current.IsSuccess && current.Value.Revision.Equals(media.Revision) && sourceMatches && Display(current.Value.EffectiveJson)==media.Resource)
                {
                    items.Add(new ViewComponent("Media",mediaKind==ResourceKind.Audio?ComponentKind.Audio:ComponentKind.Image,
                        "资源预览",resource:media.Resource));
                    items.Add(Button("StopPreview","结束预览"));
                }
                else StopMedia();
            }
        }
        private void Presets(List<ViewComponent> items)
        {
            if(detailId!="page:shared")
            {
                if(!tools.On(context,"Presets")){items.Add(Label("DisabledPresets","预设库已停用。"));return;}
                if(detailId=="page:presets")
                {
                    items.Add(new ViewComponent("PresetName",ComponentKind.Input,presetName,accessibleName:"预设名称"));
                    items.Add(Label("PresetNameHint","上方名称用于保存、改名和另存。"));
                    items.Add(Row("PresetActions",Button("SavePreset","保存当前设置"),Button("LoadPreset","按名称预览")));
                    RenderPresetLibrary(items);
                }
                items.Add(Button("ChoosePreset","从文件预览旧预设"));
            }
            if(previewPlan==null)return;
            if(frozenSourceName.Length>0)items.Add(Label("File","所选原件　"+frozenSourceName));
            if(imported!=null)
                for(int i=0;i<imported.Notices.Count;i++)items.Add(Label("LegacyNote"+i,imported.Notices[i]));
            foreach(var group in previewPlan.Rows.GroupBy(r=>r.Writer))
            {
                var label=group.Key==SettingWriter.Personal?"个人设置":group.Key==SettingWriter.Host?"主机共享设置":"来源不可用";
                items.Add(Label("Group/"+label,label));
                if(group.Key.HasValue&&groupResults.TryGetValue(group.Key.Value,out var outcome))items.Add(Label("Result/"+group.Key,outcome));
                foreach(var item in group)
                {
                    string change=(imported!=null&&imported.Origins.TryGetValue(item.Key,out var origin)?origin+" → ":"")+item.Key+"   "+Display(item.CurrentJson)+" → "+Display(item.ProposedJson);
                    if(item.Blocked!=null)items.Add(Label("Change/"+item.Key,change+"   "+item.Blocked.Message));
                    else items.Add(Button("Pick/"+item.Key,(selectedPreset.Contains(item.Key)?"☑  ":"☐  ")+change,
                        !(item.Writer==SettingWriter.Host&&sharedTicket!=null)));
                }
                if(group.Key==SettingWriter.Host&&sharedTicket!=null)items.Add(Button("RetryShared","重发原申请"));
                else if(group.Key==SettingWriter.Host&&rejectedFields.Length>0)items.Add(Button("ReplanShared","重新预览共享组"));
                else if(group.Key.HasValue)items.Add(Button("Apply/"+group.Key,group.Any(i=>i.RequiresHostRequest)?"向主机申请应用":"应用"+label,
                    group.Any(item=>selectedPreset.Contains(item.Key))));
            }
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(ctx.View.LocalId=="SourceInspector")
            {
                if(readOnly==null)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"来源查询已关闭。");
                if(action.Key=="Close")CloseInspection();
                else if(action.Key=="Search")inspectorQuery=action.Value?.Trim()??"";
                else return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"来源查询只读。");
                return Refresh();
            }
            if(!open)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"设置页已关闭。");
            var key=action.Key;var value=action.Value;
            if(key.StartsWith("Scope/",StringComparison.Ordinal))
            {
                if(readOnly!=null)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"检查面板属于原选择请求。");
                var active=SceneScopes();
                if(!active.IsSuccess)return Result<Unit>.Failure(active.Error);
                var target=active.Value.Where(s=>s.Kind.ToString()==key.Substring(6)).ToArray();
                if(target.Length!=1)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"该作用域已经结束。");
                chosenContext=target[0];var bound=BindContext(target[0]);return bound.IsSuccess?Refresh():bound;
            }
            if(key=="Search"){query=value?.Trim()??"";return Refresh();}
            if(readOnly!=null)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前是只读浏览。");
            if(key=="PresetName"){presetName=value?.Trim()??"";ResetPlan();return Refresh();}
            if(key.StartsWith("Pick/",StringComparison.Ordinal))
            {
                string id=key.Substring(5);
                if(previewPlan==null || !previewPlan.Rows.Any(row=>row.Key==id&&row.Blocked==null))
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"此预设字段不可选。");
                if(!selectedPreset.Remove(id))selectedPreset.Add(id);
                return Refresh();
            }
            if(key=="ChoosePreset"||key=="SavePreset"||key=="LoadPreset"||key=="RetryShared"||key=="ReplanShared"||key.StartsWith("Apply/",StringComparison.Ordinal))return PresetAction(key);
            if(key.StartsWith("PresetLoad/",StringComparison.Ordinal)||key.StartsWith("PresetRename/",StringComparison.Ordinal)||
                key.StartsWith("PresetCopy/",StringComparison.Ordinal)||key.StartsWith("PresetDelete/",StringComparison.Ordinal))return PresetLibraryAction(key);
            if(key=="StopPreview"){StopMedia();return Refresh();}
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知设置操作。");
        }
        private Result<Unit> EditField(string command,SettingSnapshot setting,string? value)
        {
            switch(command)
            {
                case "Reset":return Save(setting,null);
                case "Toggle":return Save(setting,setting.EffectiveJson=="true"?"false":"true");
                case "Select":return Choose(setting);
                case "Preview":return Preview(setting);
                case "Edit":return Save(setting,setting.Kind==SettingValueKind.Text?Quote(value??""):value);
                default:return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知设置操作。");
            }
        }
        private Result<Unit> Choose(SettingSnapshot item)
        {
            IEnumerable<string> values=item.Choices;
            if(item.Kind==SettingValueKind.Resource)
            {
                var published=resources.GetPublishedManifest(context);
                if(!published.IsSuccess)return Result<Unit>.Failure(published.Error);
                var fallback=Display(item.EffectiveJson??item.DefaultJson);
                var identity=published.Value.Entries.FirstOrDefault(e=>e.Identity.Id.ToString()==fallback);
                values=published.Value.Entries.Where(e=>(item.ResourceKinds.Count>0?item.ResourceKinds.Contains(e.Descriptor.Kind):
                    identity==null || e.Descriptor.Kind==identity.Descriptor.Kind || (identity.Descriptor.Kind==ResourceKind.Skin && e.Descriptor.Kind==ResourceKind.Image)))
                    .Select(e=>e.Identity.Id.ToString());
                if(item.NativeResource!=null)values=values.Append(item.NativeResource);
                values=values.Distinct(StringComparer.Ordinal).Where(id=>item.Choices.Count==0||item.Choices.Contains(id));
            }
            var options=values.Select(v=>new ChoiceOption(v,v)).ToArray();
            if(options.Length==0)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的选项。");
            var origin=context;long editor=editGeneration;
            var result=choices.Request(new ChoiceRequest("Select/"+item.Key,origin,item.Title,options),choice=>
                open&&homeVisible&&editGeneration==editor&&context.Equals(origin)&&displayedPlayer.Equals(scopes.LocalPlayer)?
                    Save(item,item.Kind==SettingValueKind.Text || item.Kind==SettingValueKind.Resource?Quote(choice):choice,origin):
                    Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"设置页面已关闭。"));
            if(result.IsSuccess)
            {
                var lease=((IChoiceViewLifetime)choices).TrackChoice(result.Value);
                if(!lease.IsSuccess){choices.Cancel(result.Value);return Result<Unit>.Failure(lease.Error);}
                choiceLifetime?.Dispose();fieldChoice=result.Value;choiceLifetime=lease.Value;
            }
            return result.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(result.Error);
        }
        private Result<Unit> Preview(SettingSnapshot item)
        {
            StopMedia();
            string resource=Display(item.EffectiveJson);
            var kind=item.EffectiveResourceKind;
            if(!kind.HasValue && ResourceId.TryParse(resource,out var id))
            {
                var asset=resources.ResolveResource(id,context);
                if(!asset.IsSuccess)return Result<Unit>.Failure(asset.Error);
                kind=asset.Value.Descriptor.Kind;
            }
            if(!kind.HasValue)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少可预览的图像或音频资源。");
            var preview=settings.BeginPreview("AuraTools.Settings",item.Key,resource,context,item.Revision);
            if(!preview.IsSuccess)return Result<Unit>.Failure(preview.Error);
            media=preview.Value;mediaKind=kind.Value;return Refresh();
        }
        private void StopMedia(){if(media!=null){settings.CancelPreview(media.Binding);media=null;}playing=null;playingNative=null;}
        private Result<Unit> Save(SettingSnapshot setting,string? json,ScopeRef? origin=null)
        {
            var current=settings.GetEffectiveSetting(setting.Key,origin??context);
            if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
            if(!scopes.HasLocalPlayer||!displayedPlayer.Equals(scopes.LocalPlayer)||current.Value.TargetId!=setting.TargetId||
                !current.Value.DeclarationRevision.Equals(setting.DeclarationRevision)||!current.Value.Revision.Equals(setting.Revision))
            {status="设置或玩家已更新，请重新确认。";Refresh();return Result<Unit>.Failure(CoreErrorCode.StaleRevision,status);}
            if(setting.Writer==SettingWriter.Host&&!scopes.IsAuthority)return PrepareSharedField(setting,json);
            return Write("Override",tx=>json==null?settings.ClearPlayerOverride(tx,setting.Key,setting.Revision):
                settings.SetPlayerOverride(tx,setting.Key,setting.Revision,json),origin);
        }
        private Result<Unit> Write(string kind,Func<IStagingContext,Result<StepId>> stage,ScopeRef? origin=null)
        {
            var start=operations.BeginOperation(new OperationRequest(origin??context,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools."+kind));
            if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
            var tx=start.Value.Transaction!;
            var step=stage(tx);
            if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(step.Error);}
            var committed=operations.Commit(tx);
            if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
            if(committed.Value.Status!=OperationStatus.Committed)return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,
                "操作"+committed.Value.Operation+"尚未提交，状态 "+committed.Value.Status+"。"+committed.Value.Reason);
            diagnostics?.Emit("settings.saved",new LogContext(tx.Scope,tx.Operation),("preset",kind=="Preset"));
            status="已保存";return Refresh();
        }
        private Result<Unit> PresetAction(string key)
        {
            if(detailId!="page:shared"&&!tools.On(context,"Presets"))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"预设库已停用。");
            if(key=="ChoosePreset")
            {
                if(picker==null)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"当前不能选择本机文档。");
                if(fileChoice!=null)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请完成当前选择。");
                var request=picker.ChooseJson(context,selection=>{
                    fileChoice=null;
                    if(!selection.IsSuccess)status=selection.Error.Message;
                    else {var shown=PresentPreset(selection.Value.Json,selection.Value.Name);if(!shown.IsSuccess)status=shown.Error.Message;}
                    Refresh();
                });
                if(!request.IsSuccess)return Result<Unit>.Failure(request.Error);
                fileChoice=request.Value;return Result<Unit>.Success(Unit.Value);
            }
            if(key=="SavePreset")
            {
                var list=settings.ListSettings(context);if(!list.IsSuccess)return Result<Unit>.Failure(list.Error);
                var data=settings.ExportPreset(list.Value.Where(s=>s.DeclarationAvailable).Select(s=>s.Key),context);
                if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
                var result=presets.Save(presetName,data.Value,context);if(!result.IsSuccess)return result;
                status="已保存预设 "+presetName;return Refresh();
            }
            if(key=="LoadPreset")
            {
                var saved=presets.Load(presetName);if(!saved.IsSuccess)return Result<Unit>.Failure(saved.Error);
                return PresentPreset(saved.Value,presetName);
            }
            if(key=="RetryShared"&&previewPlan!=null&&sharedIntent!=null&&sharedTicket!=null)return SendShared(previewPlan,submittedFields,sharedIntent);
            if(key=="ReplanShared"&&previewPlan!=null&&rejectedFields.Length>0)
            {
                var original=requestedField;
                if(original==null)
                {
                    if(frozenSource==null)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原预设已关闭。");
                    var parsed=legacy.Read(frozenSource,context);if(!parsed.IsSuccess)return Result<Unit>.Failure(parsed.Error);
                    imported=parsed.Value;original=parsed.Value.Data;
                }
                var fresh=settings.PlanPresetImport(original,context);if(!fresh.IsSuccess)return Result<Unit>.Failure(fresh.Error);
                foreach(var row in previewPlan.Rows.Where(r=>r.Writer==SettingWriter.Host))selectedPreset.Remove(row.Key);
                previewPlan.Dispose();previewPlan=fresh.Value;
                foreach(var row in previewPlan.Rows.Where(r=>r.RequiresHostRequest&&r.Blocked==null&&rejectedFields.Contains(r.Key)))selectedPreset.Add(row.Key);
                rejectedFields=Array.Empty<string>();groupResults[SettingWriter.Host]="已重新预览共享组";return Refresh();
            }
            if(previewPlan==null || !key.StartsWith("Apply/",StringComparison.Ordinal)||!Enum.TryParse<SettingWriter>(key.Substring("Apply/".Length),out var writer))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请先预览预设。");
            var selected=previewPlan.Rows.Where(r=>r.Writer==writer&&r.Blocked==null&&selectedPreset.Contains(r.Key)).Select(r=>r.Key).ToArray();
            if(writer==SettingWriter.Host&&previewPlan.Rows.Any(r=>r.RequiresHostRequest&&selected.Contains(r.Key)))
                return SendShared(previewPlan,selected,Guid.NewGuid().ToString("N"));
            var apply=Write("Preset",tx=>settings.ApplyPreset(tx,previewPlan.Ref,new PresetGroupSelection(writer,selected)));
            if(apply.IsSuccess){foreach(var id in selected)selectedPreset.Remove(id);status=writer==SettingWriter.Personal?"个人设置已应用":"主机共享设置已应用";}
            groupResults[writer]=apply.IsSuccess?status:apply.Error.Message;
            Refresh();
            return apply;
        }
        private Result<Unit> PresentPreset(string json,string displayName)
        {
            var parsed=legacy.Read(json,context);if(!parsed.IsSuccess)return Result<Unit>.Failure(parsed.Error);
            var candidate=settings.PlanPresetImport(parsed.Value.Data,context);if(!candidate.IsSuccess)return Result<Unit>.Failure(candidate.Error);
            ResetPlan();previewPlan=candidate.Value;frozenSource=json;frozenSourceName=displayName;imported=parsed.Value;
            foreach(var row in previewPlan.Rows.Where(r=>r.Writer.HasValue&&r.Blocked==null))selectedPreset.Add(row.Key);
            status="";return Refresh();
        }
        private Result<Unit> SendShared(PresetPlan plan,string[] keys,string intent)
        {
            if(network==null)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"联机指令服务未启用。");
            var result=settings.RequestSharedPreset(plan.Ref,new PresetGroupSelection(SettingWriter.Host,keys),intent);
            if(!result.IsSuccess){groupResults[SettingWriter.Host]=result.Error.Message;Refresh();return Result<Unit>.Failure(result.Error);}
            sharedWatch?.Dispose();sharedWatch=null;sharedTicket=result.Value;sharedIntent=intent;submittedFields=keys;
            var observer=network.ObserveNetworkResult(result.Value,receipt=>{
                if(!ReferenceEquals(previewPlan,plan))return;
                if(receipt.Status==OperationStatus.Accepted)groupResults[SettingWriter.Host]="等待主机核验";
                else
                {
                    groupResults[SettingWriter.Host]=DescribeShared(receipt);
                    if(receipt.Status==OperationStatus.Committed)foreach(string id in keys)selectedPreset.Remove(id);
                    rejectedFields=receipt.Status==OperationStatus.Committed?Array.Empty<string>():keys;
                    sharedTicket=null;sharedIntent=null;submittedFields=Array.Empty<string>();sharedWatch?.Dispose();sharedWatch=null;
                }
                if(open)Refresh();
            });
            if(!observer.IsSuccess)return Result<Unit>.Failure(observer.Error);
            if(sharedTicket==null)observer.Value.Dispose();else sharedWatch=observer.Value;
            return Result<Unit>.Success(Unit.Value);
        }
        [DataContract] private sealed class HostResult
        {
            [DataMember(Name="rows")] internal List<HostField>? Rows { get; set; }
        }
        [DataContract] private sealed class HostField
        {
            [DataMember(Name="key")] internal string? Key { get; set; }
            [DataMember(Name="revision")] internal long Revision { get; set; }
            [DataMember(Name="effectiveJson")] internal string? Effective { get; set; }
        }
        private static string DescribeShared(NetworkActionReceipt receipt)
        {
            if(receipt.Status!=OperationStatus.Committed)
                return (receipt.Error?.Message??receipt.Status.ToString())+
                    (receipt.Error?.CurrentRevision is long rev?"　主机当前修订 "+rev+"，请重新预览。":"");
            try
            {
                using var buffer=new MemoryStream(Encoding.UTF8.GetBytes(receipt.ResultJson??"{}"));
                var read=(HostResult?)new DataContractJsonSerializer(typeof(HostResult)).ReadObject(buffer);
                return "主机已应用　"+string.Join("，",read?.Rows?.Select(r=>r.Key+" = "+Display(r.Effective)+"（修订 "+r.Revision+"）")??Array.Empty<string>());
            }
            catch(SerializationException){return "主机已应用　"+receipt.Operation?.Value;}
        }
        private void ResetPlan()
        {
            sharedWatch?.Dispose();sharedWatch=null;sharedTicket=null;sharedIntent=null;submittedFields=Array.Empty<string>();rejectedFields=Array.Empty<string>();
            fileChoice?.Dispose();fileChoice=null;imported=null;frozenSource=null;requestedField=null;frozenSourceName="";
            groupResults.Clear();previewPlan?.Dispose();previewPlan=null;selectedPreset.Clear();
        }
        private static string Quote(string text)
        {
            using var buffer=new MemoryStream();new DataContractJsonSerializer(typeof(string)).WriteObject(buffer,text);
            return Encoding.UTF8.GetString(buffer.ToArray());
        }
        private static string Display(string? json)
        {
            if(json==null||json=="null")return "—";
            if(!json.StartsWith("\"",StringComparison.Ordinal))return json;
            using var buffer=new MemoryStream(Encoding.UTF8.GetBytes(json));return (string?)new DataContractJsonSerializer(typeof(string)).ReadObject(buffer)??"";
        }
        private void Close(){open=false;lifecycleWatch?.Dispose();lifecycleWatch=null;subscription?.Dispose();subscription=null;
            StopMedia();ResetPlan();context=runtime;chosenContext=null;}
        public void Dispose(){menuWatch?.Dispose();menuWatch=null;LeaveHome(true);CloseInspection();Close();}
    }
}
