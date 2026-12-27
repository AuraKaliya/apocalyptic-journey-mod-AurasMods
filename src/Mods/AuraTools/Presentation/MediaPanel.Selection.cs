using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private bool Ready(PresentationSlot section,bool includeBackup)
    {
        var latest=media.GetPresentationChoices(open!.Value,section,subject);
        if(latest.IsSuccess&&latest.Value.Options.Any(o=>Same(o,pendingOption))&&
            (!includeBackup||backupOption==null||latest.Value.Options.Any(o=>Same(o,backupOption))))return true;
        ResetPending();
        message=T("素材已更换，请重新选择。","素材已更換，請重新選擇。",
            "This resource changed. Select it again.","素材が変更されました。選び直してください。");
        return false;
    }

    private void AddRecent(List<ViewComponent> rows,PresentationChoices state)
    {
        if(state.LastObserved is not string observed)return;
        var shown=state.Options.FirstOrDefault(o=>o.Id==observed||o.Resource==observed||
            o.Version!=null&&o.Id+" · "+o.Version==observed);
        string? caption=shown!=null?Caption(shown):
            observed is "原生图标" or "原生外观" or "当前原地图外观"?T("原版","原版","Original","標準"):null;
        if(caption!=null&&caption!=Unavailable)
            rows.Add(GuiControls.Label("LastObserved",T("最近一次实际呈现　","最近一次實際呈現　",
                "Last shown · ","前回の表示　")+caption));
    }

    private void CurrentPreference(List<ViewComponent> rows,PresentationChoices state)
    {
        if(!skinEditor||subject=="*"||optionQuery.Length>0||state.Options.Count>OptionsPerPage)
            rows.Add(GuiControls.Label("Effective",T("当前生效　","目前生效　","Current · ","現在　")+CurrentName(state)));
        if(state.Selection!=null&&(state.Inherited||state.Effective!=state.Selection))
        {
            var saved=state.Options.FirstOrDefault(o=>o.Id==state.Selection);
            rows.Add(GuiControls.Label("SavedSelection",(state.Inherited?
                T("沿用通用设置　","沿用通用設定　","Inherited · ","共通から継承　"):
                T("个人设置　","個人設定　","Preference · ","個人設定　"))+(saved==null?Unavailable:Caption(saved))));
        }
        if(state.Reason.Length>0)rows.Add(GuiControls.Label("EffectiveReason",state.Reason));
        if(slot!=PresentationSlot.BattlefieldBackdrop)AddRecent(rows,state);
        if(state.Selection!=null&&!state.Inherited)
            rows.Add(Button("Reset",subject=="*"?
                T("恢复默认设置","恢復預設設定","Restore defaults","初期設定に戻す"):
                T("移除本对象设置","移除此對象設定","Remove override","個別設定を解除"),()=>Write(state,null),CanEdit));
    }

    private string SkinSource(string? image)
    {
        if(image==null)return Unavailable;
        if(image.StartsWith("personal:",StringComparison.Ordinal))return "个人素材";
        if(GameMedia.TryResolveAddress(image,out _,out _)||PresentationAssets.TryNativeMusic(image,out _,out _))return T("游戏本体","遊戲本體","Base game","ゲーム本編");
        return ResourceId.TryParse(image,out var id)?id.Provider.Value:Unavailable;
    }

    private ViewComponent SkinRow(ViewComponent title,string id,ViewComponent? image,string source,bool current,bool selected)
    {
        var status=current?T("使用中","使用中","In use","使用中"):selected?
            T("已选中","已選取","Selected","選択中"):title.Enabled?"":Unavailable;
        return GuiControls.DetailBlock("Candidate/"+id,"detail.candidate",title,
            image??GuiControls.Label("MissingSkin/"+id,MissingPortrait),GuiControls.Label("SkinSource/"+id,source),
            GuiControls.DetailNote("SkinStatus/"+id,current?"detail.current":selected?"detail.pending":"detail.status",status));
    }

    private ViewComponent FilteredChoice()=>GuiControls.Label("HiddenChoice",T(
        "待选素材不在本页，请重新选择或清空搜索。","待選素材不在本頁，請重新選擇或清空搜尋。",
        "Select a visible resource or clear the search.","素材を選び直すか検索をクリアしてください。"));

    private bool Options(List<ViewComponent> rows,PresentationChoices state,ScopeRef scope)
    {
        var filtered=GuiDirectory.Filter(state.Options.Select(o=>(Option:o,Name:Caption(o,!skinEditor))),
            optionQuery,item=>item.Name,item=>SkinSource(item.Option.Resource));
        rows.Add(GuiControls.Section("Options",skinEditor?T("皮肤选择","皮膚選擇","Choose a skin","スキン選択"):
            T("可选素材","可用素材","Resources","素材")+"　"+filtered.Length+(optionQuery.Length==0?"":" / "+state.Options.Count)));
        // The unmodified appearance is a current reference, never a made-up preference id.
        if(skinEditor&&subject!="*"&&state.Effective==null)
        {
            var original=RoleImage("SkinImage/Original",scope,subject,Original);
            rows.Add(SkinRow(GuiControls.Label("OriginalSkin",Original),"Original",original,SkinSource(original?.Resource),true,false));
        }
        if(state.Options.Count==0)
        {
            rows.Add(GuiControls.Label("NoOptions",skinEditor&&subject=="*"?
                T("暂无通用皮肤","暫無通用皮膚","No general skins","共通スキンはありません"):
                T("暂无可用素材","暫無可用素材","No resources available","使用可能な素材がありません")));
            return false;
        }
        if(state.Options.Count>6||optionQuery.Length!=0)
        {
            rows.Add(GuiControls.Search("OptionSearch",optionQuery,skinEditor?
                T("搜索皮肤","搜尋皮膚","Search skins","スキンを検索"):T("搜索素材","搜尋素材","Search resources","素材を検索"),optionGeneration));
            actions["OptionSearch"]=value=>{optionQuery=value??"";page=0;};
        }
        page=Math.Min(page,Math.Max(0,(filtered.Length-1)/OptionsPerPage));
        bool visible=false;
        foreach(var (option,name) in filtered.Skip(page*OptionsPerPage).Take(OptionsPerPage))
        {
            string key="Pick/"+option.Id;
            bool selected=Same(option,pendingOption),current=option.Available&&option.Id==state.Effective;
            visible|=selected&&option.Available;
            if(slot==PresentationSlot.BattlefieldBackdrop)
            {
                rows.Add(MediaEntry(option,name,selected,current,false));
                continue;
            }
            if(skinEditor)
                rows.Add(SkinRow(GuiControls.Choice(key,name,selected,option.Available),option.Id,
                    OptionImage("SkinImage/"+option.Id,scope,PresentationSlot.RoleSkin,subject,option),
                    SkinSource(option.Resource),current,selected));
            else
            {
                string description=option.Available?current?name+T(" · 当前"," · 目前"," · Current"," · 現在"):name:
                    name==Unavailable?name:name+" · "+Unavailable;
                rows.Add(GuiControls.Choice(key,description,selected,option.Available));
            }
            if(option.Available)actions[key]=_=>
            {
                StopAudition();message="";pendingOption=option;
                if(Same(option,backupOption))backupOption=null;
            };
        }
        if(filtered.Length==0)rows.Add(GuiControls.Label("NoMatch",T("没有匹配的素材","沒有符合的素材","No matches","該当なし")));
        if(filtered.Length>OptionsPerPage)rows.Add(Paging(false,filtered.Length,OptionsPerPage));
        return visible;
    }

    private ViewComponent Selection(ScopeRef scope,PresentationSlot section,(string Id,string Name)[] subjects,string current)
    {
        var list=new List<ViewComponent>();
        var preview=new List<ViewComponent>();
        ViewComponent? objects=null;
        if(!skinEditor)
        {
            objects=ObjectList(subjects,out bool visible);
            if(!visible)
            {
                var hint=GuiControls.Label("HiddenSubject",T("当前对象不在本页，请重新选择或清空搜索。","目前對象不在本頁，請重新選擇或清空搜尋。",
                    "Select a visible target or clear the search.","対象を選び直すか検索をクリアしてください。"));
                return GuiControls.DetailSplit("MediaBody",objects,GuiControls.List("PreviewPane",new[]{hint}),.255f);
            }
            preview.Add(GuiControls.Section("CurrentSubject",current));
        }
        var result=media.GetPresentationChoices(scope,section,subject);
        ViewComponent? frame=null,commands=null;
        if(!result.IsSuccess)preview.Add(GuiControls.Label("MediaError",Unavailable));
        else
        {
            var state=result.Value;
            bool onPage=Options(list,state,scope);
            CurrentPreference(preview,state);
            var selected=state.Options.FirstOrDefault(o=>Same(o,pendingOption));
            var effective=state.Options.FirstOrDefault(o=>o.Id==state.Effective&&o.Available);
            if(selected!=null)frame=OptionImage("PreviewImage",scope,section,subject,selected);
            else if(pendingOption==null)
            {
                if(skinEditor)frame=RoleImage("PreviewImage",scope,subject,current);
                frame??=OptionImage("PreviewImage",scope,section,subject,effective);
            }
            if(!skinEditor&&frame!=null)preview.Add(frame);
            if(selected!=null&&!onPage)preview.Add(FilteredChoice());
            else if(selected!=null)
            {
                var operations=SelectionActions(section,state,selected);
                if(skinEditor)
                    commands=GuiControls.DetailBlock("SkinActions","detail.actions",operations);
                else commands=GuiControls.DetailBlock("MediaSelectionActions","detail.actions",operations);
                Pending(preview,section,state,selected);
            }
            else if(pendingOption!=null)preview.Add(GuiControls.Label("ChangedSource",
                T("素材已更换，请重新选择。","素材已更換，請重新選擇。",
                    "This resource changed. Select it again.","素材が変更されました。選び直してください。")));
            else if(!skinEditor&&state.Options.Count!=0)
                preview.Add(GuiControls.Label("SelectionHint",IsSound(section)?
                    T("选择曲目或音效后可试听","選擇音訊後可試聽","Select a sound to listen","音声を選択して試聴できます"):
                    T("选择素材后可预览","選擇素材後可預覽","Select a resource to preview","素材を選択してプレビューできます")));
        }
        if(skinEditor)
        {
            var display=frame??GuiControls.Label("PreviewEmpty",subject=="*"?
                T("选择通用皮肤","選擇通用皮膚","Choose a general skin","共通スキンを選択"):
                T("暂无可用立绘","暫無可用立繪","No portrait available","立ち絵がありません"));
            list.AddRange(preview);
            commands??=GuiControls.DetailBlock("SkinActions","detail.actions",
                GuiControls.Label("SelectionHint",T("请选择皮肤","請選擇皮膚","Select a skin","スキンを選択してください")),
                GuiControls.DetailLine("SelectionActions","detail.buttons",
                    GuiControls.Action("Preview",SkinPreviewText,false),GuiControls.Primary("Save",ApplyText,false)));
            var side=GuiControls.DetailBlock("SkinInspector","detail.inspector",GuiControls.List("Candidates",list),commands);
            return GuiControls.DetailSplit("Compare",display,side,.625f);
        }
        var inspector=GuiControls.List("PreviewPane",preview);
        if(commands!=null)inspector=GuiControls.DetailBlock("MediaInspector","detail.media-pane",inspector,commands);
        var work=GuiControls.DetailSplit("Compare",GuiControls.List("Candidates",list),inspector,.46f);
        return GuiControls.DetailSplit("MediaBody",objects!,work,.255f);
    }

    private string SkinPreviewText=>T("预览","預覽","Preview","プレビュー");
    private string ApplyText=>T("应用","套用","Apply","適用");

    private ViewComponent[] SelectionActions(PresentationSlot section,PresentationChoices state,PresentationOption option)
    {
        bool changed=state.Inherited||state.Selection!=option.Id;
        var operations=new List<ViewComponent>();
        if(option.Id!="native:card")
        {
            var playing=active.Length>0&&media.GetPlayback(active) is {IsSuccess:true} r&&
                r.Value.Status is PresentationStatus.Checking or PresentationStatus.Loading or PresentationStatus.Playing;
            if(!playing||skinEditor)operations.Add(Button("Preview",IsSound(section)?
                T("试听","試聽","Listen","試聴"):SkinPreviewText,()=>Play(section,true),CanEdit&&!playing));
        }
        operations.Add(Button("Save",ApplyText,()=>{
            if(Ready(section,false))Write(state,option.Id);
        },CanEdit&&changed,true));
        if(!skinEditor)return new[]{
            GuiControls.Section("NowSelected",T("待选　","待選　","Selected · ","選択中　")+Caption(option)),
            GuiControls.TableRow("SelectionActions",operations.ToArray())};
        string caption=CanEdit&&changed?T("待应用　","待套用　","To apply · ","適用予定　"):
            T("已选中　","已選取　","Selected · ","選択中　");
        return new[]{GuiControls.Label("NowSelected",caption+Caption(option,false)),
            GuiControls.DetailLine("SelectionActions","detail.buttons",operations.ToArray())};
    }

    private void Pending(List<ViewComponent> rows,PresentationSlot section,PresentationChoices state,PresentationOption option)
    {
        if(option.Id=="native:card")return;
        if(option.SyncPolicy!=PresentationSyncPolicy.Inherit)
            rows.Add(GuiControls.Label("AllowedSync",option.SyncPolicy==PresentationSyncPolicy.Shareable?
                T("允许共享","允許共享","Shareable","共有可"):T("仅本地","僅本機","Local only","ローカルのみ")));
        if(section==PresentationSlot.CardMaterial)
        {
            if(media is ICardMaterialApi controls)MaterialControls(rows,controls,option);
            return;
        }
        if(section is PresentationSlot.RoleSkin or PresentationSlot.CardFrame or PresentationSlot.CardArtwork)return;
        if(scopes.IsAuthority)
        {
            actions["ShowOptions"]=_=>showOptions=!showOptions;
            rows.Add(GuiControls.DetailDisclosure("ShowOptions",
                T("统一演出","統一演出","Group playback","全員で再生"),showOptions));
            if(!showOptions)return;
            GroupPlayback(rows,section,state,option);
        }
    }

    private void GroupPlayback(List<ViewComponent> rows,PresentationSlot section,PresentationChoices state,PresentationOption option)
    {
        if(backupOption!=null)
        {
            bool valid=state.Options.Any(o=>Same(o,backupOption));
            rows.Add(GuiControls.Label("BackupName",T("备用　","備用　","Backup · ","予備　")+(valid?Caption(backupOption):Unavailable)));
            rows.Add(Button("ClearBackup",T("清除备用","清除備用","Clear backup","予備を解除"),()=>backupOption=null,CanEdit));
        }
        if(state.Options.Any(o=>o.Available&&o.Id!=option.Id&&o.Resource!=option.Resource))
            rows.Add(Button("Backup",T("设为备用素材","設為備用素材","Use as backup","予備に設定"),()=>backupOption=option,CanEdit&&!Same(option,backupOption)));
        rows.Add(GuiControls.SettingsRow("WaitRow",GuiControls.SettingsLabel("WaitLabel",T("等待所有人播放完毕或共同跳过",
            "等待所有人播放完畢或共同跳過","Wait for everyone to finish or skip","全員の視聴終了またはスキップを待つ")),
            GuiControls.Switch("Wait",wait?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),wait,CanEdit)));
        if(CanEdit)actions["Wait"]=_=>wait=!wait;
        bool withBackup=backupOption!=null&&backupOption.Id!=option.Id;
        rows.Add(Button("United",withBackup?
            T("全员试演（含备用）","全員試演（含備用）","Group playback with backup","選択した素材と予備を試す"):
            T("全员试演","全員試演","Play for everyone","選択した素材を試す"),()=>{pendingOption=option;Play(section,false);},CanEdit));
    }

    private void MaterialControls(List<ViewComponent> rows,ICardMaterialApi controls,PresentationOption option)
    {
        var parameters=controls.GetCardMaterialValues(open!.Value,subject,option.Id);
        if(!parameters.IsSuccess){rows.Add(GuiControls.Label("MaterialError",Unavailable));return;}
        var values=parameters.Value;
        foreach(var setting in values.Parameters)
        {
            var value=values.Values[setting.Property];
            var suffix="/"+setting.Property;
            rows.Add(GuiControls.Label("Material"+suffix,setting.Title+"　"+value.ToString("0.###")));
            rows.Add(GuiControls.TableRow("Adjust"+suffix,
                Button("Less"+suffix,"−",()=>AdjustMaterial(controls,values,setting.Property,Math.Max(setting.Minimum,value-setting.Step)),CanEdit&&value>setting.Minimum),
                Button("More"+suffix,"＋",()=>AdjustMaterial(controls,values,setting.Property,Math.Min(setting.Maximum,value+setting.Step)),CanEdit&&value<setting.Maximum),
                Button("Original"+suffix,T("恢复","恢復","Reset","リセット"),()=>AdjustMaterial(controls,values,setting.Property,null),CanEdit)));
        }
    }
}
