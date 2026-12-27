using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation
{
    internal sealed partial class MediaPanel:IDisposable
    {
        private readonly IPresentationApi media;private readonly IViewApi views;private readonly IChoiceApi choices;
        private readonly IResourceApi resources;private readonly ISettingsApi settings;
        private readonly IOperationApi ops;private readonly IScopeLifecycle scopes;private readonly ScopeRef runtime;
        private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>(StringComparer.Ordinal);
        private readonly Dictionary<string,(SettingSnapshot Field,string? Value)> preferences=new(StringComparer.Ordinal);
        private readonly List<ViewRegistration> registrations=new List<ViewRegistration>();
        private ViewRegistration? overlay,settingsPanel;
        private IDisposable? dressing;
        private string showDrawer="";
        private ViewRegistration? panel;private ScopeRef? open;private IDisposable? watch,readOnly,playback,recent;
        private IReadOnlyList<PresentationReceipt> roomShows=Array.Empty<PresentationReceipt>();
        private OwnerRef? viewer;private PresentationSlot? slot;private string subject="*",returnRole="",subjectQuery="",message="",active="";
        private int page,subjectPage,subjectGeneration;private bool wait=true;
        private (ScopeRef Scope,PresentationSlot? Slot)? fromSetting;
        internal MediaPanel(ICoreSession session)
        {
            pictures=session.GetService<Aura.Core.Api.Workshop.IWorkshopApi>() is {IsSuccess:true} works?works.Value as IPersonalPictures:null;
            var catalog=session.GetService<IContentApi>();if(catalog.IsSuccess)visualCatalog=catalog.Value;
            media=session.GetService<IPresentationApi>().Value;views=session.GetService<IViewApi>().Value;choices=session.GetService<IChoiceApi>().Value;
            resources=session.GetService<IResourceApi>().Value;settings=session.GetService<ISettingsApi>().Value;
            ops=session.GetService<IOperationApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        }
        internal Result<Unit> Register()
        {
            var preset=settings.RegisterSetting(new SettingSpec("Tools.VisualPreset","个人材质预设",SettingValueKind.Text,"\"\""));
            if(!preset.IsSuccess)return Result<Unit>.Failure(preset.Error);
            presetField=preset.Value;
            if(media is ICardMaterialPresetBinding binding)
            {
                var bound=binding.BindMaterialPreset(presetField);
                if(!bound.IsSuccess)return bound;
            }
            var window=views.RegisterView(new ViewDefinition("MediaSettings","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native),ctx=>panel==settingsPanel?Render(ctx):new ViewComponent("Hidden",ComponentKind.Hidden),Click);
            if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);settingsPanel=panel=window.Value;registrations.Add(panel);
            var layer=views.RegisterView(new ViewDefinition("DressingRoom","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Close"),
                ctx=>panel==overlay?Render(ctx):new ViewComponent("Hidden",ComponentKind.Hidden),Click);
            if(!layer.IsSuccess)return Result<Unit>.Failure(layer.Error);
            overlay=layer.Value;registrations.Add(overlay);
            var drawer=settings.RegisterSetting(new SettingSpec("Tools.DressingRoom","备战显示换装入口",SettingValueKind.Boolean,"true"));
            if(!drawer.IsSuccess)return Result<Unit>.Failure(drawer.Error);
            showDrawer=drawer.Value;
            if(media is IVisualPreferences wardrobe)
            {
                var attached=wardrobe.RegisterDressingRoom(()=>scopes.HasLocalPlayer&&
                    settings.GetEffectiveSetting(showDrawer,runtime) is {IsSuccess:true,Value.EffectiveJson:"true"},role=>{
                    if(open.HasValue)return;
                    panel=overlay;Open(PresentationSlot.RoleSkin);Target(role);views.Refresh(panel);
                });
                if(!attached.IsSuccess)return Result<Unit>.Failure(attached.Error);
                dressing=attached.Value;
            }
            var gui=((IGuiSource)views).Gui;
            foreach(var item in new (string Id,string Title,PresentationSlot? Slot)[]{
                ("Media","全部音画资源",null),
                ("Media.Skin","角色皮肤",PresentationSlot.RoleSkin),
                ("Media.Frame","卡牌视觉",PresentationSlot.CardFrame),
                ("Media.Scenery","战斗场地",PresentationSlot.BattlefieldBackdrop),
                ("Media.Sound","战斗背景音乐",PresentationSlot.BattleMusic),
                ("Media.CardSound","出牌音效",PresentationSlot.CardSound),
                ("Media.Voice","角色语音",PresentationSlot.Voice),
                ("Media.Scene","角色 CG",PresentationSlot.SkillScene),
                ("Media.CardScene","卡牌 CG",PresentationSlot.CardScene)})
            {
                var entry=gui.Register(new GuiEntry(item.Id,item.Title,GuiArea.Settings,_=>{Clear();views.Refresh(panel);},inlineDetail:true,settingsView:"MediaSettings"),
                    _=>{panel=settingsPanel;return Open(item.Slot);});
                if(!entry.IsSuccess)return Result<Unit>.Failure(entry.Error);
            }
            var observing=scopes.Observe(c=>{
                bool ownerLost=open.HasValue&&(!scopes.HasLocalPlayer||!viewer.Equals(scopes.LocalPlayer));
                if(open.HasValue&&(ownerLost||c.Kind==ScopeChangeKind.Closed&&open.Value.Equals(c.Scope)))
                {Clear();if(panel!=null)views.Refresh(panel);}
            });
            if(!observing.IsSuccess)return Result<Unit>.Failure(observing.Error);watch=observing.Value;return Result<Unit>.Success(Unit.Value);
        }
        private ScopeRef Context()
        {
            var a=scopes.Find(ScopeKind.Adventure,runtime,OwnerRef.System);
            if(a.IsSuccess&&a.Value.Count==1)
            {var b=scopes.Find(ScopeKind.Battle,a.Value[0],OwnerRef.System);if(b.IsSuccess&&b.Value.Count==1)return b.Value[0];return a.Value[0];}
            var lobby=scopes.Find(ScopeKind.Lobby,runtime,OwnerRef.System);
            return lobby.IsSuccess&&lobby.Value.Count==1?lobby.Value[0]:runtime;
        }
        private Result<Unit> Open(PresentationSlot? initial)
        {
            Clear();if(!scopes.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先选择本机玩家档案。");
            open=fromSetting?.Scope??Context();viewer=scopes.LocalPlayer;
            var entry=fromSetting?.Slot??initial;
            allMedia=!entry.HasValue;Select(entry);
            if(choices.HasPendingInput){var read=choices.OpenReadOnly(open.Value);if(!read.IsSuccess){Clear();return Result<Unit>.Failure(read.Error);}readOnly=read.Value;}
            var changes=media.ObserveRecent(open.Value,items=>{
                roomShows=items.Where(item=>item.Audience==PresentationAudience.Unified).ToArray();
                if(open.HasValue&&panel!=null)views.Refresh(panel);
            });
            if(changes.IsSuccess)recent=changes.Value;
            return views.Refresh(panel!);
        }
        internal Result<Unit> OpenFromSetting(IGuiSettingsDirectory directory,GuiSettingsTool tool,ScopeRef scope,PresentationSlot? target)
        {
            // OpenTool checks the live registration, owner and availability, and owns the return route.
            fromSetting=(scope,target);
            try{return directory.OpenTool(tool);}
            finally{fromSetting=null;}
        }
        private void Clear()
        {
            readOnly?.Dispose();readOnly=null;recent?.Dispose();recent=null;
            roomShows=Array.Empty<PresentationReceipt>();Select(null);
            wait=true;allMedia=false;open=null;viewer=null;actions.Clear();preferences.Clear();
        }
        private static string Name(PresentationSlot value)=>value switch
        {PresentationSlot.RoleSkin=>"角色皮肤",PresentationSlot.CardArtwork=>"卡面",PresentationSlot.CardFrame=>"卡框",PresentationSlot.BattleMusic=>"战斗音乐",
            PresentationSlot.CardSound=>"出牌音效",PresentationSlot.Voice=>"角色语音",PresentationSlot.SkillScene=>"技能 CG",PresentationSlot.CardScene=>"出牌 CG",
            PresentationSlot.MealScene=>"美餐 CG",PresentationSlot.LowHealthScene=>"低血量 CG",PresentationSlot.ModeCover=>"模式封面",PresentationSlot.ModeHighlight=>"模式选中封面",
            PresentationSlot.BattlefieldBackdrop=>"战斗场地",PresentationSlot.MapNodeArtwork=>"地图节点图",PresentationSlot.BlessingIcon=>"祝福图标",
            PresentationSlot.BuffIcon=>"状态图标",PresentationSlot.EnemyDictionaryIcon=>"敌人图鉴头像",PresentationSlot.CardMaterial=>"卡牌动态材质",
            PresentationSlot.GuiEntryIcon=>"工具栏图标",_=>value.ToString()};
        private static PresentationSlot MasterSwitchSlot(PresentationSlot value)=>value switch
        {
            PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork=>PresentationSlot.CardFrame,
            PresentationSlot.SkillScene or PresentationSlot.MealScene or PresentationSlot.LowHealthScene=>PresentationSlot.SkillScene,
            _=>value
        };
        private static PresentationSlot[] GroupSlots(PresentationSlot value)=>value switch
        {
            PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork=>
                new[]{PresentationSlot.CardFrame,PresentationSlot.CardMaterial,PresentationSlot.CardArtwork},
            PresentationSlot.SkillScene or PresentationSlot.MealScene or PresentationSlot.LowHealthScene=>
                new[]{PresentationSlot.SkillScene,PresentationSlot.MealScene,PresentationSlot.LowHealthScene},
            _=>Array.Empty<PresentationSlot>()
        };
        private string Status(PresentationStatus value)=>value switch
        {
            PresentationStatus.Checking=>T("核对参与端","核對參與端","Checking participants","参加者を確認中"),
            PresentationStatus.Loading=>T("载入中","載入中","Loading","読み込み中"),
            PresentationStatus.Playing=>T("播放中","播放中","Playing","再生中"),
            PresentationStatus.Completed=>T("已完成","已完成","Completed","完了"),
            PresentationStatus.Skipped=>T("已跳过","已跳過","Skipped","スキップ済み"),
            _=>T("已中断","已中斷","Interrupted","中断")
        };
        private bool allMedia,skinEditor,showOptions;
        private int optionGeneration;
        private string optionQuery="";
        private PresentationOption? pendingOption,backupOption;
        private string language="zh-CN";
        private string T(string zh,string tw,string en,string ja)=>new GuiText(zh,tw,en,ja).Resolve(language);
        private string Unavailable=>T("来源不可用","來源無法使用","Source unavailable","提供元が見つかりません");
        private string General=>T("通用","通用","General","共通");
        private string GeneralSkin=>T("通用外观","通用外觀","General appearance","共通の外観");
        private string Original=>T("原版","原版","Original","標準");
        private static ViewComponent Stack(string key,IEnumerable<ViewComponent> rows)=>new(key,ComponentKind.Column,children:rows);
        private bool CanEdit=>readOnly==null&&!choices.HasPendingInput;

        private void StopAudition()
        {
            playback?.Dispose();playback=null;
            var prior=active;active="";
            if(prior.Length!=0&&open.HasValue&&scopes.HasLocalPlayer&&viewer.Equals(scopes.LocalPlayer))
                media.StopPresentation(prior);
        }

        private void ResetPending()
        {
            StopAudition();
            selectors.Close();skinSource="";skinQuery="";skinPage=0;
            optionGeneration++;page=0;locateMedia=true;optionQuery=message="";
            pendingOption=backupOption=null;showOptions=false;
        }

        private void Select(PresentationSlot? next)
        {
            ReleaseVisuals();
            ResetPending();
            skinEditor=false;
            slot=next==PresentationSlot.RouteStory?null:next;
            subjectPage=0;subjectGeneration++;subject="*";subjectQuery=returnRole="";
        }

        private void Target(string id)
        {
            ResetPending();
            subject=id;
            skinEditor=slot==PresentationSlot.RoleSkin;
            if(skinEditor)ResetSkinView();
        }

        private ViewComponent Button(string key,string title,Action act,bool enabled=true,bool primary=false)
        {
            if(enabled)actions[key]=_=>act();
            return primary?GuiControls.Primary(key,title,enabled):GuiControls.Action(key,title,enabled);
        }

        private string Caption(PresentationOption option,bool withSource=true)
        {
            if(option.Title!=option.Resource&&option.Title!=option.Id&&!string.IsNullOrWhiteSpace(option.Title))return option.Title;
            if(!ResourceId.TryParse(option.Resource,out var id))return Unavailable;
            var actual=resources.ResolveResource(id,open!.Value);
            return actual.IsSuccess?GuiControls.ResourceTitle(actual.Value,language)+(withSource?" · "+id.Provider.Value:""):Unavailable;
        }

        private string CurrentName(PresentationChoices state)
        {
            var match=state.Options.FirstOrDefault(o=>o.Id==state.Effective&&o.Available);
            return match!=null?Caption(match,slot!=PresentationSlot.RoleSkin):Original;
        }

        private static bool Same(PresentationOption? actual,PresentationOption? pinned)=>actual?.MatchesSource(pinned)==true;

        private string ModuleTitle(PresentationSlot value)=>MasterSwitchSlot(value) switch
        {
            PresentationSlot.BattlefieldBackdrop=>T("战斗场地","戰鬥場地","Battlefield","戦闘背景"),
            PresentationSlot.CardFrame=>T("卡牌视觉","卡牌視覺","Card visuals","カードの外観"),
            PresentationSlot.SkillScene=>T("角色 CG","角色 CG","Character CG","キャラクター CG"),
            PresentationSlot.CardScene=>T("卡牌 CG","卡牌 CG","Card CG","カード CG"),
            PresentationSlot.RoleSkin=>T("角色皮肤","角色皮膚","Character skins","キャラクタースキン"),
            PresentationSlot.Voice=>T("角色语音","角色語音","Character voices","キャラクターボイス"),
            PresentationSlot.BattleMusic=>T("战斗背景音乐","戰鬥背景音樂","Battle music","戦闘 BGM"),
            PresentationSlot.CardSound=>T("出牌音效","出牌音效","Card sounds","カード効果音"),
            _=>Name(value)
        };

        private ViewComponent Render(ViewContext ctx)
        {
            if(!open.HasValue||!scopes.HasLocalPlayer||!viewer.Equals(scopes.LocalPlayer))return new ViewComponent("Hidden",ComponentKind.Hidden);
            selectors.BeginFrame();
            try{return RenderCurrent(ctx,open.Value);}
            finally{selectors.EndFrame();}
        }
        private ViewComponent RenderCurrent(ViewContext ctx,ScopeRef scope)
        {
            actions.Clear();preferences.Clear(); language=ctx.Language;
            if(slot is PresentationSlot.CardFrame or PresentationSlot.CardArtwork or PresentationSlot.CardMaterial)return CardWindow(scope);
            if(slot==PresentationSlot.BattlefieldBackdrop)return FieldWindow(scope);
            if(slot is {} channel&&IsPlaybackPage(channel))return PlaybackWindow(scope,channel);
            if(slot==PresentationSlot.RoleSkin&&skinEditor&&subject!="*")return SkinWindow(scope);
            var header=new List<ViewComponent>();
            var footer=new List<ViewComponent>();
            var layout=GuiDetailLayout.Resources;
            ViewComponent body;
            string title;
            ViewComponent? back=null;
            if(slot is {} section)
            {
                var subjects=Subjects(scope,section);
                title=ModuleTitle(section);
                if(skinEditor)
                {
                    back=Button("Back",T("角色列表","角色列表","Characters","キャラクター一覧"),()=>{
                        returnRole=subject;ResetPending();skinEditor=false;subject="*";
                    });
                }
                else if(allMedia)back=Button("Back",T("音画分类","音畫分類","Categories","カテゴリ"),()=>Select(null));
                var current=subject=="*"?General:subjects.FirstOrDefault(s=>s.Id==subject).Name??Unavailable;
                if(skinEditor)title+=" · "+(subject=="*"?GeneralSkin:current);
                if(!skinEditor)Controls(header,section,scope);
                if(section==PresentationSlot.RoleSkin&&!skinEditor)
                {
                    layout=GuiDetailLayout.Objects;
                    body=RoleOverview(scope,subjects,header,footer,ctx.DetailPageSize(GuiDetailLayout.Objects));
                }
                else
                {
                    body=Selection(scope,section,subjects,current);
                }
            }
            else
            {
                title=T("音画与演出","音畫與演出","Audio and visuals","音声と演出");
                var entries=Enum.GetValues(typeof(PresentationSlot)).Cast<PresentationSlot>()
                    .Where(s=>s!=PresentationSlot.RouteStory).Select(MasterSwitchSlot).Distinct()
                    .Select(s=>Button("Slot"+s,ModuleTitle(s),()=>Select(s)));
                body=GuiControls.List("MediaRows",new[]{GuiControls.DetailGrid("MediaModules",entries)});
            }
            var close=new ViewComponent("Close",ComponentKind.Button,"×",accessibleName:T("关闭","關閉","Close","閉じる"))
                .WithAction(GuiActionRole.Standard);
            actions["Close"]=_=>((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool();
            header.Insert(0,GuiControls.DetailHeader("MediaCaption",GuiControls.Heading("MediaTitle",title),close,back));
            Playback(footer);
            if(message.Length!=0)footer.Add(GuiControls.Label("Notice",message));
            string? backKey=optionQuery.Length>0&&actions.ContainsKey("OptionSearch")?"OptionSearch":
                subjectQuery.Length>0&&actions.ContainsKey("SubjectSearch")?"SubjectSearch":back?.Key;
            var top=slot==PresentationSlot.RoleSkin?GuiControls.DetailBlock("MediaHeader","detail.header",header.ToArray()):Stack("MediaHeader",header);
            string hint=backKey is "OptionSearch" or "SubjectSearch"?T("清空搜索","清空搜尋","Clear search","検索をクリア"):
                skinEditor?T("返回角色列表","返回角色列表","Back to characters","キャラクター一覧へ"):
                back!=null?T("返回音画分类","返回音畫分類","Back to categories","カテゴリに戻る"):
                T("返回妙妙工具","返回妙妙工具","Back to tools","ツールに戻る");
            return GuiControls.Detail("MediaRoot",layout,top,body,
                footer.Count==0?null:footer.Count==1?footer[0]:Stack("MediaActions",footer),backKey,hint);
        }

        private void Playback(List<ViewComponent> footer,bool localControls=false)
        {
            bool InProgress(PresentationStatus status)=>status is PresentationStatus.Checking or PresentationStatus.Loading or PresentationStatus.Playing;
            if(active.Length>0&&media.GetPlayback(active) is {IsSuccess:true} result)
            {
                var a=result.Value;
                var state=Status(a.Status);
                if(a.Audience==PresentationAudience.Unified)
                    state=T("全员试演　","全員試演　","Group playback · ","全員で再生　")+state+
                        (a.StoryReleased?"":T("　等待演出结束","　等待演出結束"," · Waiting for playback","　再生終了を待機中"));
                if(a.Reason.Length>0)state+="　"+a.Reason;
                var label=GuiControls.Label(a.Audience==PresentationAudience.Unified?"RoomPlayback":"Playback",state);
                if(!localControls||a.Audience==PresentationAudience.Unified)footer.Add(!InProgress(a.Status)?label:GuiControls.Toolbar("Playing",label,
                    Button("Skip",a.Audience==PresentationAudience.Unified?"跳过本机演出":
                        IsSound(a.Slot)?"停止试听":"停止预览",StopAudition,CanEdit)));
            }
            foreach(var room in roomShows.Where(r=>r.Id!=active&&InProgress(r.Status)))
                footer.Add(GuiControls.Toolbar("Show"+room.Id,GuiControls.Label("RoomState"+room.Id,
                    "房间演出　"+Name(room.Slot)+" · "+Status(room.Status)),
                    Button("Room"+room.Id,"跳过本机演出",()=>media.StopPresentation(room.Id),CanEdit)));
        }

        private static bool IsSound(PresentationSlot section)=>
            section is PresentationSlot.BattleMusic or PresentationSlot.CardSound or PresentationSlot.Voice;

        private void Controls(List<ViewComponent> header,PresentationSlot section,ScopeRef scope)
        {
            bool editAllowed=CanEdit;
            bool Writable(SettingSnapshot option)=>editAllowed&&option.CanWrite&&option.DeclarationAvailable&&option.Writer!=SettingWriter.Host;
            ViewComponent Reset(string key,string label,SettingSnapshot field)
            {
                bool enabled=Writable(field);
                if(enabled)preferences[key]=(field,null);
                return GuiControls.Action(key,label,enabled);
            }
            var group=GroupSlots(section);
            var rows=new List<ViewComponent>();
            var sync=new List<ViewComponent>();
            void Label(string text)=>sync.Add(GuiControls.Label("SyncInfo"+sync.Count,text));
            if(group.Length>1&&!IsPlaybackPage(section))
            {
                header.Add(GuiControls.Segments("SubSlots",group.Select(sub=>
                {
                    string key="SubSlot."+sub;
                    if(section!=sub)actions[key]=_=>Select(sub);
                    return GuiControls.Choice(key,Name(sub),section==sub,section!=sub);
                }).ToArray()));
            }
            var masterSlot=MasterSwitchSlot(section);
            var masterSetting=settings.GetEffectiveSetting("Core/Media."+masterSlot+".Enabled",scope);
            if(masterSetting.IsSuccess)
            {
                bool enabled=masterSetting.Value.EffectiveJson!="false",canToggle=Writable(masterSetting.Value);
                string enableLabel=masterSlot==PresentationSlot.RoleSkin?T("启用角色皮肤","啟用角色皮膚","Enable character skins","スキンを有効化"):
                    masterSlot==PresentationSlot.CardFrame?T("启用个人卡牌视觉","啟用個人卡牌視覺","Enable card visuals","カード見た目を切替"):
                    masterSlot==PresentationSlot.SkillScene?T("启用角色 CG","啟用角色 CG","Enable role CG","キャラCGを有効化"):
                    T("启用"+ModuleTitle(masterSlot),"啟用"+ModuleTitle(masterSlot),"Enable "+ModuleTitle(masterSlot),ModuleTitle(masterSlot)+"を有効化");
                rows.Add(GuiControls.SettingsRow("EnableRow",GuiControls.SettingsLabel("EnableLabel",enableLabel),
                    GuiControls.Switch("ToggleEnabled",enabled?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),enabled,canToggle)));
                if(canToggle)preferences["ToggleEnabled"]=(masterSetting.Value,enabled?"false":"true");
            }
            if(IsPlaybackPage(section))
            {
                header.AddRange(rows);
                if(!showOptions)return;
                rows.Clear();
            }
            if(section is PresentationSlot.SkillScene or PresentationSlot.MealScene or PresentationSlot.LowHealthScene)
            {
                var triggerSetting=settings.GetEffectiveSetting("Core/Media."+section+(section==PresentationSlot.SkillScene?".Trigger":".Enabled"),scope);
                if(triggerSetting.IsSuccess)
                {
                    var trigger=triggerSetting.Value;
                    bool triggerOn=trigger.EffectiveJson!="false",canToggle=Writable(trigger);
                    var controls=new List<ViewComponent>{
                        GuiControls.SettingsLabel("TriggerEnableLabel",Name(section)+T("独立触发","獨立觸發"," trigger","トリガー")),
                        GuiControls.Switch("ToggleTriggerEnabled",triggerOn?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),triggerOn,canToggle)};
                    if(trigger.PlayerJson!=null)
                        controls.Add(GuiControls.ToolRestore(Reset("ResetTrigger",T("恢复默认触发","恢復預設觸發","Reset trigger","トリガーをリセット"),trigger)));
                    rows.Add(GuiControls.SettingsRow("TriggerEnableRow",controls.ToArray()));
                    if(canToggle)preferences["ToggleTriggerEnabled"]=(trigger,triggerOn?"false":"true");
                }
            }
            if(section==PresentationSlot.SkillScene&&settings.GetEffectiveSetting("Core/Media.SkillScene.ReducedMotion",scope) is {IsSuccess:true} motion)
            {
                bool reduced=motion.Value.EffectiveJson=="true",editable=Writable(motion.Value);
                rows.Add(GuiControls.SettingsRow("SkillMotionRow",
                    GuiControls.SettingsLabel("SkillMotionLabel",T("减弱技能 CG 动效","減弱技能 CG 動效","Reduce skill motion","スキル演出を軽減")),
                    GuiControls.Switch("ToggleSkillMotion",reduced?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),reduced,editable)));
                if(editable)preferences["ToggleSkillMotion"]=(motion.Value,reduced?"false":"true");
            }
            var syncSetting=settings.GetEffectiveSetting("Core/Media."+masterSlot+".Sync",scope);
            var subSyncSetting=section!=masterSlot&&(section is PresentationSlot.MealScene or PresentationSlot.LowHealthScene)
                ?settings.GetEffectiveSetting("Core/Media."+section+".Sync",scope):syncSetting;
            if(subSyncSetting.IsSuccess&&(!IsPlaybackPage(section)||subSyncSetting.Value.Choices.Count>1))
            {
                var syncField=subSyncSetting.Value;
                bool canSync=Writable(syncField);
                string SyncLabel(string mode)=>mode switch
                {
                    "Local"=>T("仅本地","僅本機","Local","ローカル"),
                    "Shareable"=>T("可共享","可共享","Shareable","共有可"),
                    _=>T("按声明","按聲明","Per declaration","宣言に従う")
                };
                string currentSync=syncField.EffectiveJson is {} rawJson?rawJson.Trim('"'):"Local";
                bool localOnly=section!=masterSlot&&masterSlot==PresentationSlot.SkillScene&&
                    (!syncSetting.IsSuccess||syncSetting.Value.EffectiveJson=="\"Local\"");
                if(localOnly)
                    Label(T("角色 CG 仅在本机播放，以下偏好在恢复同步后生效。","角色 CG 僅在本機播放，以下偏好在恢復同步後生效。",
                        "Role scenes are local. These preferences apply when sharing resumes.","キャラCGはローカルのみです。同期再開後に次の設定が適用されます。"));
                if(syncField.Choices.Count<=1)
                    Label(T("联机同步　仅本地","連線同步　僅本機","Sync policy · Local only","マルチ同期　ローカルのみ"));
                else
                {
                    var label=GuiControls.SettingsLabel("SyncLabel",section==PresentationSlot.SkillScene?
                        T("角色 CG 联机同步","角色 CG 連線同步","Role scene sync","キャラCG同期"):
                        T("联机同步","連線同步","Sync policy","マルチ同期"));
                    var choices=GuiControls.Segments("SyncPolicy",syncField.Choices.Select(choice=>
                    {
                        string key="Sync."+choice;
                        if(canSync&&currentSync!=choice)preferences[key]=(syncField, "\""+choice+"\"");
                        return GuiControls.Choice(key,SyncLabel(choice),currentSync==choice,canSync&&currentSync!=choice);
                    }).ToArray());
                    if(IsPlaybackPage(section))
                    {
                        var fields=new List<ViewComponent>{label,choices};
                        if(syncField.PlayerJson!=null)fields.Add(GuiControls.ToolRestore(Reset("ResetSync",
                            T("恢复默认同步","恢復預設同步","Reset sync policy","同期設定をリセット"),syncField)));
                        sync.Add(GuiControls.SettingsRow("Sharing",fields.ToArray()));
                    }
                    else{sync.Add(label);sync.Add(choices);}
                }
                if(syncField.PlayerJson!=null&&!IsPlaybackPage(section))
                {
                    var reset=Reset("ResetSync",T("恢复默认同步","恢復預設同步","Reset sync policy","同期設定をリセット"),syncField);
                    sync.Add(section==PresentationSlot.RoleSkin||IsPlaybackPage(section)?GuiControls.ToolRestore(reset):reset);
                }
            }

            if(IsPlaybackPage(section))
            {
                header.AddRange(rows);
                header.AddRange(sync);
                return;
            }
            bool skin=section==PresentationSlot.RoleSkin;
            if(sync.Count!=0)rows.Add(skin?GuiControls.DetailLine("Sharing","detail.sync",sync.ToArray()):Stack("Sharing",sync));
            if(rows.Count!=0)header.Add(skin?GuiControls.DetailLine("MediaPreferences","detail.policy",rows.ToArray()):
                GuiControls.TableRow("MediaPreferences",rows.ToArray()));
        }

        private void Write(PresentationChoices previous,string? option)
        {
            var start=ops.BeginOperation(new OperationRequest(open!.Value,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.MediaPreference"));
            if(!start.IsSuccess){message=start.Error.Message;return;}var tx=start.Value.Transaction!;
            var stage=media.SetPreference(tx,previous,option);
            if(!stage.IsSuccess){ops.Cancel(tx,CancelReason.Requested);message=stage.Error.Message;return;}
            var done=ops.Commit(tx);
            if(!done.IsSuccess){message=done.Error.Message;return;}
            if(done.Value.Status!=OperationStatus.Committed){message=done.Value.Reason;return;}
            StopAudition();pendingOption=null;showOptions=false;locateMedia=true;
            message=T("个人音画设置已保存。","個人音畫設定已儲存。","Preferences saved.","設定を保存しました。");
        }
        private void AdjustMaterial(ICardMaterialApi api,CardMaterialValues original,string property,float? value)
        {
            var start=ops.BeginOperation(new OperationRequest(open!.Value,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.CardMaterialValue"));
            if(!start.IsSuccess){message=start.Error.Message;return;}
            var tx=start.Value.Transaction!;var staged=api.StageCardMaterialValue(tx,original,property,value);
            if(!staged.IsSuccess){ops.Cancel(tx,CancelReason.Requested);message=staged.Error.Message;return;}
            var result=ops.Commit(tx);
            message=!result.IsSuccess?result.Error.Message:result.Value.Status==OperationStatus.Committed?"个人材质参数已保存。":result.Value.Reason;
        }
        private void Play(PresentationSlot section,bool preview)
        {
            if(!Ready(section,!preview))return;
            var pick=pendingOption!.Id;
            var alternate=backupOption?.Id??"";
            StopAudition();
            var sequence=preview||alternate.Length==0||alternate==pick?new[]{pick}:new[]{pick,alternate};
            var request=new PresentationRequest(open!.Value,section,subject,"media-preview/"+Guid.NewGuid().ToString("N"),"play",
                preview?PresentationAudience.Personal:PresentationAudience.Unified,sequence,!preview&&wait?StoryRelease.AfterAudienceFinishes:StoryRelease.Immediate,preview:preview);
            var result=media.RequestPresentation(request);if(!result.IsSuccess){message=result.Error.Message;return;}
            active=result.Value.Id;message="";
            var observed=media.ObservePlayback(active,_=>{if(open.HasValue&&panel!=null)views.Refresh(panel);});if(observed.IsSuccess)playback=observed.Value;
        }
        private Result<Unit> Click(ViewContext _,ViewAction action)
        {
            if(!open.HasValue||!scopes.HasLocalPlayer||!viewer.Equals(scopes.LocalPlayer))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原音画页面已关闭或更换。");
            if(selectors.Handle(action.Key,action.Value))return views.Refresh(panel!);
            if(preferences.TryGetValue(action.Key,out var preference))
            {
                if(!CanEdit)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"当前只能查看设置。");
                var saved=MediaPreference.Save(settings,ops,scopes.LocalPlayer,open.Value,preference.Field,preference.Value);
                if(saved.IsSuccess&&action.Key=="ToggleSkillMotion")
                {
                    var current=media.GetPresentationChoices(open.Value,PresentationSlot.SkillScene,subject);
                    if(current.IsSuccess)
                    {
                        PresentationOption? RefreshTake(PresentationOption? previous)=>
                            previous?.FilmRevision is not {} revision?previous:
                            current.Value.Options.FirstOrDefault(o=>o.Id==previous.Id&&o.Available&&o.FilmRevision==revision)??previous;
                        pendingOption=RefreshTake(pendingOption);
                        backupOption=RefreshTake(backupOption);
                    }
                }
                message=saved.IsSuccess?"":saved.Error.Message;
                var updated=views.Refresh(panel!);
                return saved.IsSuccess?updated:saved;
            }
            if(!actions.TryGetValue(action.Key,out var run))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原音画页面已关闭或更换。");
            if(action.Key=="United"&&!scopes.IsAuthority||
                !CanEdit&&action.Key is "Save" or "Reset" or "Field/ClearGlobal" or "Preview" or "United" or "Wait" or "Backup" or "ClearBackup" or "Skip")
            {
                views.Refresh(panel!);
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,action.Key=="United"&&!scopes.IsAuthority?
                    T("统一演出由当前主机提交。","統一演出由目前主機提交。","Only the host can start group playback.","全員の再生はホストのみ開始できます。"):
                    T("当前只能查看设置。","目前只能檢視設定。","Settings are read-only.","設定は閲覧のみです。"));
            }
            run(action.Value);return views.Refresh(panel!);
        }
        public void Dispose(){dressing?.Dispose();Clear();watch?.Dispose();foreach(var r in registrations.AsEnumerable().Reverse())views.Unregister(r);registrations.Clear();}
    }
}
