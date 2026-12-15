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
        string label=item.Key switch
        {
            "page:import"=>T("预览","預覽","Preview","確認"),
            "tool:AuraTools/Workshop"=>T("进入","進入","Enter","入る"),
            _ when item.Position.Group.Toggle!=null=>T("设置","設定","Settings","設定"),
            _=>T("打开","開啟","Open","開く")
        };
        return Button("Open/"+item.Key,label,reason.Length==0);
    }

    private string Summary(string module,int count)
    {
        string Value(string field)=>menuItems.TryGetValue("field:"+field,out var item)?item.Field?.EffectiveJson?.Trim('"')??"":"";
        switch(module)
        {
            case "gameplay/start":return T("设置开局卡牌与遗物","設定開局卡牌與遺物","Choose starting cards and relics","初期カードと遺物を選ぶ");
            case "gameplay/random":return T("随机选择职业与使魔","隨機選擇職業與使魔","Random class and familiar","職業と使い魔をランダムに選ぶ");
            case "gameplay/cards":return T("设计效果蓝图与绘制卡面","設計效果藍圖與繪製卡面","Design effects and card art","効果の設計とカードの作画");
            case "gameplay/refresh":
                string limit=Value("AuraTools/Tools.RefreshLimit");
                if(limit.Length==0)return T("刷新战斗奖励","重新整理戰鬥獎勵","Reroll combat rewards","戦闘報酬を再抽選");
                return limit=="0"?T("战斗奖励不限刷新次数","戰鬥獎勵不限重新整理次數","Unlimited reward rerolls","戦闘報酬の再抽選は無制限"):
                    T($"每次战斗奖励可刷新 {limit} 次",$"每次戰鬥獎勵可重新整理 {limit} 次",$"Rerolls per battle reward · {limit}",$"戦闘報酬の再抽選は {limit} 回");
            case "gameplay/meal":
                string meals=Value("AuraTools/Tools.FeastLimit");
                return meals.Length==0?T("一次享用多份食物","一次享用多份食物","Eat several dishes at once","まとめて食事"):
                    T($"一次最多享用 {meals} 份食物",$"一次最多享用 {meals} 份食物",$"Up to {meals} dishes at a time",$"一度に最大 {meals} 食");
            case "gameplay/vault":return T("从冒险地图快捷打开保险箱","從冒險地圖快捷開啟保險箱","Open the safe from the map","冒険マップから金庫を開く");
            case "media/skin":return T("更换角色形象","更換角色形象","Choose character appearances","キャラクターの外見を変更");
            case "media/visual":return T("选择卡框、卡面与动态材质","選擇卡框、卡面與動態材質","Frames, artwork and materials","枠・絵柄・動的素材を設定");
            case "media/music":return T("选择战斗时播放的音乐","選擇戰鬥時播放的音樂","Choose music for combat","戦闘時の音楽を選ぶ");
            case "media/sfx":return T("替换使用卡牌时的声音","替換使用卡牌時的聲音","Change card sounds","カード使用時の音を変更");
            case "media/emoji":return T("绘制、收藏与发送表情","繪製、收藏與傳送表情","Create, collect and send emoji","絵文字の作成・保存・送信");
            case "media/voice":return T("选择角色语音","選擇角色語音","Choose character voices","ボイスを選ぶ");
            case "media/rolecg":return T("设置技能、美餐与濒死演出","設定技能、美餐與瀕死演出","Skill, meal and near-death scenes","スキル・食事・瀕死時の演出");
            case "media/cardcg":return T("设置出牌演出","設定出牌演出","Choose card animations","カードの演出を選ぶ");
            case "records/data":
                string detail=Value("Core/Records.Detail");
                return detail switch{
                    "详细"=>T("详细记录","詳細記錄","Detailed recording","詳細記録"),
                    "完整"=>T("完整记录","完整記錄","Full recording","完全記録"),
                    "基础"=>T("基础记录","基礎記錄","Basic recording","基本記録"),
                    _=>T("选择记录内容","選擇記錄內容","Choose recording detail","記録内容を選ぶ")};
            case "records/dpt":return T("查看战斗贡献与伤害排行","查看戰鬥貢獻與傷害排行","Combat contributions and damage","戦闘の貢献度とダメージ");
            case "records/history":return T("回顾冒险中的旅程","回顧冒險中的旅程","Browse past adventures","冒険を振り返る");
            case "records/replays":return T("重看战斗与导出视频","重看戰鬥與匯出影片","Watch battles or export video","戦闘の再生と動画の出力");
            case "records/export":return T("保存冒险与战斗状态","儲存冒險與戰鬥狀態","Save adventure or combat state","冒険と戦闘の状態を保存");
            case "online/sync":return T("对照房主的 MOD 启用列表","對照房主的 MOD 啟用清單","Compare enabled mods with the host","ホストの有効な MOD と比較");
            case "online/lobby":return T("查看房间成员与连接情况","查看房間成員與連線情況","View players and connections","メンバーと接続状況を確認");
            case "online/version":return T("对照房间成员的版本与资源","對照房間成員的版本與資源","Compare versions and assets","バージョンと素材を照合");
            case "system/logs":return T("设置日志等级与保留范围","設定日誌等級與保留範圍","Log detail and retention","ログの詳細と保存期間");
            case "system/presets":return T("保存、载入与分享设置","儲存、載入與分享設定","Save, load and share settings","設定の保存・読込・共有");
            case "system/health":return T("查看诊断与内容来源","查看診斷與內容來源","Diagnostics and content sources","診断とコンテンツの提供元");
            default:return T($"{count} 项扩展设置",$"{count} 項擴充設定",$"Extension settings · {count}",$"拡張設定 {count} 件");
        }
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
            // A user override changes the value, never the shape or capabilities of the tool.
            bool fold=details.Length!=0;
            bool show=fold&&expanded.Contains(active.Id+"/"+module.Key);
            string heading=MenuText(group.Title);
            var body=new List<ViewComponent>();
            if(primary?.Tool?.Unavailable is {Length:>0} reason)
                body.Add(GuiControls.SettingsLabel("Unavailable/"+module.Key,reason));
            ViewComponent? restore=null;
            if(show)
            {
                foreach(var item in details)
                {
                    if(item.Field!=null)FieldRow(body,item);
                    else body.Add(GuiControls.SettingsRow("Row/"+item.Key,GuiControls.SettingsLabel("Name/"+item.Key,Caption(item)+
                        (item.Tool?.Unavailable is {Length:>0} hint?"\n"+hint:"")),Entry(item)));
                }
            }
            if(enabled!=null&&enabled.PlayerJson!=null&&(!fold||show))
            {
                string key="Reset/"+enabled.Key+"@"+editGeneration+"/"+enabled.Revision.Value+"/"+enabled.DeclarationRevision.Value;
                displayedFields.Add(key,enabled);
                var reset=Button(key,ResetText+" · "+heading,enabled.CanWrite||enabled.CanRequestHostChange);
                if(fold)body.Add(reset);
                else restore=reset;
            }
            string disclosure=show?T("收起","收合","Collapse","閉じる"):T("展开","展開","Expand","開く");
            rows.Add(GuiControls.ToolCard(module.Key,heading,Summary(module.Key,details.Length),
                group.Icon.Length!=0?group.Icon:pos.Category.Icon!,fold?show:null,
                toggle,primary==null?null:Entry(primary),body,disclosure+" "+heading,restore));
        }
    }
}
