using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Tools.Settings;

namespace AuraTools.Presentation;

internal enum OpeningScope { Unavailable, None, Global, PerRole }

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

    private string DescriptionOf(string module,int count)
    {
        switch(module)
        {
            case "gameplay/advisor":return T("启用顾问、调整提醒方式和战术风格。","啟用顧問、調整提醒方式和戰術風格。","Enable advice and choose alerts and tactics.","顧問の有効化、通知、戦術を設定します。");
            case "extensions/projection":return T("设置自己控制的魔女投影如何决策。","設定自己控制的魔女投影如何決策。","Configure decisions for your own projection.","自分が操作する投影の行動方針を設定します。");
            case "gameplay/start":return T("设置开局卡牌与遗物","設定開局卡牌與遺物","Choose starting cards and relics","初期カードと遺物を選ぶ");
            case "gameplay/random":return T("在备战时提供「？」选项。选择问号后随机决定职业或使魔。","在備戰時提供「？」選項。選擇問號後隨機決定職業或使魔。","Choose ? during preparation for a random class or familiar.","準備画面の「？」で職業や使い魔をランダムに選べます。");
            case "gameplay/cards":return T("设计效果蓝图与绘制卡面","設計效果藍圖與繪製卡面","Design effects and card art","効果の設計とカードの作画");
            case "gameplay/refresh":return T("重新抽取战斗奖励中的卡牌。每次结算单独计算刷新次数。","重新抽取戰鬥獎勵中的卡牌。每次結算單獨計算次數。","Reroll card rewards. The limit resets for each battle reward.","戦闘報酬のカードを引き直します。回数は報酬ごとにリセットされます。");
            case "gameplay/meal":return T("一次享用多份食物，统一结算并播放一次演出。","一次享用多份食物，統一結算並播放一次演出。","Enjoy a batch of meals with one animation.","複数の料理をまとめて食べ、演出を一度だけ再生します。");
            case "gameplay/vault":return T("从冒险地图快捷打开保险箱","從冒險地圖快捷開啟保險箱","Open the safe from the map","冒険マップから金庫を開く");
            case "media/skin":return T("更换角色形象","更換角色形象","Choose character appearances","キャラクターの外見を変更");
            case "media/visual":return T("选择卡框、卡面与动态材质","選擇卡框、卡面與動態材質","Frames, artwork and materials","枠・絵柄・動的素材を設定");
            case "media/scenery":return T("选择场地外观和环境光效。关闭后仍显示场地徽章。","選擇場地外觀和環境光效。關閉後仍顯示場地徽章。","Choose scenery and lighting. The field badge stays visible.","戦場の背景と光を設定。オフでもバッジは表示されます。");
            case "media/music":return T("选择战斗时播放的音乐","選擇戰鬥時播放的音樂","Choose music for combat","戦闘時の音楽を選ぶ");
            case "media/sfx":return T("替换使用卡牌时的声音","替換使用卡牌時的聲音","Change card sounds","カード使用時の音を変更");
            case "media/scenes":return T("在商店、休息或备战界面打开场景工坊，拖动组件调整布局。","在商店、休息或備戰介面拖動組件。","Edit the layout in the shop, at rest or in preparation.","ショップ・休憩・準備画面で配置を変更");
            case "media/tactics":return T("战斗中点击表情旁的战术按钮，点选或拖向目标。","在戰鬥中點選或拖向目標。","Click a signal or drag it to a target in combat.","戦闘中に合図を選択、または対象にドラッグ");
            case "media/emoji":return T("绘制、收藏与发送表情","繪製、收藏與傳送表情","Create, collect and send emoji","絵文字の作成・保存・送信");
            case "media/voice":return T("选择角色语音","選擇角色語音","Choose character voices","ボイスを選ぶ");
            case "media/rolecg":return T("设置技能、美餐与濒死演出","設定技能、美餐與瀕死演出","Skill, meal and near-death scenes","スキル・食事・瀕死時の演出");
            case "media/cardcg":return T("设置出牌演出","設定出牌演出","Choose card animations","カードの演出を選ぶ");
            case "records/data":return T("为冒险历程、战斗统计和回放记录数据。更改记录级别后，从下一场战斗开始使用。","為冒險歷程、戰鬥統計和回放記錄資料。變更記錄等級後，從下一場戰鬥開始使用。","Record adventures, statistics and replays. Detail changes apply to the next battle.","冒険・戦闘統計・リプレイの記録です。記録レベルは次の戦闘から反映されます。");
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

    private readonly HashSet<string> searchExpanded=new(StringComparer.Ordinal);
    private readonly HashSet<string> searchCollapsed=new(StringComparer.Ordinal);
    private string categoryFocus="";
    private readonly HashSet<string> visibleSearchDetails=new(StringComparer.Ordinal);

    internal Action? ReadOpeningSummary;
    internal Func<OpeningScope>? OpeningSummary;
    private string Summary(string module,bool? enabled)
    {
        if(module=="gameplay/start"&&OpeningSummary!=null)
        {
            var scope=OpeningSummary();
            if(scope==OpeningScope.Unavailable)
                return enabled==true?T("开局方案暂不可读取","開局方案暫時無法讀取","Loadout unavailable","設定を読み込めません"):"";
            if(scope==OpeningScope.None)
                return enabled==true?T("尚无生效方案，下次使用游戏默认","尚無生效方案，下次使用遊戲預設","No loadout applied · Game defaults","未適用 · 次回は初期設定"):"";
            string mode=scope==OpeningScope.PerRole?T("按角色配置","依角色設定","By character","キャラ別"):T("全局配置","全域設定","Global","全体設定");
            return enabled==true?mode:T("已设为","已設為","Configured · ","設定値 · ")+mode;
        }
        string Value(string field)=>menuItems.TryGetValue("field:"+field,out var item)?item.Field?.EffectiveJson?.Trim('"')??"":"";
        if(module=="media/scenery")
        {
            if(enabled==false)return T("仅显示场地徽章","僅顯示場地徽章","Badge only","バッジのみ");
            bool backdrop=Value("Core/Media.Scenery.Background")!="false";
            if(decimal.TryParse(Value("Core/Media.Scenery.Intensity"),System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,out var power)&&power<=0)
                return backdrop?T("场地背景 · 光效关闭","場地背景 · 光效關閉","Scenery · Effects off","背景 · 光なし"):T("仅显示场地徽章","僅顯示場地徽章","Badge only","バッジのみ");
            var art=!backdrop?T("仅环境光效","僅環境光效","Effects only","光のみ"):T("场地背景","場地背景","Scenery","背景");
            return Value("Core/Media.Scenery.ReducedMotion")=="true"?art+T(" · 减少动态"," · 減少動態"," · Reduced motion"," · 動き軽減"):art;
        }
        string value=module switch
        {
            "gameplay/refresh"=>Value("AuraTools/Tools.RefreshLimit"),
            "gameplay/meal"=>Value("AuraTools/Tools.FeastLimit"),
            "records/data"=>Value("Core/Records.Detail"),
            "system/logs"=>Value("Core/Diagnostics.Mode"),
            _=>""
        };
        if(value.Length==0)return "";
        if(module=="records/data"&&enabled==false)
            return T("已设为"+MenuText(value)+"，开启后从下场战斗起记录","已設為"+MenuText(value)+"，開啟後從下場戰鬥起記錄",
                MenuText(value)+" · Next battle after enabling",MenuText(value)+" · 有効化後の次の戦闘から記録");
        string caption=module switch
        {
            "gameplay/refresh"=>value=="0"?T("不限次数","不限次數","Unlimited rerolls","回数無制限"):
                T($"每次奖励 {value} 次",$"每次獎勵 {value} 次",$"{value} per reward",$"報酬ごとに {value} 回"),
            "gameplay/meal"=>T($"每批最多 {value} 份",$"每批最多 {value} 份",$"Up to {value} per batch",$"一度に最大 {value} 食"),
            "records/data"=>T("下场战斗 · ","下場戰鬥 · ","Next battle · ","次の戦闘 · ")+MenuText(value),
            _=>MenuText(value)
        };
        return enabled==false?T("已设为","已設為","Configured · ","設定値 · ")+caption:caption;
    }

    private HoverTable ModuleHelp(string title,string module,int count,bool? enabled,bool configurable,string reason)
    {
        var rows=new List<string[]>{new[]{DescriptionOf(module,count)}};
        if(module=="records/data")rows.Add(new[]{RetentionWarning});
        else if(enabled==false&&configurable)
            rows.Add(new[]{module is "gameplay/start" or "gameplay/refresh" or "gameplay/meal"?
                T("关闭时也可调整设置，开启后生效。","關閉時也可調整設定，開啟後生效。","Edit while off. Changes apply when enabled.","オフの間も設定でき、オンにすると適用されます。"):
                T("关闭时也可查看设置。","關閉時也可查看設定。","You can view settings while off.","オフの間も設定を確認できます。")});
        if(reason.Length!=0)rows.Add(new[]{reason});
        return new HoverTable(title,new[]{T("功能说明","功能說明","About","機能説明")},rows);
    }

    private void DrawModules(List<ViewComponent> rows,SettingsDirectory.Category active)
    {
        bool searching=searchText.Length!=0;
        visibleSearchDetails.Clear();
        if(!searching&&active.Id==layout.Fallback&&!InCategory(active).Any())
        {
            rows.Add(Label("NoExtensions",T("暂无扩展工具","暫無擴充工具","No extensions available","拡張ツールはありません")));
            return;
        }
        var modules=(searching?menuItems.Values.AsEnumerable():InCategory(active))
            .OrderBy(i=>Array.IndexOf(layout.Categories,i.Position.Category)).ThenBy(i=>i.Position.Order)
            .ThenBy(i=>i.Position.Group.Id,StringComparer.Ordinal).ThenBy(i=>i.Key,StringComparer.Ordinal).GroupBy(ModuleId);
        string section="";
        foreach(var module in modules)
        {
            var pos=module.First().Position;
            var group=pos.Group;
            var enabled=module.FirstOrDefault(i=>i.Key==group.Toggle)?.Field;
            var primary=module.FirstOrDefault(i=>i.Key==group.Entry);
            var secondary=module.Where(i=>i.Key!=group.Toggle&&i!=primary).ToArray();
            string heading=MenuText(group.Title);
            bool? on=enabled==null?null:enabled.EffectiveJson=="true";
            string summary=Summary(module.Key,on);
            if(group.Id.StartsWith("provider.",StringComparison.Ordinal))
            {
                heading=group.Title switch{"Core"=>T("基础功能","基礎功能","Core features","基本機能"),
                    "AuraTools"=>MenuText("妙妙工具"),_=>heading};
                int count=secondary.Length;
                summary=T($"{count} 项设置",$"{count} 項設定",$"{count} settings",$"{count} 件の設定");
            }
            if(primary?.Tool?.Unavailable is {Length:>0} reason)
                summary=MenuText(reason);
            // A registered editor owns its controls. Keep unmatched, withdrawn or unavailable
            // items reachable on the card. Searching a field still uses its original row.
            bool dedicated=group.Entry is "page:records" or "page:logs"||
                pos.Category.Id=="media"&&primary?.Tool is {Unavailable.Length:0}&&
                secondary.All(i=>i.Field is {DeclarationAvailable:true} field&&
                    (field.Key is "Core/Emoji.Share" or "Core/Media.SkillScene.Trigger" or "Core/Media.SkillScene.ReducedMotion" or
                        "Core/Media.MealScene.Enabled" or "Core/Media.LowHealthScene.Enabled"||
                     field.Key.StartsWith("Core/Media.Scenery.",StringComparison.Ordinal)||field.Key.EndsWith(".Sync",StringComparison.Ordinal)||MediaSetting(field,out _)));
            bool reveal=false;
            if(searching)
            {
                bool top=SettingsDirectory.Matches(searchText,heading,group.Title,summary,MenuText(pos.Category.Title),
                    DescriptionOf(module.Key,secondary.Length))||module.Any(i=>(i.Key==group.Entry||i.Key==group.Toggle)&&Matches(i));
                var matched=secondary.Where(Matches).ToArray();
                if(!top&&matched.Length==0)continue;
                reveal=!(module.Key=="media/scenery"&&dedicated)&&matched.Length!=0&&
                    !SettingsDirectory.Matches(searchText,heading,group.Title,MenuText(pos.Category.Title),pos.Category.Title);
                if(reveal)secondary=matched;
            }
            if((searching||active.Id==layout.Initial)&&section!=pos.Category.Id)
            {
                section=pos.Category.Id;
                rows.Add(GuiControls.Section("Section/"+section,MenuText(pos.Category.Title)));
            }
            ViewComponent? toggle=null;
            if(enabled!=null&&enabled.Kind==SettingValueKind.Boolean)
            {
                string key="Toggle/"+enabled.Key+"@"+editGeneration+"/"+enabled.Revision.Value+"/"+enabled.DeclarationRevision.Value;
                displayedFields.Add(key,enabled);
                toggle=GuiControls.Switch(key,SettingValue(enabled.Key,enabled.EffectiveJson),on==true,
                    enabled.CanWrite||enabled.CanRequestHostChange);
            }
            bool fold=secondary.Length!=0&&(!dedicated||reveal);
            bool show=fold&&(searching?
                !searchCollapsed.Contains(module.Key)&&(reveal||searchExpanded.Contains(module.Key)):
                expanded.Contains(active.Id+"/"+module.Key));
            var body=new List<ViewComponent>();
            if(show&&searching)visibleSearchDetails.Add(module.Key);
            if(show&&searching&&secondary.Any(i=>IsRecordLimit(i.Field?.Key)))body.Add(Label("RetentionWarning",RetentionWarning));
            if(show&&searching&&secondary.Any(i=>IsLogLimit(i.Field?.Key)))body.Add(Label("LogRetentionWarning",LogRetentionWarning));
            if(show)foreach(var item in secondary)DrawSecondary(body,item);
            ViewComponent? restore=null;
            if(enabled!=null&&enabled.PlayerJson!=null)
            {
                string key="Reset/"+enabled.Key+"@"+editGeneration+"/"+enabled.Revision.Value+"/"+enabled.DeclarationRevision.Value;
                displayedFields.Add(key,enabled);
                restore=Button(key,ResetText+" · "+heading,enabled.CanWrite||enabled.CanRequestHostChange);
            }
            string disclosure=show?T("收起","收合","Collapse","閉じる"):T("展开","展開","Expand","開く");
            rows.Add(GuiControls.ToolCard(module.Key,heading,summary,group.Icon.Length!=0?group.Icon:pos.Category.Icon!,fold?show:null,
                toggle,primary==null?null:Entry(primary),body,disclosure+" "+heading,restore,
                ModuleHelp(heading,module.Key,secondary.Length,on,primary!=null||fold,primary?.Tool?.Unavailable??"")));
        }
        if(searching&&rows.Count==0)rows.Add(Label("Empty",T("全部分类中没有匹配项。","所有分類都沒有相符項目。","No matching settings.","該当する設定はありません。")));
    }

    private void DrawSecondary(List<ViewComponent> body,MenuItem item)
    {
        if(item.Field!=null)FieldRow(body,item);
        else body.Add(GuiControls.SettingsRow("Row/"+item.Key,GuiControls.SettingsLabel("Name/"+item.Key,Caption(item)+
            (item.Tool?.Unavailable is {Length:>0} hint?"\n"+MenuText(hint):"")),Entry(item)));
    }
}
