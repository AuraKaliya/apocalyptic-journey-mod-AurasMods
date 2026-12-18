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
        private readonly IPresentationApi presentation;
        private readonly IScopeLifecycle scopes;
        private readonly IOperationApi operations;
        private readonly INetworkActionApi? network;
        private readonly PresetFiles presets;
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
        private OwnerRef? displayedPlayer;
        private bool open;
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
            picker=session.GetService<ISystemFileApi>().Value as IPlayerJsonFiles;
            settings=session.GetService<ISettingsApi>().Value;views=session.GetService<IViewApi>().Value;
            choices=session.GetService<IChoiceApi>().Value;content=session.GetService<IContentApi>().Value;
            resources=session.GetService<IResourceApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;
            presentation=session.GetService<IPresentationApi>().Value;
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
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.SettingsTheme,GuiWindowKind.Inspector,"Close"),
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
            readOnly=lease.Value;inspected=request;inspectorQuery="";inspectionPage=0;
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
            ReadOpeningSummary?.Invoke();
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
            subscription?.Dispose();subscription=null;editGeneration++;searchSession++;LeaveDetail();status="";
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
            var items=new List<ViewComponent>();
            Sources(items,inspected.Value,inspectorQuery,true);
            var header=new ViewComponent("Heading",ComponentKind.Column,children:new[]{GuiControls.Heading("Title","来源查询"),items[0]});
            return GuiControls.Detail("Panel",GuiDetailLayout.Records,header,GuiControls.List("Body",items.Skip(1)),GuiControls.Primary("Close","返回选择"));
        }
        private int sourcePage,inspectionPage;
        private void Sources(List<ViewComponent> items,ScopeRef sourceScope,string query,bool inspecting=false)
        {
            items.Add(GuiControls.Search("Search",query,"搜索卡牌或素材"));
            var matches=new List<(string Key,string Name,string Provider)>();
            if(query.Length>0)
            {
                var cards=content.GetCardTable(new ContentQuery(sourceScope,ContentKind.Card,visible:true));
                if(!cards.IsSuccess)items.Add(Label("CardsError",cards.Error.Message));
                else foreach(var card in cards.Value.Rows.Where(c=>c.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||
                    (c.NativeId??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0))
                    matches.Add(("Card/"+card.Id,card.Name,card.Id.Provider.Value=="Game"?"游戏本体":card.Id.Provider.Value));
            }
            var visible=settings.GetEffectiveSetting("AuraTools/ListPublishedResources",sourceScope);
            if(visible.IsSuccess&&visible.Value.EffectiveJson=="true")
            {
                var manifest=resources.GetPublishedManifest(sourceScope);
                if(manifest.IsSuccess)foreach(var entry in manifest.Value.Entries)
                {
                    string title=GuiControls.ResourceTitle(entry,language);var id=entry.Identity.Id;
                    if(query.Length>0&&title.IndexOf(query,StringComparison.OrdinalIgnoreCase)<0&&
                        id.ToString().IndexOf(query,StringComparison.OrdinalIgnoreCase)<0)continue;
                    matches.Add(("Resource/"+id,title,id.Provider.Value+" · "+entry.Identity.Version));
                }
            }
            if(matches.Count==0){items.Add(Label("FindCard",query.Length==0?"输入名称查看卡牌来源。":"没有匹配的内容。"));return;}
            const int pageSize=14;
            int count=(matches.Count+pageSize-1)/pageSize;
            int at=Math.Clamp(inspecting?inspectionPage:sourcePage,0,count-1);
            if(inspecting)inspectionPage=at;else sourcePage=at;
            foreach(var item in matches.Skip(at*pageSize).Take(pageSize))
                items.Add(GuiControls.TableRow(item.Key,Label("Title/"+item.Key,item.Name),Label("From/"+item.Key,item.Provider)));
            if(count>1)items.Add(GuiControls.TableRow("SourcePages",Button("PrevSource","上页",at>0),
                Label("SourcePage",(at+1)+" / "+count),Button("NextSource","下页",at+1<count)));
        }
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(ctx.View.LocalId=="SourceInspector")
            {
                if(readOnly==null)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"来源查询已关闭。");
                if(action.Key=="Close")CloseInspection();
                else if(action.Key=="Search"){inspectionPage=0;inspectorQuery=action.Value?.Trim()??"";}
                else if(action.Key is "PrevSource" or "NextSource")inspectionPage+=action.Key=="PrevSource"?-1:1;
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
            if(key=="Search"){sourcePage=0;query=value?.Trim()??"";return Refresh();}
            if(detailId=="page:sources"&&key is ("PrevSource" or "NextSource"))
            {sourcePage+=key=="PrevSource"?-1:1;return Refresh();}
            if(readOnly!=null)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前是只读浏览。");
            if(key.StartsWith("Pick/",StringComparison.Ordinal))
            {
                string id=key.Substring(5);
                if(previewPlan==null || !previewPlan.Rows.Any(row=>row.Key==id&&row.Blocked==null))
                    return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"此预设字段不可选。");
                if(!selectedPreset.Remove(id))selectedPreset.Add(id);
                return Refresh();
            }
            if(key=="ChoosePreset"||key=="RetryShared"||key=="ReplanShared"||key.StartsWith("Apply/",StringComparison.Ordinal))return PresetAction(key);
            if(detailId=="page:presets")return PresetLibraryAction(key,value);
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知设置操作。");
        }
        private Result<Unit> EditField(string command,SettingSnapshot setting,string? value)
        {
            switch(command)
            {
                case "Reset":return IsRetentionLimit(setting)?ConfirmRetention(setting,null):
                    IsMediaMap(setting.Key)?ConfirmMapReset(setting):Save(setting,null);
                case "Toggle":return Save(setting,setting.EffectiveJson=="true"?"false":"true");
                case "Option0":
                case "Option1":
                case "Option2":
                    string choice=setting.Choices[command[6]-'0'];
                    return Save(setting,setting.Kind==SettingValueKind.Text?Quote(choice):choice);
                case "Select":return setting.Kind==SettingValueKind.Resource?OpenResources(setting):Choose(setting);
                case "Preview":return PreviewCurrent(setting);
                case "Decrease":case "Increase":case "Unlimited":
                case "Edit" when BoundedInteger(setting):return ChangeNumber(setting,command,value);
                case "Edit":return Save(setting,setting.Kind==SettingValueKind.Text?Quote(value??""):value);
                default:return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知设置操作。");
            }
        }
        private Result<Unit> Choose(SettingSnapshot item)
        {
            var options=item.Choices.Select(v=>new ChoiceOption(v,ChoiceTitle(item,v))).ToArray();
            if(options.Length==0)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的选项。");
            var origin=context;long editor=editGeneration;
            return RequestFieldChoice(new ChoiceRequest("Select/"+item.Key,origin,MenuText(item.Title),options),choice=>
                open&&homeVisible&&editGeneration==editor&&context.Equals(origin)&&displayedPlayer.Equals(scopes.LocalPlayer)?
                    Save(item,item.Kind==SettingValueKind.Text?Quote(choice):choice,origin):
                    Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"设置页面已关闭。"));
        }
        private Result<Unit> RequestFieldChoice(ChoiceRequest request,Func<string,Result<Unit>> submit)
        {
            var result=choices.Request(request,submit);
            if(result.IsSuccess)
            {
                var lease=((IChoiceViewLifetime)choices).TrackChoice(result.Value);
                if(!lease.IsSuccess){choices.Cancel(result.Value);return Result<Unit>.Failure(lease.Error);}
                choiceLifetime?.Dispose();fieldChoice=result.Value;choiceLifetime=lease.Value;
            }
            return result.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(result.Error);
        }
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
            // Settings controls already confirm the change in place. A notice in the list would move the clicked row.
            status=kind=="Preset"?T("已保存","已儲存","Saved","保存しました"):"";
            return Refresh();
        }
        private Result<Unit> PresetAction(string key)
        {
            if(detailId!="page:shared"&&!tools.On(context,"Presets"))return PresetFailure(CoreErrorCode.SourceUnavailable,DisabledPresets);
            if(key=="ChoosePreset")
            {
                if(picker==null)return PresetFailure(CoreErrorCode.CapabilityUnavailable);
                if(fileChoice!=null||sharedTicket!=null)return PresetFailure(CoreErrorCode.Conflict);
                var origin=context;var owner=displayedPlayer;long editor=editGeneration;var detail=detailId;
                var request=picker.ChooseJson(context,selection=>{
                    fileChoice=null;
                    if(!open||!homeVisible||detailId!=detail||!context.Equals(origin)||editor!=editGeneration||
                        !scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer)||!tools.On(origin,"Presets"))return;
                    if(!selection.IsSuccess)status=selection.Error.Message=="已取消选择。"?"":PresetError(selection.Error.Code);
                    else
                    {
                        var shown=PresentPreset(selection.Value.Json,selection.Value.Name);
                        if(!shown.IsSuccess)status=PresetError(shown.Error.Code);
                    }
                    Refresh();
                });
                if(!request.IsSuccess)return PresetFailure(request.Error.Code);
                fileChoice=request.Value;return Refresh();
            }
            if(key=="RetryShared"&&previewPlan!=null&&sharedIntent!=null&&sharedTicket!=null)return SendShared(previewPlan,submittedFields,sharedIntent);
            // 重发沿用原申请。新的提交和重新预览只认载入时选定的文件。
            if(previewSource!=null)
            {
                var check=presets.Verify(context,previewSource);
                if(!check.IsSuccess)return PresetFailure(check.Error.Code);
            }
            if(key=="ReplanShared"&&previewPlan!=null&&rejectedFields.Length>0)
            {
                var original=requestedField;
                if(original==null)
                {
                    if(frozenSource==null)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原预设已关闭。");
                    var parsed=PresetReader.Read(frozenSource);if(!parsed.IsSuccess)return PresetFailure(parsed.Error.Code);
                    imported=parsed.Value;original=parsed.Value.Data;
                }
                var fresh=settings.PlanPresetImport(original,context);if(!fresh.IsSuccess)return PresetFailure(fresh.Error.Code,ApplyError(fresh.Error.Code));
                previewPlan.Dispose();previewPlan=fresh.Value;
                RefreshPreviewChanges(fresh.Value,true);
                rejectedFields=Array.Empty<string>();groupResults[SettingWriter.Host]=T("已更新预览","已更新預覽","Preview updated","プレビューを更新しました");return Refresh();
            }
            if(previewPlan==null || !key.StartsWith("Apply/",StringComparison.Ordinal)||!Enum.TryParse<SettingWriter>(key.Substring("Apply/".Length),out var writer))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请先预览预设。");
            var selected=previewPlan.Rows.Where(r=>r.Writer==writer&&r.Blocked==null&&selectedPreset.Contains(r.Key)).Select(r=>r.Key).ToArray();
            if(!PreviewResourcesCurrent(selected))return PresetFailure(CoreErrorCode.StaleRevision,
                T("选中的资源有变动，请重新预览。","選取的資源有變動，請重新預覽。","Selected assets changed. Review the preset again.","選んだ素材が変更されました。もう一度確認してください。"));
            if(writer==SettingWriter.Host&&previewPlan.Rows.Any(r=>r.RequiresHostRequest&&selected.Contains(r.Key)))
                return SendShared(previewPlan,selected,Guid.NewGuid().ToString("N"));
            var apply=Write("Preset",tx=>settings.ApplyPreset(tx,previewPlan.Ref,new PresetGroupSelection(writer,selected)));
            if(apply.IsSuccess)
            {
                foreach(var id in selected){selectedPreset.Remove(id);appliedPreset.Add(id);}
                status="";
                groupResults[writer]=T("已应用","已套用","Applied","適用しました")+" · "+previewPlan.Rows.Count(r=>r.Writer==writer&&appliedPreset.Contains(r.Key));
            }
            else groupResults[writer]=ApplyError(apply.Error.Code);
            Refresh();
            return apply.IsSuccess?apply:Result<Unit>.Failure(apply.Error.Code,groupResults[writer]);
        }
        private Result<Unit> PresentPreset(string json,string displayName,SystemFileEntry? source=null)
        {
            var parsed=PresetReader.Read(json);if(!parsed.IsSuccess)return Result<Unit>.Failure(parsed.Error);
            var candidate=settings.PlanPresetImport(parsed.Value.Data,context);if(!candidate.IsSuccess)return Result<Unit>.Failure(candidate.Error);
            ResetPlan();previewPlan=candidate.Value;frozenSource=json;frozenSourceName=displayName;imported=parsed.Value;
            previewSource=source;
            RefreshPreviewChanges(candidate.Value);
            return ShowPresetPage(PresetPage.Preview);
        }
        private void RefreshPreviewChanges(PresetPlan plan,bool replan=false)
        {
            // 重新预览时，主机已采纳的值退出差异；新出现的差异留给玩家选择。
            var prior=replan?new HashSet<string>(selectedPreset,StringComparer.Ordinal):null;
            selectedPreset.Clear();previewChanges.Clear();presetFocus="";
            var current=settingsSnapshot.ToDictionary(s=>s.Key,StringComparer.Ordinal);
            foreach(var row in plan.Rows)
            {
                if(appliedPreset.Contains(row.Key))continue;
                if(row.Blocked==null&&current.TryGetValue(row.Key,out var field)&&field.PlayerJson==row.ProposedJson)continue;
                previewChanges.Add(row.Key);
                if(!row.Writer.HasValue||row.Blocked!=null)continue;
                if(prior==null||(row.Writer==SettingWriter.Host?rejectedFields.Contains(row.Key):prior.Contains(row.Key)))
                    selectedPreset.Add(row.Key);
            }
            CollectPreviewNames(plan,current);
            FreezePreviewResources(plan,current,replan);
        }
        private Result<Unit> SendShared(PresetPlan plan,string[] keys,string intent)
        {
            if(network==null)return PresetFailure(CoreErrorCode.CapabilityUnavailable,T("无法连接主机。","無法連線至主機。","Host unavailable.","ホストに接続できません。"));
            var result=settings.RequestSharedPreset(plan.Ref,new PresetGroupSelection(SettingWriter.Host,keys),intent);
            if(!result.IsSuccess)
            {
                var message=ApplyError(result.Error.Code);groupResults[SettingWriter.Host]=message;Refresh();
                return Result<Unit>.Failure(result.Error.Code,message);
            }
            sharedWatch?.Dispose();sharedWatch=null;sharedTicket=result.Value;sharedIntent=intent;submittedFields=keys;
            var observer=network.ObserveNetworkResult(result.Value,receipt=>{
                if(!ReferenceEquals(previewPlan,plan)||!ReferenceEquals(sharedTicket,result.Value))return;
                if(receipt.Status==OperationStatus.Accepted)groupResults[SettingWriter.Host]=T("等待主机确认","等待主機確認","Waiting for host","ホストの確認待ち");
                else
                {
                    groupResults[SettingWriter.Host]=DescribeShared(receipt);
                    if(receipt.Status==OperationStatus.Committed)foreach(string id in keys){selectedPreset.Remove(id);appliedPreset.Add(id);}
                    rejectedFields=receipt.Status==OperationStatus.Committed?Array.Empty<string>():keys;
                    sharedTicket=null;sharedIntent=null;submittedFields=Array.Empty<string>();sharedWatch?.Dispose();sharedWatch=null;
                }
                if(open)Refresh();
            });
            if(!observer.IsSuccess)return PresetFailure(observer.Error.Code,ApplyError(observer.Error.Code));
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
            [DataMember(Name="effectiveJson")] internal string? Effective { get; set; }
        }
        private string DescribeShared(NetworkActionReceipt receipt)
        {
            if(receipt.Status!=OperationStatus.Committed)return ApplyError(receipt.Error?.Code??CoreErrorCode.Conflict);
            string applied=T("主机已应用","主機已套用","Applied by host","ホストが適用しました");
            try
            {
                using var buffer=new MemoryStream(Encoding.UTF8.GetBytes(receipt.ResultJson??"{}"));
                var read=(HostResult?)new DataContractJsonSerializer(typeof(HostResult)).ReadObject(buffer);
                if(read?.Rows==null)return applied;
                return applied+"  "+string.Join(" · ",read.Rows.Where(r=>r.Key!=null&&submittedFields.Contains(r.Key))
                    .Select(r=>SettingTitle(r.Key!)+" "+SettingValue(r.Key!,r.Effective)));
            }
            catch(SerializationException){return applied;}
        }
        private void ResetPlan()
        {
            sharedWatch?.Dispose();sharedWatch=null;sharedTicket=null;sharedIntent=null;submittedFields=Array.Empty<string>();rejectedFields=Array.Empty<string>();
            fileChoice?.Dispose();fileChoice=null;imported=null;frozenSource=null;requestedField=null;frozenSourceName="";
            previewResources.Clear();
            retiredPreview=false;previewSource=null;previewNames.Clear();previewChanges.Clear();appliedPreset.Clear();groupResults.Clear();previewPlan?.Dispose();previewPlan=null;selectedPreset.Clear();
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
