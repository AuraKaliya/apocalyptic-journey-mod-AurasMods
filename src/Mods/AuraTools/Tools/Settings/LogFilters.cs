using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private readonly IRuntimeDiagnosticsApi? logDiagnostics;
    private readonly Dictionary<string,Func<string?,Result<Unit>>> tagActions=new(StringComparer.Ordinal);
    private string openTags="",tagQuery="";
    private int tagPage;
    private bool customTags;
    private string[] tagChoices=Array.Empty<string>();
    private static readonly char[] Separators={',','，','|'};
    private static string[] TagList(string value)=>TraceFilters.Parse(value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    private static bool LimitedTrace(string key)=>key is "Core/Diagnostics.Providers" or "Core/Diagnostics.Categories" or "Core/Diagnostics.Systems";
    private string TagLimit=>T("追踪范围最多 64 项，请移除部分内容后再保存。","追蹤範圍最多 64 項，請移除部分內容後再儲存。",
        "A trace filter accepts up to 64 entries. Remove entries before saving.","追跡対象は64件までです。一部削除して保存してください。");

    private IEnumerable<string> KnownTags(string id)
    {
        if(id=="Categories")return Enum.GetNames(typeof(LogCategory));
        if(id=="Providers")
        {
            var registered=settingsSnapshot.Where(x=>x.DeclarationAvailable).Select(x=>x.Key.Split('/')[0]);
            var health=logDiagnostics?.GetHealth(context);
            return health is {IsSuccess:true}?registered.Concat(health.Value.Select(x=>x.Provider)):registered;
        }
        if(id=="Systems")
        {
            var data=logDiagnostics?.QueryDiagnostics(context,null,"",100);
            return data is {IsSuccess:true}?data.Value.Entries.Select(x=>x.System):Array.Empty<string>();
        }
        // Command labels are private. Never mine file contents to discover them.
        return settingsSnapshot.Where(x=>x.Key is "Core/Diagnostics.IncludeCommands" or "Core/Diagnostics.ExcludeCommands")
            .SelectMany(x=>TagList(Display(x.EffectiveJson)));
    }

    private bool TagField(List<ViewComponent> rows,SettingSnapshot field,MenuItem item,string label,string value,bool editable,
        Func<string,string> key,Func<ViewComponent> restore)
    {
        if(field.Key is not ("Core/Diagnostics.Providers" or "Core/Diagnostics.Categories" or "Core/Diagnostics.Systems"
            or "Core/Diagnostics.IncludeCommands" or "Core/Diagnostics.ExcludeCommands"))return false;
        string id=field.Key.Substring(field.Key.IndexOf('.')+1),root="Tags/"+id;
        var typed=TraceFilters.Parse(value);
        bool overflow=LimitedTrace(field.Key)&&typed.Length>TraceFilters.Capacity;
        var selected=(overflow?typed.Take(TraceFilters.Capacity):typed).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        bool expanded=openTags==id;
        string Caption(string name)=>id!="Categories"?name:name switch{
            "Bootstrap"=>T("启动","啟動","Bootstrap","起動"),"Lifecycle"=>T("生命周期","生命週期","Lifecycle","ライフサイクル"),
            "Registration"=>T("注册","註冊","Registration","登録"),"Business"=>T("业务","業務","Business","処理"),
            "Data"=>T("数据","資料","Data","データ"),"Network"=>T("网络","網路","Network","通信"),
            "Resource"=>T("资源","資源","Resources","リソース"),"GUI"=>T("界面","介面","Interface","画面"),
            "Performance"=>T("性能","效能","Performance","性能"),_=>name};
        string summary=selected.Length==0?(id=="ExcludeCommands"?T("无","無","None","なし"):T("全部","全部","All","すべて")):
            string.Join("、",selected.Take(2).Select(Caption))+(selected.Length>2?"  +"+(selected.Length-2):"");
        tagActions[root]=_=>{
            openTags=expanded?"":id;tagQuery="";tagPage=0;customTags=false;
            if(!expanded)tagChoices=KnownTags(id).Where(x=>!string.IsNullOrWhiteSpace(x)&&x.IndexOfAny(Separators)<0)
                .Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToArray();
            return Refresh();
        };
        rows.Add(GuiControls.Fold(root,label.Split('（','(')[0].TrimEnd()+"    ·    "+summary,expanded,Body));
        return true;

        IEnumerable<ViewComponent> Body()
        {
            if(overflow)yield return GuiControls.DetailNote(root+"/Limit","detail.warning",TagLimit);
            var options=tagChoices.Concat(selected).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(options.Length>0)
            {
                tagActions[root+"/List/Query"]=input=>{tagQuery=input??"";tagPage=0;return Refresh();};
                tagActions[root+"/List/Pages/Prev"]=_=>{tagPage=Math.Max(0,tagPage-1);return Refresh();};
                tagActions[root+"/List/Pages/Next"]=_=>{tagPage++;return Refresh();};
                var checks=options.Select((name,index)=>{
                    string action=key("Tag"+index);
                    bool on=selected.Contains(name,StringComparer.OrdinalIgnoreCase);
                    if(editable&&!overflow)tagActions[action]=_=>EditField("Edit",field,string.Join(",",on?
                        selected.Where(x=>!x.Equals(name,StringComparison.OrdinalIgnoreCase)):selected.Append(name)));
                    return GuiControls.CheckBox(action,Caption(name),on,editable&&!overflow);
                });
                yield return GuiControls.MultiSelect(root+"/List",tagQuery,checks,tagPage,10,language,editGeneration);
            }
            bool custom=options.Length==0||overflow;
            if(!custom)
            {
                tagActions[root+"/Manual"]=_=>{customTags=!customTags;return Refresh();};
                var toggle=GuiControls.DetailDisclosure(root+"/Manual",T("手动填写","手動填寫","Edit labels manually","手動で入力"),customTags);
                yield return field.PlayerJson==null?toggle:GuiControls.DetailLine(root+"/ManualRow","detail.check",toggle,restore());
                if(!customTags)yield break;
            }
            var controls=new List<ViewComponent>{GuiControls.SettingsLabel(root+"/Custom",label),
                new ViewComponent(key("Edit"),ComponentKind.ConfirmedInput,value,enabled:editable,accessibleName:MenuText(item.Title))};
            if(custom&&field.PlayerJson!=null)controls.Add(restore());
            yield return GuiControls.SettingsRow("Row/"+item.Key,controls.ToArray());
        }
    }
}
