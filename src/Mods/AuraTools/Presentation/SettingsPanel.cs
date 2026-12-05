using System;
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
    internal sealed class SettingsPanel : IDisposable
    {
        private enum Page { Settings,Sources,Presets }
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
        private IDisposable? readOnly;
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
        private Page page;
        private bool open;
        private string presetName="Default";
        private string status="";
        private string query="";

        private readonly ToolPreferences tools;
        internal SettingsPanel(ICoreSession session,ToolPreferences tools)
        {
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
            var main=views.RegisterView(new ViewDefinition("SettingsPanel","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.18f,.12f,.82f,.88f)),capturesInput:true),Render,Click);
            if(!main.IsSuccess)return Result<Unit>.Failure(main.Error);
            panel=main.Value;
            foreach(var location in new[]{ViewSurface.Menu,ViewSurface.Settings,ViewSurface.Codex,ViewSurface.Lobby})
            {
                var bounds=location==ViewSurface.Lobby?new ViewRect(.49f,.025f,.73f,.085f):new ViewRect(.79f,.025f,.98f,.085f);
                var launcher=views.RegisterView(new ViewDefinition("Open"+location,"1",ScopeKind.Runtime,new MountSpec(location,
                    bounds)),_=>Button("Open","MOD 设置与来源"),(_,__)=>Open(Page.Settings));
                if(!launcher.IsSuccess)return Result<Unit>.Failure(launcher.Error);
            }
            var inspector=choices.RegisterInspector("Sources","查看来源",request=>Open(Page.Sources,request));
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
        private Result<Unit> Open(Page selected,ScopeRef? request=null)
        {
            var actual=request.HasValue?Result<ScopeRef>.Success(request.Value):CurrentScene();
            if(!actual.IsSuccess)return Result<Unit>.Failure(actual.Error);
            if(readOnly==null && choices.HasPendingInput)
            {
                var pause=choices.OpenReadOnly(actual.Value);
                if(!pause.IsSuccess)return Result<Unit>.Failure(pause.Error);
                readOnly=pause.Value;inspected=actual.Value;selected=Page.Sources;
            }
            open=true;page=readOnly==null?selected:Page.Sources;status="";
            var linked=BindContext(inspected??actual.Value);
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
            subscription?.Dispose();subscription=null;StopMedia();ResetPlan();
            context=next;displayedPlayer=scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null;
            var watch=settings.ObserveSettings(context,_=>OnSettingsChanged());
            if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
            subscription=watch.Value;return Result<Unit>.Success(Unit.Value);
        }
        private void OnScopeChanged(ScopeChange change)
        {
            if(!open)return;
            if(inspected.HasValue)
            {
                if(change.Kind==ScopeChangeKind.Closed&&change.Scope.Equals(inspected.Value)){Close();Refresh();}
                return;
            }
            if(change.Scope.Kind!=ScopeKind.Battle&&change.Scope.Kind!=ScopeKind.Adventure&&change.Scope.Kind!=ScopeKind.Lobby)return;
            var current=CurrentScene();
            if(current.IsSuccess){var result=BindContext(current.Value);if(!result.IsSuccess)status=result.Error.Message;}
            else status=current.Error.Message;
        }
        private void OnSettingsChanged()
        {
            var player=scopes.HasLocalPlayer?scopes.LocalPlayer:(OwnerRef?)null;
            if(!Nullable.Equals(player,displayedPlayer))
            {
                displayedPlayer=player;ResetPlan();StopMedia();status="";
            }
            if(open)Refresh();
        }
        private Result<Unit> Refresh()=>panel==null ? Result<Unit>.Success(Unit.Value) : views.Refresh(panel);
        private static ViewComponent Button(string key,string text,bool enabled=true)=>new ViewComponent(key,ComponentKind.Button,text,enabled:enabled);
        private static ViewComponent Label(string key,string text)=>new ViewComponent(key,ComponentKind.Text,text);
        private static ViewComponent Row(string key,params ViewComponent[] children)=>new ViewComponent(key,ComponentKind.Row,children:children);
        private ViewComponent Render(ViewContext ctx)
        {
            if(!open)return new ViewComponent("Panel",ComponentKind.Hidden);
            var rows=new List<ViewComponent>();
            var tabs=new List<ViewComponent>();
            if(readOnly==null)tabs.Add(Button("Settings","设置",page!=Page.Settings));
            tabs.Add(Button("Sources","来源",page!=Page.Sources));
            if(readOnly==null&&tools.On(context,"Presets"))tabs.Add(Button("Presets","预设",page!=Page.Presets));
            tabs.Add(Button("Close","关闭"));
            rows.Add(new ViewComponent("Tabs",ComponentKind.Row,children:tabs));
            if(readOnly==null)
            {
                var active=SceneScopes();
                if(active.IsSuccess&&active.Value.Count>1)
                    rows.Add(new ViewComponent("Scopes",ComponentKind.Row,children:active.Value.Select(s=>
                        Button("Scope/"+s.Kind,s.Kind switch {ScopeKind.Battle=>"本场战斗",ScopeKind.Adventure=>"当前冒险",ScopeKind.Lobby=>"当前房间",_=>"本次运行"},!s.Equals(context)))));
            }
            if(status.Length>0)rows.Add(Label("Status",status));
            var items=new List<ViewComponent>();
            if(page==Page.Sources)Sources(items);
            else if(page==Page.Settings)Settings(items);
            else Presets(items);
            rows.Add(new ViewComponent("Body",ComponentKind.Scroll,children:items));
            return new ViewComponent("Panel",ComponentKind.Column,children:rows);
        }
        private void Sources(List<ViewComponent> items)
        {
            items.Add(new ViewComponent("Search",ComponentKind.Input,query,accessibleName:"按名称或原生 ID 查找卡牌"));
            var visible=settings.GetEffectiveSetting("AuraTools/ListPublishedResources",context);
            if(visible.IsSuccess&&visible.Value.EffectiveJson=="true")
            {
                var manifest=resources.GetPublishedManifest(context);
                if(manifest.IsSuccess)foreach(var entry in manifest.Value.Entries)
                    items.Add(Label("Resource/"+entry.Identity.Id,entry.Identity.Id+"   "+entry.Identity.Version+"   "+entry.Descriptor.Kind));
            }
            if(query.Length==0){items.Add(Label("FindCard","输入卡名或原生 ID 查看卡牌来源。"));return;}
            var cards=content.GetCardTable(new ContentQuery(context,ContentKind.Card,visible:true));
            if(!cards.IsSuccess){items.Add(Label("CardsError",cards.Error.Message));return;}
            var found=cards.Value.Rows.Where(c=>c.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0 ||
                (c.NativeId??"").IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            if(found.Length==0)items.Add(Label("NoCards","没有匹配的可见卡牌。"));
            foreach(var card in found)items.Add(Label("Card/"+card.Id,card.Name+"   "+card.NativeId+"   "+card.Id.Provider+" · "+card.Source));
        }
        private void Settings(List<ViewComponent> items)
        {
            var list=settings.ListSettings(context);
            if(!list.IsSuccess){items.Add(Label("Error",list.Error.Message));return;}
            if(list.Value.Count==0)items.Add(Label("Empty","当前没有已登记的设置。"));
            foreach(var item in list.Value)
            {
                string name=item.Title+"   "+(item.Writer==SettingWriter.Personal?"本机":"主机")+" · "+item.Key;
                items.Add(Label("Title/"+item.Key,name));
                string values="生效 "+Display(item.EffectiveJson)+"   默认 "+Display(item.DefaultJson);
                if(item.PlayerJson!=null)values+="   已选 "+Display(item.PlayerJson);
                if(!item.DeclarationAvailable || !item.SelectedSourceAvailable)values+="   来源不可用";
                items.Add(Label("Value/"+item.Key,values));
                if(item.Kind==SettingValueKind.Boolean)
                    items.Add(Button("Toggle/"+item.Key,item.EffectiveJson=="true"?"关闭":"启用",item.CanWrite));
                else if(item.Kind==SettingValueKind.Resource)
                {
                    items.Add(Row("Resources/"+item.Key,Button("Select/"+item.Key,"选择资源",item.CanWrite),
                        Button("Preview/"+item.Key,"预览",item.EffectiveJson!=null)));
                }
                else if(item.Choices.Count>0)items.Add(Button("Select/"+item.Key,"选择",item.CanWrite));
                else items.Add(new ViewComponent("Edit/"+item.Key,ComponentKind.Input,Display(item.EffectiveJson),enabled:item.CanWrite,accessibleName:item.Title));
                if(item.PlayerJson!=null)items.Add(Button("Reset/"+item.Key,"恢复默认",item.CanWrite));
            }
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
            items.Add(new ViewComponent("PresetName",ComponentKind.Input,presetName,accessibleName:"预设名称"));
            items.Add(Row("PresetActions",Button("SavePreset","保存当前设置"),Button("LoadPreset","预览预设")));
            items.Add(Button("ChoosePreset","从文件预览旧预设"));
            if(!tools.On(context,"Presets")){items.Add(Label("DisabledPresets","预设库已停用。"));return;}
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
            if(!open)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"设置页已关闭。");
            var key=action.Key;var value=action.Value;
            if(key=="Close"){Close();return Refresh();}
            if(key.StartsWith("Scope/",StringComparison.Ordinal))
            {
                if(readOnly!=null)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"检查面板属于原选择请求。");
                var active=SceneScopes();
                if(!active.IsSuccess)return Result<Unit>.Failure(active.Error);
                var target=active.Value.Where(s=>s.Kind.ToString()==key.Substring(6)).ToArray();
                if(target.Length!=1)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"该作用域已经结束。");
                chosenContext=target[0];var bound=BindContext(target[0]);return bound.IsSuccess?Refresh():bound;
            }
            if(key=="Sources"||key=="Settings"||key=="Presets")
            {
                if(readOnly!=null && key!="Sources")return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前是只读浏览。");
                StopMedia();status="";page=(Page)Enum.Parse(typeof(Page),key);return Refresh();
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
            if(key=="StopPreview"){StopMedia();return Refresh();}
            int slash=key.IndexOf('/');
            if(slash<0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知控件。");
            var item=settings.GetEffectiveSetting(key.Substring(slash+1),context);
            if(!item.IsSuccess)return Result<Unit>.Failure(item.Error);
            var setting=item.Value;
            switch(key.Substring(0,slash))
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
                    .Select(e=>e.Identity.Id.ToString()).Where(id=>item.Choices.Count==0||item.Choices.Contains(id));
            }
            var options=values.Select(v=>new ChoiceOption(v,v)).ToArray();
            if(options.Length==0)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的选项。");
            var origin=context;
            var result=choices.Request(new ChoiceRequest("Select/"+item.Key,origin,item.Title,options),choice=>Save(item,
                item.Kind==SettingValueKind.Text || item.Kind==SettingValueKind.Resource?Quote(choice):choice,origin));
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
        private Result<Unit> Save(SettingSnapshot setting,string? json,ScopeRef? origin=null)=>Write("Override",tx=>json==null?
            settings.ClearPlayerOverride(tx,setting.Key,setting.Revision):settings.SetPlayerOverride(tx,setting.Key,setting.Revision,json),origin);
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
            status="已保存";return Refresh();
        }
        private Result<Unit> PresetAction(string key)
        {
            if(!tools.On(context,"Presets"))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"预设库已停用。");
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
                if(frozenSource==null)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原预设已关闭。");
                var parsed=legacy.Read(frozenSource,context);if(!parsed.IsSuccess)return Result<Unit>.Failure(parsed.Error);
                var fresh=settings.PlanPresetImport(parsed.Value.Data,context);if(!fresh.IsSuccess)return Result<Unit>.Failure(fresh.Error);
                imported=parsed.Value;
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
            fileChoice?.Dispose();fileChoice=null;imported=null;frozenSource=null;frozenSourceName="";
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
        private void Close(){open=false;lifecycleWatch?.Dispose();lifecycleWatch=null;subscription?.Dispose();subscription=null;readOnly?.Dispose();readOnly=null;inspected=null;
            StopMedia();ResetPlan();context=runtime;chosenContext=null;}
        public void Dispose()=>Close();
    }
}
