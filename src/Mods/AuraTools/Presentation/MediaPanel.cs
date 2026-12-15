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
    internal sealed class MediaPanel:IDisposable
    {
        private readonly IPresentationApi media;private readonly IViewApi views;private readonly IChoiceApi choices;
        private readonly IResourceApi resources;private readonly ISettingsApi settings;
        private readonly IOperationApi ops;private readonly IScopeLifecycle scopes;private readonly ScopeRef runtime;
        private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>(StringComparer.Ordinal);
        private readonly List<ViewRegistration> registrations=new List<ViewRegistration>();
        private ViewRegistration? panel;private ScopeRef? open;private IDisposable? watch,readOnly,playback,recent;
        private IReadOnlyList<PresentationReceipt> roomShows=Array.Empty<PresentationReceipt>();
        private OwnerRef? viewer;private PresentationSlot? slot;private string subject="*",subjectQuery="",message="",pick="",alternate="",active="";
        private int page,subjectPage,subjectGeneration;private bool wait=true;
        private (ScopeRef Scope,PresentationSlot Slot)? fromSetting;
        internal MediaPanel(ICoreSession session)
        {
            media=session.GetService<IPresentationApi>().Value;views=session.GetService<IViewApi>().Value;choices=session.GetService<IChoiceApi>().Value;
            resources=session.GetService<IResourceApi>().Value;settings=session.GetService<ISettingsApi>().Value;
            ops=session.GetService<IOperationApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        }
        internal Result<Unit> Register()
        {
            var offerings=new[]{
                new PresentationDefinition("FrameCopper","原生铜卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/铜卡")),
                new PresentationDefinition("FrameGold","原生金卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/金卡")),
                new PresentationDefinition("FramePrismatic","原生彩卡框",PresentationSlot.CardFrame,"*",GameMedia.Sprite("Icon/CardTemplate/NewTemplate/彩卡")),
                new PresentationDefinition("CardSlide","金属卡牌滑动",PresentationSlot.CardSound,"*",GameMedia.Audio("Sounds/NewSounds/新音效/金属卡牌滑动")),
                new PresentationDefinition("CardShove","原生推牌声",PresentationSlot.CardSound,"*",GameMedia.Audio("Sounds/Cards/cardShove")),
                new PresentationDefinition("BossScore","首领战曲 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("BOSSBGM",0)),
                new PresentationDefinition("MapScore","地图音乐 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("MapBGM",0)),
                new PresentationDefinition("HouseScore","小屋音乐 · 第一首",PresentationSlot.BattleMusic,"*",PresentationAssets.NativeMusic("HouseBGM",0))};
            foreach(var offering in offerings){var add=media.RegisterPresentation(offering);if(!add.IsSuccess)return Result<Unit>.Failure(add.Error);}
            var window=views.RegisterView(new ViewDefinition("MediaSettings","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native),Render,Click);
            if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);panel=window.Value;registrations.Add(panel);
            var gui=((IGuiSource)views).Gui;
            foreach(var item in new (string Id,string Title,PresentationSlot? Slot)[]{
                ("Media","全部音画资源",null),
                ("Media.Skin","角色皮肤",PresentationSlot.RoleSkin),
                ("Media.Frame","卡牌视觉",PresentationSlot.CardFrame),
                ("Media.Sound","战斗背景音乐",PresentationSlot.BattleMusic),
                ("Media.CardSound","出牌音效",PresentationSlot.CardSound),
                ("Media.Voice","角色语音",PresentationSlot.Voice),
                ("Media.Scene","角色 CG",PresentationSlot.SkillScene),
                ("Media.CardScene","卡牌 CG",PresentationSlot.CardScene)})
            {
                var entry=gui.Register(new GuiEntry(item.Id,item.Title,GuiArea.Settings,_=>{Clear();views.Refresh(panel);},inlineDetail:true,settingsView:"MediaSettings"),
                    _=>Open(item.Slot));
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
            open=fromSetting?.Scope??Context();viewer=scopes.LocalPlayer;Select(fromSetting?.Slot??initial);
            if(choices.HasPendingInput){var read=choices.OpenReadOnly(open.Value);if(!read.IsSuccess){Clear();return Result<Unit>.Failure(read.Error);}readOnly=read.Value;}
            var changes=media.ObserveRecent(open.Value,items=>{
                roomShows=items.Where(item=>item.Audience==PresentationAudience.Unified).ToArray();
                if(open.HasValue&&panel!=null)views.Refresh(panel);
            });
            if(changes.IsSuccess)recent=changes.Value;
            return views.Refresh(panel!);
        }
        internal Result<Unit> OpenFromSetting(IGuiSettingsDirectory directory,GuiSettingsTool tool,ScopeRef scope,PresentationSlot target)
        {
            // OpenTool checks the live registration, owner and availability, and owns the return route.
            fromSetting=(scope,target);
            try{return directory.OpenTool(tool);}
            finally{fromSetting=null;}
        }
        private void Clear()
        {
            readOnly?.Dispose();readOnly=null;playback?.Dispose();playback=null;recent?.Dispose();recent=null;roomShows=Array.Empty<PresentationReceipt>();
            if(active.Length>0&&open.HasValue&&viewer.Equals(scopes.LocalPlayer))media.StopPresentation(active);
            active="";open=null;viewer=null;slot=null;subjectPage=page=0;subjectGeneration++;pick=alternate=message="";subject="*";subjectQuery="";actions.Clear();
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
        private static string Status(PresentationStatus value)=>value switch{PresentationStatus.Checking=>"核对参与端",PresentationStatus.Loading=>"载入",PresentationStatus.Playing=>"播放中",
            PresentationStatus.Completed=>"已完成",PresentationStatus.Skipped=>"已跳过",_=>"已中断"};
        private void Select(PresentationSlot? next)
        {
            slot=next==PresentationSlot.RouteStory?null:next;
            subjectPage=page=0;subjectGeneration++;pick=alternate=message="";subject="*";subjectQuery="";
        }
        private ViewComponent Render(ViewContext ctx)
        {
            if(!open.HasValue||!scopes.HasLocalPlayer||!viewer.Equals(scopes.LocalPlayer))return new ViewComponent("Hidden",ComponentKind.Hidden);
            var scope=open.Value;
            string T(string zh,string tw,string en,string ja)=>new GuiText(zh,tw,en,ja).Resolve(ctx.Language);
            string unavailable=T("来源不可用","來源無法使用","Source unavailable","提供元が見つかりません");
            string Caption(PresentationOption option)
            {
                if(option.Title!=option.Resource&&option.Title!=option.Id)return option.Title;
                if(!ResourceId.TryParse(option.Resource,out var id))return unavailable;
                var actual=resources.ResolveResource(id,scope);
                return actual.IsSuccess?GuiControls.ResourceTitle(actual.Value,ctx.Language)+" · "+id.Provider.Value:unavailable;
            }
            var list=new List<ViewComponent>();var preview=new List<ViewComponent>();
            var header=new List<ViewComponent>();var footer=new List<ViewComponent>();
            var rows=list;int serial=0;actions.Clear();
            string subjectTitle=subject=="*"?T("通用","通用","General","共通"):unavailable;
            bool PlayingHere()
            {
                if(active.Length==0)return false;
                var playbackState=media.GetPlayback(active);
                return playbackState.IsSuccess&&playbackState.Value.Status is PresentationStatus.Checking or PresentationStatus.Loading or PresentationStatus.Playing;
            }
            void Label(string s)=>rows.Add(GuiControls.Label("Line"+serial++,s));
            void Button(string key,string s,Action fn,bool allowed=true){rows.Add(key=="Save"?GuiControls.Primary(key,s,allowed):GuiControls.Action(key,s,allowed));if(allowed)actions[key]=_=>fn();}
            rows=slot.HasValue?preview:list;
            foreach(var room in roomShows.Where(r=>r.Id!=active&&(r.Status==PresentationStatus.Checking||r.Status==PresentationStatus.Loading||r.Status==PresentationStatus.Playing)))
            {
                Label("房间演出　"+Name(room.Slot)+" · "+Status(room.Status));
                Button("Room"+room.Id,"跳过本机演出",()=>media.StopPresentation(room.Id),readOnly==null);
            }
            if(!slot.HasValue)
            {
                header.Add(GuiControls.Heading("MediaTitle","音画与演出"));
                foreach(PresentationSlot section in Enum.GetValues(typeof(PresentationSlot)))
                    if(section!=PresentationSlot.RouteStory)Button("Slot"+section,Name(section),()=>Select(section));
            }
            else
            {
                var section=slot.Value;
                rows=list;
                rows.Add(GuiControls.Section("Subjects","应用对象"));
                rows.Add(GuiControls.Search("SubjectSearch",subjectQuery,
                    T("搜索对象或名称","搜尋對象或名稱","Search subject or name","対象または名前を検索"),subjectGeneration));
                actions["SubjectSearch"]=value=>{subjectQuery=(value??"").Trim();subjectPage=0;};
                void ChooseSubject(string key,string id,string title)
                {
                    if(subject==id)subjectTitle=title;
                    rows.Add(GuiControls.Choice(key,title,subject==id,true));
                    actions[key]=_=>{subject=id;pick=alternate="";page=0;};
                }
                ChooseSubject("Subject","*",T("通用","通用","General","共通"));
                if(media is IRegisteredPresentationSubjects index)
                {
                    var known=index.ListSubjects(scope,section,ctx.Language);
                    if(known.IsSuccess)
                    {
                        var sorted=known.Value.OrderBy(v=>v.Value,StringComparer.Ordinal).ThenBy(v=>v.Key,StringComparer.Ordinal).ToArray();
                        var counts=sorted.GroupBy(v=>v.Value).ToDictionary(g=>g.Key,g=>g.Count());
                        int repeat=0;
                        var captions=sorted.Select((item,i)=>{
                            repeat=i>0&&sorted[i-1].Value==item.Value?repeat+1:1;
                            return counts[item.Value]>1?item.Value+" · "+repeat:item.Value;
                        }).ToArray();
                        int selected=Array.FindIndex(sorted,pair=>pair.Key==subject);
                        if(selected>=0)subjectTitle=captions[selected];
                        var filtered=Enumerable.Range(0,sorted.Length).Where(i=>
                            subjectQuery.Length==0||captions[i].IndexOf(subjectQuery,StringComparison.OrdinalIgnoreCase)>=0||
                            sorted[i].Key.IndexOf(subjectQuery,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
                        subjectPage=Math.Min(subjectPage,Math.Max(0,(filtered.Length-1)/6));
                        for(int i=subjectPage*6;i<Math.Min(filtered.Length,(subjectPage+1)*6);i++)
                        {
                            int idx=filtered[i];
                            ChooseSubject("Registered"+idx,sorted[idx].Key,captions[idx]);
                        }
                        if(subjectPage>0)Button("SubjectPrev","上一页对象",()=>subjectPage--);
                        if((subjectPage+1)*6<filtered.Length)Button("SubjectNext","下一页对象",()=>subjectPage++);
                    }
                }
                string routeTitle=section switch
                {
                    PresentationSlot.CardFrame or PresentationSlot.CardMaterial or PresentationSlot.CardArtwork=>T("卡牌视觉","卡牌視覺","Card Visuals","カード見た目"),
                    PresentationSlot.SkillScene or PresentationSlot.MealScene or PresentationSlot.LowHealthScene=>T("角色 CG","角色 CG","Role CG","キャラクター CG"),
                    _=>Name(section)
                };
                header.Add(GuiControls.TableRow("MediaCaption",GuiControls.Heading("MediaTitle",routeTitle),
                    GuiControls.Label("CurrentSubject",subjectTitle)));
                rows=preview;
                bool editAllowed=readOnly==null;
                var group=GroupSlots(section);
                if(group.Length>1)
                {
                    rows.Add(GuiControls.Segments("SubSlots",group.Select(sub=>
                    {
                        string key="SubSlot."+sub;
                        if(editAllowed&&section!=sub)actions[key]=_=>Select(sub);
                        return GuiControls.Choice(key,Name(sub),section==sub,section!=sub);
                    }).ToArray()));
                }
                var masterSlot=MasterSwitchSlot(section);
                var masterSetting=settings.GetEffectiveSetting("Core/Media."+masterSlot+".Enabled",scope);
                if(masterSetting.IsSuccess)
                {
                    bool enabled=masterSetting.Value.EffectiveJson!="false";
                    string enableLabel=masterSlot==PresentationSlot.CardFrame?T("启用个人卡牌视觉","啟用個人卡牌視覺","Enable card visuals","カード見た目を切替"):
                        masterSlot==PresentationSlot.SkillScene?T("启用角色 CG","啟用角色 CG","Enable role CG","キャラCGを有効化"):
                        T("启用"+Name(masterSlot),"啟用"+Name(masterSlot),"Enable "+Name(masterSlot),Name(masterSlot)+"を有効化");
                    rows.Add(GuiControls.SettingsRow("EnableRow",GuiControls.SettingsLabel("EnableLabel",enableLabel),
                        GuiControls.Switch("ToggleEnabled",enabled?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),enabled,editAllowed)));
                    if(editAllowed)actions["ToggleEnabled"]=_=>WriteSetting(masterSetting.Value.Key,enabled?"false":"true");
                }
                if(section is PresentationSlot.SkillScene or PresentationSlot.MealScene or PresentationSlot.LowHealthScene)
                {
                    var triggerSetting=settings.GetEffectiveSetting("Core/Media."+section+(section==PresentationSlot.SkillScene?".Trigger":".Enabled"),scope);
                    if(triggerSetting.IsSuccess)
                    {
                        bool triggerOn=triggerSetting.Value.EffectiveJson!="false";
                        rows.Add(GuiControls.SettingsRow("TriggerEnableRow",
                            GuiControls.SettingsLabel("TriggerEnableLabel",Name(section)+T("独立触发","獨立觸發"," trigger","トリガー")),
                            GuiControls.Switch("ToggleTriggerEnabled",triggerOn?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),triggerOn,editAllowed)));
                        if(editAllowed)actions["ToggleTriggerEnabled"]=_=>WriteSetting(triggerSetting.Value.Key,triggerOn?"false":"true");
                    }
                }
                var syncSetting=settings.GetEffectiveSetting("Core/Media."+masterSlot+".Sync",scope);
                var subSyncSetting=section!=masterSlot&&(section is PresentationSlot.MealScene or PresentationSlot.LowHealthScene)
                    ?settings.GetEffectiveSetting("Core/Media."+section+".Sync",scope):syncSetting;
                if(subSyncSetting.IsSuccess)
                {
                    var syncField=subSyncSetting.Value;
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
                        rows.Add(GuiControls.SettingsLabel("SyncLabel",section==PresentationSlot.SkillScene?
                            T("角色 CG 联机同步","角色 CG 連線同步","Role scene sync","キャラCG同期"):
                            T("联机同步策略","連線同步策略","Sync policy","マルチ同期方針")));
                        rows.Add(GuiControls.Segments("SyncPolicy",syncField.Choices.Select(choice=>
                        {
                            string key="Sync."+choice;
                            if(editAllowed&&currentSync!=choice)actions[key]=_=>WriteSetting(syncField.Key, "\""+choice+"\"");
                            return GuiControls.Choice(key,SyncLabel(choice),currentSync==choice,editAllowed&&currentSync!=choice);
                        }).ToArray()));
                        if(syncField.PlayerJson!=null)
                            Button("ResetSync",T("恢复默认同步","恢復預設同步","Reset sync policy","同期設定をリセット"),()=>WriteSetting(syncField.Key,null),editAllowed);
                    }
                }
                var state=media.GetPresentationChoices(open.Value,section,subject);
                if(!state.IsSuccess)Label(state.Error.Message);
                else
                {
                    var v=state.Value;
                    string Option(string? id)=>id==null?T("未指定","未指定","Not set","未設定"):
                        id=="native"?T("原版","原版","Original","標準"):
                        v.Options.FirstOrDefault(o=>o.Id==id) is {} option?Caption(option):unavailable;
                    string source=v.Source switch{PresentationSource.Player=>"个人选择",PresentationSource.Provider=>"提供者默认",PresentationSource.Native=>"原生",_=>"原生流程"};
                    header.Add(GuiControls.Label("Effective","当前生效　"+(v.Effective==null?source:Option(v.Effective)+" · "+source)));
                    if(v.Inherited||v.Effective!=v.Selection)Label((v.Inherited?"沿用通用选择　":"个人选择　")+Option(v.Selection));
                    if(v.Reason.Length>0)Label(v.Reason);
                    if(v.LastObserved is string observed)
                    {
                        var shown=v.Options.FirstOrDefault(o=>o.Id==observed||o.Resource==observed||
                            o.Version!=null&&o.Id+" · "+o.Version==observed);
                        string? caption=shown!=null?Caption(shown):
                            observed is "原生图标" or "原生外观" or "当前原地图外观"?T("原版","原版","Original","標準"):null;
                        if(caption!=null&&caption!=unavailable)
                            Label(T("最近一次实际呈现　","最近一次實際呈現　","Last shown · ","前回の表示　")+caption);
                    }
                    rows=list;
                    rows.Add(GuiControls.Section("Options","可选素材　"+v.Options.Count));
                    if(v.Options.Count==0)Label("尚无该类已发布素材。");
                    page=Math.Min(page,Math.Max(0,(v.Options.Count-1)/6));
                    foreach(var option in v.Options.Skip(page*6).Take(6))
                    {
                        string key=option.Id,control="Pick"+rows.Count;
                        string caption=Caption(option);
                        rows.Add(GuiControls.Choice(control,option.Available||caption==unavailable?caption:caption+" · "+unavailable,pick==key,option.Available));
                        if(option.Available)actions[control]=_=>pick=key;
                    }
                    if(page>0)Button("Prev","上一页",()=>page--);if((page+1)*6<v.Options.Count)Button("Next","下一页",()=>page++);
                    rows=preview;
                    if(v.Options.Count!=0&&!v.Options.Any(o=>o.Id==pick&&o.Available))Label("请选择左侧素材。");
                    if(v.Options.FirstOrDefault(o=>o.Id==pick&&o.Available) is {} pickedOption)
                    {
                        rows.Add(GuiControls.Section("NowSelected",Option(pick)));
                        if(pickedOption.SyncPolicy!=PresentationSyncPolicy.Inherit)
                            Label(pickedOption.SyncPolicy==PresentationSyncPolicy.Shareable?
                                T("声明同步　可共享","聲明同步　可共享","Declared sync · Shareable","宣言同期 · 共有可"):
                                T("声明同步　仅本地","聲明同步　僅本機","Declared sync · Local","宣言同期 · ローカル"));
                        bool sound=section is PresentationSlot.BattleMusic or PresentationSlot.CardSound or PresentationSlot.Voice;
                        if(pick!="native:card"&&!PlayingHere())
                            Button("Preview",sound?"试听":section==PresentationSlot.CardFrame?"预览卡框效果":"预览",()=>Play(section,true),editAllowed);
                        Button("Save","应用到个人设置",()=>Write(v,pick),editAllowed);
                        if(section==PresentationSlot.CardMaterial&&pick!="native:card"&&media is ICardMaterialApi controls)
                        {
                            var parameters=controls.GetCardMaterialValues(open.Value,subject,pick);
                            if(!parameters.IsSuccess)Label(parameters.Error.Message);
                            else foreach(var setting in parameters.Value.Parameters)
                            {
                                var values=parameters.Value;var value=values.Values[setting.Property];
                                Label(setting.Title+"　"+value.ToString("0.###"));
                                Button("Less"+rows.Count,"减少"+setting.Title,()=>AdjustMaterial(controls,values,setting.Property,Math.Max(setting.Minimum,value-setting.Step)),editAllowed&&value>setting.Minimum);
                                Button("More"+rows.Count,"增加"+setting.Title,()=>AdjustMaterial(controls,values,setting.Property,Math.Min(setting.Maximum,value+setting.Step)),editAllowed&&value<setting.Maximum);
                                Button("Original"+rows.Count,"恢复"+setting.Title,()=>AdjustMaterial(controls,values,setting.Property,null),editAllowed);
                            }
                        }
                        if(section!=PresentationSlot.CardMaterial&&pick!="native:card")Button("Backup","用作统一演出的备用素材",()=>alternate=pick,editAllowed);
                        if(alternate.Length>0)Label("备用素材　"+Option(alternate));
                        if(scopes.IsAuthority&&section!=PresentationSlot.CardMaterial&&pick!="native:card")
                        {
                            rows.Add(GuiControls.SettingsRow("WaitRow",
                                GuiControls.SettingsLabel("WaitLabel",T("等待参与者看完或共同跳过","等待參與者看完或共同跳過",
                                    "Wait for everyone to finish or skip","全員の視聴終了またはスキップを待つ")),
                                GuiControls.Switch("Wait",wait?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),wait,editAllowed)));
                            if(editAllowed)actions["Wait"]=_=>wait=!wait;
                            Button("United","试演已选素材与备用项",()=>Play(section,false),editAllowed);
                        }
                    }
                    Button("Reset",subject=="*"?"恢复提供者或原生默认":"移除本对象的选择",()=>Write(v,null),editAllowed&&v.Selection!=null&&!v.Inherited);
                }
                rows=preview;
                if(active.Length>0)
                {
                    var r=media.GetPlayback(active);
                    if(r.IsSuccess){var a=r.Value;Label(Status(a.Status)+"　"+(a.StoryReleased?"剧情已放行":"等待演出结束")+(a.Reason.Length>0?"　"+a.Reason:""));
                        if(a.Status==PresentationStatus.Checking||a.Status==PresentationStatus.Loading||a.Status==PresentationStatus.Playing)
                        {
                            rows=footer;
                            Button("Skip",a.Audience==PresentationAudience.Unified?"跳过本机演出":
                                a.Slot is PresentationSlot.BattleMusic or PresentationSlot.CardSound or PresentationSlot.Voice?"停止试听":"停止预览",
                                ()=>media.StopPresentation(active),readOnly==null);
                        }}
                }
                rows=footer;Button("Back","音画分类",()=>Select(null));
            }
            if(message.Length>0)header.Add(GuiControls.Label("Notice",message));
            rows=footer;Button("Close","返回设置",()=>((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool());
            var body=slot.HasValue?GuiControls.SplitColumns("Compare",GuiControls.List("Candidates",list),
                GuiControls.List("PreviewPane",preview)):GuiControls.List("MediaRows",list);
            return GuiControls.Workspace("MediaRoot",new ViewComponent("MediaHeader",ComponentKind.Column,children:header),
                body,GuiControls.TableRow("MediaActions",footer.ToArray()));
        }
        private void Write(PresentationChoices previous,string? option)
        {
            var start=ops.BeginOperation(new OperationRequest(open!.Value,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.MediaPreference"));
            if(!start.IsSuccess){message=start.Error.Message;return;}var tx=start.Value.Transaction!;
            var stage=media.SetPreference(tx,previous,option);
            if(!stage.IsSuccess){ops.Cancel(tx,CancelReason.Requested);message=stage.Error.Message;return;}
            var done=ops.Commit(tx);message=!done.IsSuccess?done.Error.Message:done.Value.Status==OperationStatus.Committed?"个人音画设置已保存。":done.Value.Reason;
        }
        private void WriteSetting(string key,string? valueJson)
        {
            var current=settings.GetEffectiveSetting(key,open!.Value);
            if(!current.IsSuccess){message=current.Error.Message;return;}
            var start=ops.BeginOperation(new OperationRequest(open!.Value,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.MediaSetting"));
            if(!start.IsSuccess){message=start.Error.Message;return;}
            var tx=start.Value.Transaction!;
            var stage=valueJson==null?settings.ClearPlayerOverride(tx,key,current.Value.Revision):settings.SetPlayerOverride(tx,key,current.Value.Revision,valueJson);
            if(!stage.IsSuccess){ops.Cancel(tx,CancelReason.Requested);message=stage.Error.Message;return;}
            var done=ops.Commit(tx);message=!done.IsSuccess?done.Error.Message:done.Value.Status==OperationStatus.Committed?"音画开关与同步设置已保存。":done.Value.Reason;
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
            playback?.Dispose();playback=null;if(active.Length>0)media.StopPresentation(active);
            var sequence=preview||alternate.Length==0||alternate==pick?new[]{pick}:new[]{pick,alternate};
            var request=new PresentationRequest(open!.Value,section,subject,"media-preview/"+Guid.NewGuid().ToString("N"),"play",
                preview?PresentationAudience.Personal:PresentationAudience.Unified,sequence,!preview&&wait?StoryRelease.AfterAudienceFinishes:StoryRelease.Immediate,preview:preview);
            var result=media.RequestPresentation(request);if(!result.IsSuccess){message=result.Error.Message;return;}
            active=result.Value.Id;message="";
            var observed=media.ObservePlayback(active,_=>{if(open.HasValue&&panel!=null)views.Refresh(panel);});if(observed.IsSuccess)playback=observed.Value;
        }
        private Result<Unit> Click(ViewContext _,ViewAction action)
        {
            if(!open.HasValue||!viewer.Equals(scopes.LocalPlayer)||!actions.TryGetValue(action.Key,out var run))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原音画页面已关闭或更换。");
            run(action.Value);return views.Refresh(panel!);
        }
        public void Dispose(){Clear();watch?.Dispose();foreach(var r in registrations.AsEnumerable().Reverse())views.Unregister(r);registrations.Clear();}
    }
}
