using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using V=Aura.Core.Api.Presentation.ViewComponent;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private V FieldWindow(ScopeRef scope)
    {
        const PresentationSlot section=PresentationSlot.BattlefieldBackdrop;
        var back=allMedia?Button("Back",T("音画分类","音畫分類","Categories","カテゴリ"),()=>Select(null)):null;
        var header=MediaHeader(section,back);
        var controls=new List<V>{G.Section("FieldSettings",T("个人表现","個人表現","Personal settings","個人設定"))};
        bool Writable(SettingSnapshot f)=>CanEdit&&f.DeclarationAvailable&&f.CanWrite&&f.Writer!=SettingWriter.Host;
        const string path="Core/Media.Scenery.";
        bool Toggle(string name,string title,bool fallback)
        {
            var read=settings.GetEffectiveSetting(path+name,scope);
            if(!read.IsSuccess){controls.Add(G.Label("Missing"+name,title+" · "+Unavailable));return fallback;}
            var field=read.Value;
            bool on=field.EffectiveJson=="true",edit=Writable(field);
            string id="Field/"+name;
            if(edit)preferences[id]=(field,on?"false":"true");
            controls.Add(G.SettingsRow(id+"Row",G.SettingsLabel(id+"Title",title),G.Switch(id,
                on?T("开启","開啟","On","オン"):T("关闭","關閉","Off","オフ"),on,edit)));
            return on;
        }
        bool enabled=Toggle("Enabled",T("启用场地表现","啟用場地表現","Field visuals","戦場の演出"),true);
        bool background=Toggle("Background",T("显示场地背景","顯示場地背景","Show background","背景を表示"),true);
        Toggle("ReducedMotion",T("减少动态效果","減少動態效果","Reduce motion","動きを軽減"),false);
        var intensity=settings.GetEffectiveSetting(path+"Intensity",scope);
        var inv=CultureInfo.InvariantCulture;
        if(intensity.IsSuccess&&decimal.TryParse(intensity.Value.EffectiveJson,NumberStyles.Float,inv,out var strength))
        {
            var field=intensity.Value;
            var caption=T("光效强度","光效強度","Light intensity","光の強さ");
            bool restore=field.PlayerJson!=null&&Writable(field);
            if(restore)preferences["Field/Restore"]=(field,null);
            controls.Add(G.SettingsRow("StrengthRow",G.SettingsLabel("StrengthTitle",caption),
                G.DetailNote("StrengthValue","detail.value",Math.Round(strength*100).ToString(inv)+"%"),
                G.Action("Field/Restore",T("还原","還原","Reset","戻す"),restore)));
            controls.Add(new V("Field/Intensity",ComponentKind.Slider,enabled:Writable(field),fraction:(double)strength,accessibleName:caption));
            if(Writable(field))actions["Field/Intensity"]=raw=>
            {
                if(!CanEdit||!decimal.TryParse(raw,NumberStyles.Float,inv,out var x)||x<0||x>1)return;
                var changed=MediaPreference.Save(settings,ops,scopes.LocalPlayer,scope,field,Math.Round(x,2).ToString(inv));
                message=changed.IsSuccess?"":changed.Error.Message;
            };
        }
        controls.Add(G.DetailNote("BadgeRule","detail.aside",T("只影响本机画面，徽章与层数始终可见。","只影響本機畫面，徽章與層數始終可見。",
            "Local visuals only. Badges and stacks stay visible.","ローカル表示のみ。バッジと累積数は常時表示。")));
        var general=media.GetPresentationChoices(scope,section,"*");
        if(general.IsSuccess&&general.Value.Selection!=null)
            controls.Add(Button("Field/ClearGlobal",T("清除通用场地外观","清除通用場地外觀","Clear global override","共通の背景を解除"),
                ()=>Write(general.Value,null),CanEdit));
        var pane=new List<V>();
        var objects=Subjects(scope,section);
        pane.Add(G.Section("FieldChoices",!enabled?
            T("场地预览 · 战斗中已关闭场地表现","場地預覽 · 戰鬥中已關閉場地表現","Preview · Visuals off in combat","プレビュー · 戦闘では演出オフ"):
            !background?T("场地预览 · 战斗中保留原背景","場地預覽 · 戰鬥中保留原背景","Preview · Original background in combat","プレビュー · 戦闘では元の背景"):
            T("场地预览","場地預覽","Field preview","戦場プレビュー")));
        if(objects.Length==0)
            pane.Add(G.Label("NoFields",T("当前没有提供场地外观的 MOD。","目前沒有提供場地外觀的 MOD。","No field artwork is installed.","戦場の外観がありません。")));
        else
        {
            if(subject=="*")Target(objects[0].Id);
            bool valid=objects.Any(o=>o.Id==subject);
            if(objects.Length>3||!valid||objects.Length==1)
                pane.Add(TargetPicker(objects,false,T("场地","場地","Field","戦場")));
            else
                pane.Add(G.Segments("FieldSubjects",objects.Select(item=>Pick("FieldTarget/"+item.Id,item.Name,item.Id==subject,
                    ()=>{if(item.Id!=subject)Target(item.Id);})).ToArray()));
            if(!valid)pane.Add(L("FieldMissing",Unavailable));
            else
            {
                var result=media.GetPresentationChoices(scope,section,subject);
                if(result.IsSuccess)
                {
                    var state=result.Value;
                    var selected=state.Options.FirstOrDefault(o=>Same(o,pendingOption));
                    var current=state.Options.FirstOrDefault(o=>o.Available&&o.Id==state.Effective);
                    var display=pendingOption==null?current??state.Options.FirstOrDefault(o=>o.Available):selected;
                    if(display!=null)
                        pane.Add(new V("FieldPreview",VisualPose.Battlefield(scope,subject,display),Caption(display,false)));
                    else pane.Add(G.Label("FieldMissing",pendingOption==null?Unavailable:
                        T("素材已更换，请重新选择。","素材已更換，請重新選擇。","Source changed. Choose again.","素材が変更されました。選び直してください。")));
                    if(state.Options.Count>1||state.Selection!=null||current==null||pendingOption!=null)
                    {
                        bool onPage=Options(pane,state,scope);
                        CurrentPreference(pane,state);
                        if(selected!=null&&!onPage)pane.Add(FilteredChoice());
                        else if(selected!=null)pane.Add(Button("Save",ApplyText,()=>{
                            if(Ready(section,false))Write(state,selected.Id);
                        },CanEdit&&(state.Inherited||selected.Id!=state.Selection),true));
                    }
                }
                else pane.Add(G.Label("FieldError",Unavailable));
            }
        }
        var body=G.DetailSplit("FieldBody",G.List("FieldControls",new[]{G.Preferences("FieldSheet",controls)}),
            G.List("FieldArtwork",new[]{G.Preferences("FieldImages",pane)}),.37f);
        return G.Detail("MediaRoot",GuiDetailLayout.Resources,header,body,message.Length==0?null:G.Label("Notice",message),
            optionQuery.Length!=0&&actions.ContainsKey("OptionSearch")?"OptionSearch":back?.Key,
            optionQuery.Length!=0?ClearSearch:
            back!=null?T("返回音画分类","返回音畫分類","Categories","カテゴリ"):T("返回妙妙工具","返回妙妙工具","Back to tools","ツールに戻る"));
    }
}
