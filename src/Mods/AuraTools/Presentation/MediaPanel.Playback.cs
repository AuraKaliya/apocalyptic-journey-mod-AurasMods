using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using V=Aura.Core.Api.Presentation.ViewComponent;
using G=Aura.Core.Api.GUI.GuiControls;
using S=Aura.Core.Api.Presentation.PresentationSlot;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private bool locateMedia;
    private static bool IsPlaybackPage(S channel)=>IsSound(channel)||channel is S.SkillScene or S.MealScene or S.LowHealthScene or S.CardScene;
    private string ClearSearch=>T("清空搜索","清空搜尋","Clear search","検索をクリア");
    private string ReturnToPreview=>T("返回预览","返回預覽","Back to preview","プレビューに戻る");
    private string InUse=>T("使用中","使用中","In use","使用中");

    private V MediaHeader(S section,V? back)
    {
        var close=new V("Close",ComponentKind.Button,"×",accessibleName:T("关闭","關閉","Close","閉じる")).WithAction(GuiActionRole.Standard);
        actions["Close"]=_=>((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool();
        return G.DetailHeader("MediaCaption",G.Heading("MediaTitle",ModuleTitle(section)),close,back);
    }

    private V TargetPicker((string Id,string Name)[] objects,bool general,string label)
    {
        var current=subject=="*"?General:objects.FirstOrDefault(o=>o.Id==subject).Name??Unavailable;
        IEnumerable<V> Choices()
        {
            if(general)yield return Pick("Subject",General,subject=="*",()=>{if(subject!="*")Target("*");});
            foreach(var o in objects)
                yield return Pick((slot==S.BattlefieldBackdrop?"FieldTarget/":"Registered/")+o.Id,o.Name,subject==o.Id,
                    ()=>{if(subject!=o.Id)Target(o.Id);});
        }
        var selector=!general&&objects.Length==1&&objects[0].Id==subject?L("OnlyTarget",current):
            selectors.Field("Objects",current,Choices,language:language);
        return G.DetailLine("MediaTarget","detail.media-field",G.SettingsLabel("TargetTitle",label),selector);
    }

    private V PlaybackWindow(ScopeRef scope,S section)
    {
        var back=allMedia?Button("Back",T("音画分类","音畫分類","Categories","カテゴリ"),()=>Select(null)):null;
        var library=new List<V>();
        var subs=GroupSlots(section);
        if(subs.Length>1)
            library.Add(G.Segments("SubSlots",subs.Select(sub=>Pick("SubSlot."+sub,Name(sub),section==sub,
                ()=>Select(sub),section!=sub)).ToArray()));
        var objects=Subjects(scope,section);
        var common=media.GetPresentationChoices(scope,section,"*");
        bool general=common.IsSuccess&&(common.Value.Options.Count!=0||common.Value.Selection!=null);
        // A film or voice pack can consist entirely of character-specific entries.
        if(objects.Length>0&&subject=="*"&&!general&&common.IsSuccess&&pendingOption==null)subject=objects[0].Id;
        if(objects.Length>0||subject!="*")
            library.Add(TargetPicker(objects,general,section is S.CardScene or S.CardSound?
                T("卡牌","卡牌","Card","カード"):section==S.BattleMusic?
                T("场景","場景","Scene","場面"):T("角色","角色","Character","キャラクター")));
        var result=subject=="*"?common:media.GetPresentationChoices(scope,section,subject);
        var state=result.IsSuccess&&(subject=="*"||objects.Any(o=>o.Id==subject))?result.Value:null;
        var chosen=PlaybackList(library,section,state,out var title);
        var stage=PlaybackStage(scope,section,state,chosen,title);
        var body=G.DetailSplit("MediaBody",G.DetailBlock("Library","detail.media-library",library.ToArray()),stage,.405f);
        var foot=new List<V>();
        Playback(foot,true);
        if(message.Length>0)foot.Add(L("Notice",message));
        string? escape=showOptions?"ShowOptions":optionQuery.Length>0&&actions.ContainsKey("OptionSearch")?"OptionSearch":back?.Key;
        string hint=selectors.EndFrame()!=null?T("收起选项","收起選項","Close list","選択肢を閉じる"):showOptions?ReturnToPreview:escape=="OptionSearch"?ClearSearch:back!=null?
            T("返回音画分类","返回音畫分類","Back to categories","カテゴリに戻る"):
            T("返回妙妙工具","返回妙妙工具","Back to tools","ツールに戻る");
        return G.Detail("MediaRoot",GuiDetailLayout.Resources,MediaHeader(section,back),body,
            foot.Count==0?null:foot.Count==1?foot[0]:Stack("MediaActions",foot),escape,hint);
    }

    private string LibraryTitle(S section)=>section switch
    {
        S.BattleMusic=>T("曲目","曲目","Tracks","曲目"),
        S.CardSound=>T("音效","音效","Sounds","効果音"),
        S.Voice=>T("语音片段","語音片段","Voice clips","ボイス"),
        _=>T("演出片段","演出片段","Scenes","映像")
    };

    private V MediaEntry(PresentationOption option,string title,bool focused,bool current,bool sharedSource)
    {
        string key="Pick/"+option.Id;
        if(option.Available)actions[key]=_=>
        {
            if(Same(pendingOption,option))return;
            StopAudition();message="";pendingOption=option;
            if(Same(backupOption,option))backupOption=null;
        };
        string source=SkinSource(option.Resource);
        string status=!option.Available?Unavailable:current?InUse:"";
        return G.MediaItem(key,title,source,status,focused,option.Available,!sharedSource);
    }

    private PresentationOption? PlaybackList(List<V> library,S section,PresentationChoices? state,out string title)
    {
        var options=state?.Options??Array.Empty<PresentationOption>();
        var all=options.Select(o=>(Option:o,Title:Caption(o,false),Source:SkinSource(o.Resource))).ToArray();
        // Disambiguate equal captions within one source before searching or paging. Never expose the option id.
        var duplicate=all.GroupBy(x=>(x.Title,x.Source)).Where(x=>x.Count()>1).ToDictionary(x=>x.Key,_=>0);
        for(int i=0;i<all.Length;i++)
        {
            var pair=(all[i].Title,all[i].Source);
            if(duplicate.ContainsKey(pair))all[i].Title+=" · "+(++duplicate[pair]);
        }
        var results=GuiDirectory.Filter(all,optionQuery,o=>o.Title,o=>o.Source);
        if(locateMedia)
        {
            locateMedia=false;
            var id=pendingOption?.Id??state?.Effective??state?.Selection;
            page=Math.Max(0,Array.FindIndex(results,x=>x.Option.Id==id))/OptionsPerPage;
        }
        string count=optionQuery.Length==0?options.Count.ToString():results.Length+" / "+options.Count;
        library.Add(G.DetailLine("MediaCount","detail.media-field",G.Section("Options",LibraryTitle(section)),
            G.DetailNote("Count","detail.media-count",count)));
        if(options.Count>6||optionQuery.Length>0)
        {
            library.Add(G.Search("OptionSearch",optionQuery,T("搜索名称或来源","搜尋名稱或來源","Search name or source","名前・提供元で検索"),optionGeneration));
            actions["OptionSearch"]=text=>{optionQuery=text??"";page=0;};
        }
        var rows=new List<V>();
        page=Math.Min(page,Math.Max(0,results.Length-1)/OptionsPerPage);
        var visible=results.Skip(page*OptionsPerPage).Take(OptionsPerPage).ToArray();
        // The focus is only a display choice. Opening, filtering and paging never play or persist a resource.
        var focus=pendingOption!=null?visible.FirstOrDefault(x=>Same(x.Option,pendingOption)).Option:
            visible.FirstOrDefault(x=>x.Option.Available&&x.Option.Id==(state?.Effective??state?.Selection)).Option??
            visible.FirstOrDefault(x=>x.Option.Available).Option;
        title=visible.FirstOrDefault(x=>x.Option==focus).Title??"";
        bool sharedSource=visible.Select(x=>x.Source).Distinct().Take(2).Count()<2;
        foreach(var item in visible)
            rows.Add(MediaEntry(item.Option,item.Title,item.Option==focus,item.Option.Id==state?.Effective,sharedSource));
        if(rows.Count==0)rows.Add(L("NoOptions",state==null?Unavailable:options.Count!=0?
            T("没有匹配的素材","沒有符合的素材","No matches","該当なし"):
            T("暂无可选素材","暫無可選素材","No resources available","選択できる素材がありません")));
        library.Add(G.List("Candidates",rows));
        if(results.Length>OptionsPerPage)library.Add(Paging(false,results.Length,OptionsPerPage));
        return focus;
    }

    private V PlaybackStage(ScopeRef scope,S section,PresentationChoices? state,PresentationOption? focus,string title)
    {
        var settingsRows=new List<V>();
        Controls(settingsRows,section,scope);
        var top=new List<V>();
        int master=settingsRows.FindIndex(x=>x.Key=="EnableRow");
        if(master>=0){top.Add(settingsRows[master]);settingsRows.RemoveAt(master);}
        bool hasOptions=MasterSwitchSlot(section)==S.SkillScene||scopes.IsAuthority&&CanEdit&&focus!=null||
            settings.GetEffectiveSetting("Core/Media."+section+".Sync",scope) is {IsSuccess:true,Value.Choices.Count:>1}||
            state?.LastObserved!=null||state?.Reason.Length>0;
        if(hasOptions||showOptions)
        {
            actions["ShowOptions"]=_=>showOptions=!showOptions;
            top.Add(G.DetailLink("ShowOptions",showOptions?ReturnToPreview:T("播放设置","播放設定","Playback settings","再生設定")));
        }
        var stage=new List<V>{G.DetailLine("PlaybackTools","detail.media-tools",top.ToArray())};
        if(state!=null)
        {
            bool off=master>=0&&top[0].Children.Any(c=>c.Key=="ToggleEnabled"&&!c.Selected);
            if(!off&&MasterSwitchSlot(section)==S.SkillScene)
                off=settings.GetEffectiveSetting("Core/Media."+section+(section==S.SkillScene?".Trigger":".Enabled"),scope)
                    is {IsSuccess:true,Value.EffectiveJson:"false"};
            var saved=state.Options.FirstOrDefault(o=>o.Id==state.Selection);
            string caption=off?T("已关闭，开启后使用　","已關閉，開啟後使用　","Off · Saved preference · ","オフ・保存済み　")+
                (state.Selection==null?T("默认设置","預設設定","Default","既定"):saved is {Available:true}?Caption(saved,false):Unavailable):
                focus!=null&&focus.Id==state.Effective&&state.Selection==null?
                    T("正在使用来源推荐的素材","正在使用來源推薦的素材","Using the provider default","提供元の既定の素材を使用中"):
                (state.Inherited&&state.Effective==state.Selection?
                T("沿用通用设置　","沿用通用設定　","Inherited · ","共通設定　"):T("当前使用　","目前使用　","Current · ","現在　"))+CurrentName(state);
            var current=new List<V>{L("Effective",caption)};
            if(state.Selection!=null&&!state.Inherited)
                current.Add(Button("Reset",subject=="*"?T("恢复默认","恢復預設","Reset","初期設定"):
                    T("移除覆盖","移除覆蓋","Remove override","個別設定を解除"),()=>Write(state,null),CanEdit));
            stage.Add(G.DetailLine("Current","detail.media-current",current.ToArray()));
        }
        var receipt=active.Length!=0&&media.GetPlayback(active) is {IsSuccess:true} playing&&playing.Value.Audience==PresentationAudience.Personal?
            playing.Value:null;
        bool live=receipt?.Status is PresentationStatus.Checking or PresentationStatus.Loading or PresentationStatus.Playing;
        if(showOptions)
        {
            if(state!=null)
            {
                if(focus!=null&&media is IPresentationSyncApi sync)
                {
                    var allowed=sync.CanShare(scope,section,focus.Id);
                    if(allowed.IsSuccess)
                        settingsRows.Add(G.DetailNote("AllowedSync","detail.aside",allowed.Value?
                            T("正常触发时，此素材允许同步。","正常觸發時，此素材允許同步。","This resource can sync when triggered.","通常再生で同期できます。"):
                            T("正常触发时，此素材仅在本机播放。","正常觸發時，此素材僅在本機播放。","This resource plays locally when triggered.","通常再生はローカルのみです。")));
                }
                AddRecent(settingsRows,state);
                if(state.Reason.Length!=0)settingsRows.Add(L("EffectiveReason",state.Reason));
                if(state.Selection!=null&&state.Selection!=state.Effective&&state.Options.FirstOrDefault(o=>o.Id==state.Selection) is {} saved)
                    settingsRows.Add(L("SavedSelection",T("已保存　","已儲存　","Saved · ","保存済み　")+Caption(saved,false)));
                if(scopes.IsAuthority&&CanEdit&&focus!=null)
                {
                    settingsRows.Add(G.Section("RoomTitle",T("房主试演","房主試演","Host rehearsal","ホスト試演")));
                    GroupPlayback(settingsRows,section,state,focus);
                }
            }
            if(settingsRows.Count==0)settingsRows.Add(L("EmptySettings",T("请先选择可用素材","請先選擇可用素材",
                "Choose an available resource first.","使用する素材を選択してください。")));
            stage.Add(G.List("PlaybackSettings",new[]{G.Preferences("PlayerOptions",settingsRows)}));
        }
        else
        {
            var poster=OptionImage("PreviewImage",scope,section,subject,focus);
            var emblem=section switch{S.BattleMusic=>GuiMediaSymbol.Record,S.CardSound=>GuiMediaSymbol.Speaker,
                S.Voice=>GuiMediaSymbol.Microphone,_=>GuiMediaSymbol.Film};
            stage.Add(G.MediaArt("Artwork",emblem,poster));
        }
        if(focus!=null&&state!=null)
        {
            bool changed=state.Inherited||state.Selection!=focus.Id;
            string source=SkinSource(focus.Resource);
            string note=receipt==null?source:receipt.Reason.Length!=0?receipt.Reason:Status(receipt.Status);
            stage.Add(G.DetailBlock("Track","detail.media-caption",G.DetailNote("NowSelected","detail.media-title",title),
                G.DetailNote("TrackInfo","detail.media-subtitle",note)));
            var listen=live?StopButton(section):Button("Preview",IsSound(section)?T("试听","試聽","Listen","試聴"):SkinPreviewText,
                ()=>{pendingOption=focus;Play(section,true);},CanEdit);
            string applyLabel=changed&&state.Effective==focus.Id?
                T("固定使用","固定使用","Always use","固定する"):changed?ApplyText:T("已应用","已套用","Applied","適用済み");
            var apply=Button("Save",applyLabel,()=>{
                pendingOption=focus;
                if(Ready(section,false))Write(state,focus.Id);
            },CanEdit&&changed,true);
            stage.Add(G.DetailLine("Transport","detail.media-transport",listen,apply));
        }
        else
        {
            if(pendingOption!=null)stage.Add(state!=null&&state.Options.Any(o=>Same(o,pendingOption))?FilteredChoice():
                L("ChangedSource",T("素材已更换，请重新选择。","素材已更換，請重新選擇。","Source changed. Choose again.","素材が変更されました。選び直してください。")));
            else stage.Add(L("EmptyHint",state==null?Unavailable:state.Options.Count==0?
                T("安装提供对应素材的资源包后，即可在这里选择。","安裝提供對應素材的資源包後，即可在這裡選擇。",
                    "Install a compatible resource pack to choose a replacement.","対応する素材パックを追加すると選択できます。"):
                T("请选择可用素材","請選擇可用素材","Select an available resource","使用可能な素材を選んでください")));
            if(live)stage.Add(StopButton(section));
        }
        return G.DetailBlock("PreviewPane","detail.media-stage",stage.ToArray());
    }

    private V StopButton(S channel)=>Button("Skip",IsSound(channel)?
        T("停止试听","停止試聽","Stop listening","試聴を停止"):T("停止预览","停止預覽","Stop preview","プレビューを停止"),StopAudition,CanEdit);
}
