using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    // 预设记录的是玩家覆盖值，包括“跟随默认”。不能只比较当前显示值。
    private bool Selectable(PresetRow row)=>previewChanges.Contains(row.Key)&&row.Writer.HasValue&&row.Blocked==null&&
        !appliedPreset.Contains(row.Key)&&(row.Writer!=SettingWriter.Host||sharedTicket==null&&rejectedFields.Length==0);

    private Result<Unit> TogglePresetGroup(string key)
    {
        var ids=previewPlan?.Rows.Where(row=>Selectable(row)&&key=="Bulk/"+row.Writer).Select(row=>row.Key).ToArray();
        if(ids==null||ids.Length<2)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,SourceUnavailable);
        if(ids.All(selectedPreset.Contains))selectedPreset.ExceptWith(ids);else selectedPreset.UnionWith(ids);
        return Refresh();
    }
    private readonly HashSet<string> previewChanges=new(StringComparer.Ordinal);
    private readonly HashSet<string> appliedPreset=new(StringComparer.Ordinal);
    private string RetryText=>T("重发原申请","重送原申請","Resend request","再送信");
    private string SettingTitle(string key)=>menuItems.TryGetValue("field:"+key,out var item)&&item.Field!=null
        &&item.Title!=key?MenuText(item.Title):settingsSnapshot.FirstOrDefault(f=>f.Key==key&&f.DeclarationAvailable) is {} known?
            MenuText(known.Title):T("未识别的设置","無法識別的設定","Unknown setting","不明な設定");
    private string SettingValue(string key,string? json)
    {
        if(json==null||json=="null")return T("默认","預設","Default","既定値");
        if(json=="true")return T("开启","開啟","On","オン");
        if(json=="false")return T("关闭","關閉","Off","オフ");
        var value=Display(json);
        if(key.StartsWith("Core/Media.",StringComparison.Ordinal)&&key.EndsWith(".Sync",StringComparison.Ordinal))
            return value switch{
                "Local"=>T("仅本地","僅本機","Local","ローカル"),
                "Shareable"=>T("可共享","可共享","Shareable","共有可"),
                "FollowDeclaration"=>T("按声明","按聲明","Per declaration","宣言に従う"),
                _=>SourceUnavailable};
        if(IsMediaMap(key))return MapSummary(key,value);
        if(menuItems.TryGetValue("field:"+key,out var item)&&item.Field?.Kind==SettingValueKind.Resource||IsMediaOption(key,out _))
        {
            if(value.Length==0)return T("默认","預設","Default","既定値");
            if(value==item?.Field?.NativeResource||value=="native:card")return T("原版","原版","Original","標準");
            return previewNames.TryGetValue((key,value),out var name)?name.Resolve(language):SourceUnavailable;
        }
        return value;
    }

    private void Presets(List<ViewComponent> items)
    {
        if(detailId!="page:shared")
        {
            if(!tools.On(context,"Presets"))
            {
                items.Add(Label("DisabledPresets",DisabledPresets));
                if(detailId=="page:presets")
                {
                    if(listError.HasValue)items.Add(Label("PresetLibraryUnavailable",PresetError(listError.Value)));
                    else foreach(var entry in presetEntries)
                        items.Add(GuiControls.SettingsLabel("SavedPreset/"+items.Count,entry.Document+(entry.IsReadable?"":" · "+UnreadableText)));
                }
                return;
            }
            if(detailId=="page:presets"&&presetPage!=PresetPage.Preview){RenderPresetLibrary(items);return;}
            if(detailId=="page:import")items.Add(Button("ChoosePreset",ChooseFileText,picker!=null&&fileChoice==null&&sharedTicket==null));
        }
        if(previewPlan==null)return;
        if(frozenSourceName.Length>0)items.Add(Label("File",frozenSourceName));
        if(imported?.Notices.Count>0)items.Add(Label("ModuleNote",T("其他模块的内容将保留。","其他模組的內容將保留。","Other modules will stay unchanged.","他のモジュールは変更されません。")));
        var rows=previewPlan.Rows.Where(r=>previewChanges.Contains(r.Key)||appliedPreset.Contains(r.Key)).ToArray();
        if(rows.Length==0)items.Add(Label("NoChanges",T("设置已相同。","設定已相同。","Settings already match.","設定に違いはありません。")));
        foreach(var group in rows.GroupBy(r=>r.Writer))
        {
            var label=group.Key switch
            {
                SettingWriter.Personal=>T("个人设置","個人設定","Personal settings","個人設定"),
                SettingWriter.Host=>T("共享设置","共用設定","Shared settings","共有設定"),
                _=>SourceUnavailable
            };
            var pending=group.Where(x=>Selectable(x)).ToArray();
            int picked=pending.Count(x=>selectedPreset.Contains(x.Key));
            var heading=GuiControls.Section("Group/"+group.Key,label+(pending.Length>0?"    "+picked+" / "+pending.Length:""));
            items.Add(pending.Length<2?heading:GuiControls.ContextBar("GroupTools/"+group.Key,heading,
                Button("Bulk/"+group.Key,picked==pending.Length?T("取消全选","取消全選","Deselect all","すべて解除"):T("全选本组","全選本組","Select group","すべて選択"))));
            if(group.Key.HasValue&&groupResults.TryGetValue(group.Key.Value,out var outcome))items.Add(Label("Result/"+group.Key,outcome));
            foreach(var item in group)
            {
                if(appliedPreset.Contains(item.Key))continue;
                string title=SettingTitle(item.Key);
                if(item.Blocked!=null)
                {
                    items.Add(Label("Change/"+item.Key,title+" · "+(item.SourceAvailable?ApplyError(item.Blocked.Code):SourceUnavailable)));
                    continue;
                }
                string before=SettingValue(item.Key,item.CurrentJson),after=SettingValue(item.Key,item.ProposedJson);
                if(IsMediaMap(item.Key)&&before==after&&item.CurrentJson!=item.ProposedJson)
                    after=T("更新配置","更新設定","Update preferences","設定を更新");
                if(item.CurrentJson==item.ProposedJson&&item.ProposedJson!=null)
                    after=T("固定为 ","固定為 ","Set explicitly to ","固定 ")+after;
                string change=title+"   "+before+" → "+after;
                bool waiting=item.Writer==SettingWriter.Host&&sharedTicket!=null;
                bool selected=selectedPreset.Contains(item.Key);
                var choice=GuiControls.CheckBox("Pick/"+item.Key,change,selected,
                    !waiting&&!(item.Writer==SettingWriter.Host&&rejectedFields.Length!=0));
                items.Add(waiting&&selected?choice.WithAction(GuiActionRole.CheckBox,selected:true,waiting:true):choice);
            }
            if(group.Key==SettingWriter.Host&&sharedTicket!=null)
                items.Add(Button("RetryShared",RetryText));
            else if(group.Key==SettingWriter.Host&&rejectedFields.Length>0)
                items.Add(Button("ReplanShared",T("重新预览共享设置","重新預覽共用設定","Review shared settings","共有設定を再確認")));
            else if(group.Key.HasValue&&group.Any(i=>i.Blocked==null&&!appliedPreset.Contains(i.Key)))
            {
                bool MayRemove(PresetRow row)=>row.Blocked==null&&!appliedPreset.Contains(row.Key)&&
                    selectedPreset.Contains(row.Key)&&MayLowerLimit(row.CurrentJson,row.ProposedJson);
                if(group.Any(i=>IsRecordLimit(i.Key)&&MayRemove(i)))
                    items.Add(GuiControls.DetailNote("RetentionWarning","detail.warning",RetentionWarning));
                if(group.Any(i=>IsLogLimit(i.Key)&&MayRemove(i)))
                    items.Add(GuiControls.DetailNote("LogRetentionWarning","detail.warning",LogRetentionWarning));
                string action=group.Any(i=>i.RequiresHostRequest)?T("向主机申请","向主機申請","Request from host","ホストに申請"):
                    T("确认应用","確認套用","Apply changes","変更を適用");
                int count=picked;
                items.Add(GuiControls.Primary("Apply/"+group.Key,action+" · "+count,count>0));
            }
        }
        if(detailId=="page:presets"&&presetFocus.Length==0)
            presetFocus=items.FirstOrDefault(i=>i.Enabled&&i.Key.StartsWith("Pick/",StringComparison.Ordinal))?.Key??"";
    }
}
