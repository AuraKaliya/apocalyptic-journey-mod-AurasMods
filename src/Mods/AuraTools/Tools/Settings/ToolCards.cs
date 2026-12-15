using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Tools.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private readonly HashSet<string> expanded=new(StringComparer.Ordinal);
    private static string ModuleId(MenuItem item)=>item.Position.Category.Id+"/"+item.Position.Group.Id;
    private IEnumerable<MenuItem> InCategory(SettingsDirectory.Category c)=>menuItems.Values
        .Where(i=>c.Id==layout.Initial||i.Position.Category==c);
    private int ModuleCount(SettingsDirectory.Category c)=>InCategory(c).Select(ModuleId).Distinct().Count();

    private ViewComponent Entry(MenuItem item)
    {
        string reason=item.Tool?.Unavailable??"";
        return Button("Open/"+item.Key,item.Key=="page:import"?T("预览","預覽","Preview","確認")+"  ›":T("打开","開啟","Open","開く")+"  ›",reason.Length==0);
    }
    private string Summary(string module)
    {
        string Value(string field)=>menuItems.TryGetValue("field:"+field,out var item)?item.Field?.EffectiveJson?.Trim('"')??"":"";
        string count=module switch
        {
            "gameplay/refresh"=>Value("AuraTools/Tools.RefreshLimit"),
            "gameplay/meal"=>Value("AuraTools/Tools.FeastLimit"),
            "records/data"=>Value("Core/Records.Detail"),
            _=>""
        };
        if(count.Length==0)return "";
        if(module=="records/data")return count switch
        {
            "详细"=>T(count,"詳細","Detailed","詳細"),
            "完整"=>T(count,"完整","Full","完全"),
            "基础"=>T(count,"基礎","Basic","基本"),
            _=>""
        };
        if(module=="gameplay/refresh")return count=="0"?T("不限","不限","Unlimited","無制限"):
            T(count+" 次",count+" 次","×"+count,count+" 回");
        return T("最多 "+count+" 份","最多 "+count+" 份","≤ "+count,count+" 個まで");
    }

    private void DrawModules(List<ViewComponent> rows,SettingsDirectory.Category active)
    {
        if(active.Id==layout.Fallback&&!InCategory(active).Any())
        {
            rows.Add(Label("NoExtensions",T("暂无扩展工具","暫無擴充工具","No extensions available","拡張ツールはありません")));
            return;
        }
        var modules=InCategory(active).OrderBy(i=>Array.IndexOf(layout.Categories,i.Position.Category))
            .ThenBy(i=>i.Position.Order).ThenBy(i=>i.Position.Group.Id,StringComparer.Ordinal)
            .ThenBy(i=>i.Key,StringComparer.Ordinal).GroupBy(ModuleId);
        string section="";
        foreach(var module in modules)
        {
            var pos=module.First().Position;
            var group=pos.Group;
            if(active.Id==layout.Initial&&section!=pos.Category.Id)
            {
                section=pos.Category.Id;
                rows.Add(GuiControls.Section("Section/"+section,MenuText(pos.Category.Title)));
            }
            var enabled=module.FirstOrDefault(i=>i.Key==group.Toggle)?.Field;
            var primary=module.FirstOrDefault(i=>i.Key==group.Entry);
            ViewComponent? toggle=null;
            if(enabled!=null&&enabled.Kind==SettingValueKind.Boolean)
            {
                string key="Toggle/"+enabled.Key+"@"+editGeneration+"/"+enabled.Revision.Value+"/"+enabled.DeclarationRevision.Value;
                displayedFields.Add(key,enabled);
                toggle=GuiControls.Switch(key,SettingValue(enabled.Key,enabled.EffectiveJson),enabled.EffectiveJson=="true",
                    enabled.CanWrite||enabled.CanRequestHostChange);
            }
            var details=module.Where(i=>i.Key!=group.Toggle&&i!=primary).ToArray();
            bool fold=details.Length!=0||enabled?.PlayerJson!=null;
            bool show=fold&&expanded.Contains(active.Id+"/"+module.Key);
            string summary=Summary(module.Key);
            string heading=MenuText(group.Title)+(summary.Length>0?"  ·  "+summary:"");
            rows.Add(GuiControls.ToolCard(module.Key,heading,pos.Category.Icon??"",fold?show:null,
                toggle,primary==null?null:Entry(primary)));
            if(primary?.Tool?.Unavailable is {Length:>0} reason)
                rows.Add(GuiControls.SettingsLabel("Unavailable/"+module.Key,reason));
            if(!show)continue;
            if(enabled?.PlayerJson!=null)
            {
                string key="Reset/"+enabled.Key+"@"+editGeneration+"/"+enabled.Revision.Value+"/"+enabled.DeclarationRevision.Value;
                displayedFields.Add(key,enabled);
                rows.Add(Button(key,ResetText+" · "+MenuText(group.Title),enabled.CanWrite||enabled.CanRequestHostChange));
            }
            foreach(var item in details)
            {
                if(item.Field!=null)FieldRow(rows,item);
                else rows.Add(GuiControls.SettingsRow("Row/"+item.Key,GuiControls.SettingsLabel("Name/"+item.Key,Caption(item)+
                    (item.Tool?.Unavailable is {Length:>0} hint?"\n"+hint:"")),Entry(item)));
            }
        }
    }
}
