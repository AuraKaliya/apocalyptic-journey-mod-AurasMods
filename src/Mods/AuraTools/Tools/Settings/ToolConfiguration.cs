using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    // Keep the directory's controls, permissions and revisions. Only the active group owns bindings.
    private static readonly string[] LogGroups={"logs","engine","commands","storage","trace","session"};
    private string logGroup="logs",logFocus="";
    private IEnumerable<MenuItem> FormItems(string module)=>menuItems.Values
        .Where(m=>ModuleId(m)==module&&m.Key!=m.Position.Group.Entry&&m.Key!=m.Position.Group.Toggle)
        .OrderBy(m=>m.Position.Order).ThenBy(m=>m.Key,StringComparer.Ordinal);

    private bool FormDisabled=>menuItems.TryGetValue(detailId,out var page)&&
        page.Position.Group.Toggle is string toggle&&menuItems.TryGetValue(toggle,out var field)&&field.Field?.EffectiveJson=="false";

    private ViewComponent FormTitle(ViewComponent title)=>FormDisabled?
        GuiControls.DetailLine("FormTitle","detail.title",title,GuiControls.DetailNote("DisabledTool","detail.status",
            T("已关闭","已關閉","Off","オフ"))):title;

    private void RecordingRows(List<ViewComponent> rows)
    {
        var fields=FormItems("records/data").ToArray();
        if(fields.FirstOrDefault(i=>i.Field?.Key=="Core/Records.Detail") is {} level)
        {
            rows.Add(GuiControls.Section("Group/0",T("记录内容","記錄內容","Recording detail","記録内容")));
            FieldRow(rows,level);
            rows.Add(GuiControls.DetailNote("RecordingScope","detail.hint",RecordingScope(Display(level.Field!.EffectiveJson))));
        }
        var limits=fields.Where(i=>i.Field?.Key!="Core/Records.Detail").ToArray();
        if(limits.Length==0)return;
        rows.Add(GuiControls.Section("Group/1",T("保留数量","保留數量","Retention","保存件数")));
        foreach(var item in limits)DrawSecondary(rows,item);
        if(limits.Any(i=>IsRecordLimit(i.Field?.Key)))rows.Add(GuiControls.DetailNote("RetentionWarning","detail.warning",RetentionWarning));
    }

    private string RecordingScope(string level)=>level switch
    {
        "基础"=>T("记录战斗结算与归属。","記錄戰鬥結算與歸屬。",
            "Record battle results and who contributed.","戦闘結果と貢献の内訳を記録します。"),
        "详细"=>T("记录战斗结算与归属、冒险历程和检查点。","記錄戰鬥結算與歸屬、冒險歷程和檢查點。",
            "Record battle results, contributions, adventure history and checkpoints.","戦闘結果と貢献の内訳、冒険の履歴とチェックポイントを記録します。"),
        "完整"=>T("记录战斗结算与归属、冒险历程、检查点及表现和声音线索。","記錄戰鬥結算與歸屬、冒險歷程、檢查點及演出和聲音線索。",
            "Record battle results, contributions, adventure history, checkpoints, and visual and audio cues.",
            "戦闘結果と貢献の内訳、冒険の履歴、チェックポイント、演出と音声の手がかりを記録します。"),
        _=>SourceUnavailable
    };

    private string FormCaption(MenuItem item)=>item.Field?.Key switch
    {
        "Core/Records.MaxAdventures"=>T("冒险记录","冒險記錄","Adventure records","冒険記録"),
        "Core/Records.MaxReplays"=>T("完整战斗回放","完整戰鬥回放","Full battle replays","完全な戦闘リプレイ"),
        "Core/Diagnostics.Metrics"=>T("独立性能统计","獨立效能統計","Performance metrics","個別の性能統計"),
        _=>Caption(item)
    };

    private ViewComponent? FormAside(SettingSnapshot field)=>field.Key switch
    {
        "Core/Records.Detail"=>GuiControls.DetailNote("Timing","detail.aside",FormDisabled?
            T("开启后从下一场战斗生效","開啟後從下一場戰鬥生效","From the next battle once enabled","有効化後の次の戦闘から反映"):
            T("从下一场战斗生效","從下一場戰鬥生效","From the next battle","次の戦闘から反映")),
        "Core/Records.MaxAdventures"=>GuiControls.DetailNote("AdventureUnit","detail.aside",T("条","筆","records","件")),
        "Core/Records.MaxReplays"=>GuiControls.DetailNote("ReplayUnit","detail.aside",T("场","場","battles","戦")),
        "Core/Diagnostics.Metrics"=>GuiControls.DetailNote("MetricsTiming","detail.aside",
            T("开启后从下一场战斗开始统计性能","開啟後從下一場戰鬥開始統計效能",
              "Battle metrics start next battle once enabled.","有効化後の次の戦闘から集計します。")),
        _=>null
    };

    private static string LogGroup(MenuItem item)
    {
        if(item.Field==null)return "session";
        string key=item.Field.Key;
        if(key.StartsWith("Core/Diagnostics.Unity",StringComparison.Ordinal))return "engine";
        return key switch
        {
            "Core/Diagnostics.GameMinimum"=>"engine",
            "Core/Diagnostics.Commands" or "Core/Diagnostics.IncludeCommands" or "Core/Diagnostics.ExcludeCommands"=>"commands",
            "Core/Diagnostics.StorageMiB" or "Core/Diagnostics.TraceMiB" or "Core/Diagnostics.FileName" or
                "Core/Diagnostics.Capacity" or "Core/Diagnostics.Interval" or "Core/Diagnostics.Retained"=>"storage",
            "Core/Diagnostics.Providers" or "Core/Diagnostics.Categories" or "Core/Diagnostics.Systems" or
                "Core/Diagnostics.Operation" or "Core/Diagnostics.Window"=>"trace",
            _=>"logs"
        };
    }

    private string LogGroupTitle(string id)=>id switch
    {
        "logs"=>T("写入内容","寫入內容","What to log","出力内容"),
        "engine"=>T("引擎日志","引擎日誌","Engine log","エンジンログ"),
        "commands"=>T("游戏指令","遊戲指令","Game commands","ゲームコマンド"),
        "storage"=>T("文件与容量","檔案與容量","Files and storage","ファイルと容量"),
        "trace"=>T("追踪范围","追蹤範圍","Trace filters","追跡範囲"),
        _=>T("当前场景诊断","目前場景診斷","Session diagnostics","現在の診断")
    };

    private Result<Unit> OpenLogForm()
    {
        openTags="";
        string query=searchText.Trim();
        string? named=LogGroups.FirstOrDefault(g=>LogGroupTitle(g).Equals(query,StringComparison.OrdinalIgnoreCase));
        var target=query.Length==0||named!=null?null:FormItems("system/logs").Where(Matches)
            .OrderByDescending(i=>MenuText(i.Title).Equals(query,StringComparison.OrdinalIgnoreCase))
            .ThenBy(i=>Array.IndexOf(LogGroups,LogGroup(i))).FirstOrDefault();
        logGroup=named??(target==null?"logs":LogGroup(target));
        logFocus=target!=null&&MenuText("文件日志").IndexOf(query,StringComparison.OrdinalIgnoreCase)<0?target.Key:"";
        return Result<Unit>.Success(Unit.Value);
    }

    private Result<Unit> SwitchLogGroup(string id)
    {
        if(detailId!="page:logs"||!LogGroups.Contains(id))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,SourceUnavailable);
        if(id==logGroup)return Result<Unit>.Success(Unit.Value);
        openTags="";logGroup=id;logFocus=status="";editGeneration++;
        return Refresh();
    }

    private ViewComponent LogBody(List<ViewComponent> rows)
    {
        var navigation=new List<ViewComponent>{GuiControls.Section("LogGroups",T("设置分组","設定分組","Settings groups","設定グループ"))};
        navigation.AddRange(LogGroups.Select(id=>GuiControls.Category("LogGroup/"+id,LogGroupTitle(id),logGroup==id)));
        string focus=logFocus.Length==0?"":"Row/"+logFocus;
        if(logFocus.StartsWith("tool:",StringComparison.Ordinal))focus="Open/"+logFocus;
        else if(logFocus is "field:Core/Diagnostics.Categories" or "field:Core/Diagnostics.Providers" or "field:Core/Diagnostics.Systems"
            or "field:Core/Diagnostics.IncludeCommands" or "field:Core/Diagnostics.ExcludeCommands")
            focus="Tags/"+logFocus.Substring(logFocus.IndexOf('.')+1);
        else if(logFocus.Length!=0&&menuItems.TryGetValue(logFocus,out var target)&&IsEngineType(target))
            focus=displayedFields.FirstOrDefault(p=>p.Value==target.Field&&p.Key.StartsWith("Toggle/",StringComparison.Ordinal)).Key??"";
        return GuiControls.DetailSplit("Detail/page:logs",
            GuiControls.List("LogNavigation",new[]{GuiControls.DetailBlock("LogGroupsPanel","detail.preference-nav",navigation.ToArray())}),
            new ViewComponent("LogContents/"+logGroup,ComponentKind.Scroll,resource:focus,
                children:new[]{GuiControls.DetailBlock("LogSheet/"+logGroup,"detail.preferences",rows.ToArray())}),.225f);
    }

    private static bool IsEngineType(MenuItem i)=>i.Field?.Key is "Core/Diagnostics.UnityAssert" or
        "Core/Diagnostics.UnityError" or "Core/Diagnostics.UnityException" or "Core/Diagnostics.UnityLog" or "Core/Diagnostics.UnityWarning";

    private void LogRows(List<ViewComponent> rows)
    {
        rows.Add(GuiControls.Section("Group/"+logGroup,LogGroupTitle(logGroup)));
        var fields=FormItems("system/logs").Where(i=>LogGroup(i)==logGroup).ToArray();
        foreach(var item in fields.Where(i=>!IsEngineType(i)))DrawSecondary(rows,item);
        if(fields.Any(i=>IsLogLimit(i.Field?.Key)))rows.Add(GuiControls.DetailNote("LogRetentionWarning","detail.warning",LogRetentionWarning));
        var types=fields.Where(IsEngineType).ToArray();
        if(types.Length==0)return;
        var options=new List<ViewComponent>();
        foreach(var item in types)FieldRow(options,item);
        string hint=types.All(i=>i.Field!.EffectiveJson=="false")?
            T("未选择消息类型，不会记录引擎日志。","未選擇訊息類型，不會記錄引擎日誌。",
                "No engine messages will be logged until you select at least one type.","種類が未選択のため、エンジンログは記録されません。"):
            T("开启后记录以下消息","開啟後記錄以下訊息","Message types to log when enabled","有効化すると記録するメッセージ");
        rows.Add(GuiControls.DetailBlock("EngineTypes","detail.subgroup",
            GuiControls.DetailNote("EngineTypesHint","detail.hint",hint),GuiControls.DetailGrid("EngineOptions",options,3,220)));
    }

    private string ChoiceTitle(SettingSnapshot field,string value)
    {
        if(field.Key=="Core/Records.Detail")return MenuText(value);
        if(!field.Key.StartsWith("Core/Diagnostics.",StringComparison.Ordinal))return value;
        return value switch
        {
            "Off"=>T("关闭","關閉","Off","オフ"),
            "ErrorsOnly"=>T("仅错误","僅錯誤","Errors only","エラーのみ"),
            "All"=>MenuText("全部"),
            "Info"=>T("信息","資訊","Info","情報"),
            "Warning"=>T("警告","警告","Warning","警告"),
            "Error"=>T("错误","錯誤","Error","エラー"),
            "Critical"=>T("严重","嚴重","Critical","重大"),
            "Trace"=>T("追踪","追蹤","Trace","トレース"),
            "Debug"=>T("调试","偵錯","Debug","デバッグ"),
            _=>MenuText(value)
        };
    }

    private const string RefreshCount="AuraTools/Tools.RefreshLimit";
    private static bool BoundedInteger(SettingSnapshot field)=>field.Kind==SettingValueKind.Integer&&
        field.Minimum.HasValue&&field.Maximum.HasValue&&field.Choices.Count==0;
    private static bool Integer(string? text,out decimal number)=>decimal.TryParse(text,NumberStyles.Integer,CultureInfo.InvariantCulture,out number);

    private ViewComponent NumberField(SettingSnapshot field,Func<string,string> key,string value,bool edit)
    {
        bool optional=field.Key==RefreshCount;
        decimal min=field.Minimum!.Value,max=field.Maximum!.Value;
        bool valid=Integer(value,out var actual)&&actual>=min&&actual<=max;
        var unlimited=optional?GuiControls.Choice(key("Unlimited"),T("不限","不限","Unlimited","無制限"),valid&&actual==0,edit):null;
        return GuiControls.Stepper("Stepper/"+field.Key,
            Button(key("Decrease"),"−",edit&&valid&&actual>(optional?1:min)),
            new ViewComponent(key("Edit"),ComponentKind.ConfirmedInput,value,enabled:edit,
                accessibleName:SettingTitle(field.Key)+"  "+min+"–"+max),
            Button(key("Increase"),"＋",edit&&valid&&actual<max),unlimited);
    }

    private Result<Unit> ChangeNumber(SettingSnapshot setting,string command,string? text)
    {
        if(!BoundedInteger(setting))return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"设置已更新。");
        decimal min=setting.Minimum!.Value,max=setting.Maximum!.Value;
        bool valid=Integer(command=="Edit"?text:setting.EffectiveJson,out var value)&&value>=min&&value<=max;
        if(valid)
        {
            switch(command)
            {
                case "Decrease":valid=value>(setting.Key==RefreshCount?1:min);if(valid)value--;break;
                case "Increase":valid=value<max;if(valid)value++;break;
                case "Unlimited":valid=setting.Key==RefreshCount;value=value==0?1:0;break;
            }
        }
        if(valid)
        {
            string next=value.ToString("0",CultureInfo.InvariantCulture);
            if(IsRetentionLimit(setting)&&MayLowerLimit(setting.EffectiveJson,next))
                return ConfirmRetention(setting,next);
            return Save(setting,next);
        }
        status=T($"请输入 {min} 到 {max} 的整数。",$"請輸入 {min} 至 {max} 的整數。",
            $"Enter a whole number from {min} to {max}.",$"{min}～{max} の整数を入力してください。");
        Refresh();
        return Result<Unit>.Failure(CoreErrorCode.InvalidInput,status);
    }

    private static bool IsRecordLimit(string? key)=>key is "Core/Records.MaxAdventures" or "Core/Records.MaxReplays";
    // DiagnosticWriter prunes personal logs and passes these three limits to SessionLog.Sweep.
    // Queue capacity only controls pending entries.
    private static bool IsLogLimit(string? key)=>key is "Core/Diagnostics.Retained" or "Core/Diagnostics.StorageMiB" or "Core/Diagnostics.TraceMiB";
    private static bool IsRetentionLimit(SettingSnapshot field)=>IsRecordLimit(field.Key)||IsLogLimit(field.Key);
    private static bool MayLowerLimit(string? before,string? after)=>
        !Integer(before,out var current)||!Integer(after,out var next)||next<current;
    private string LogRetentionWarning=>T("降低保留数量或存储上限后，写盘或轮转时可能删除超出的历史日志，删除后无法恢复。",
        "降低保留數量或儲存上限後，寫入或輪替時可能刪除超出的歷史日誌，刪除後無法復原。",
        "Lower limits may permanently delete older logs when logs are written or rotated.",
        "保存数や容量を減らすと、書き込みやローテーション時に上限を超えた過去のログが削除される場合があります。削除後は復元できません。");
    private string LogRetentionEffect(string key)=>key switch
    {
        "Core/Diagnostics.Retained"=>T("写盘或轮转时，可能删除超出保留数量的本人旧日志和以往运行日志。",
            "寫入或輪替時，可能刪除超出保留數量的個人舊日誌和以往執行日誌。",
            "Writing or rotating logs may delete older personal files and past session logs above this limit.",
            "書き込みやローテーション時に、保存数を超えた古い個人ログや過去の実行ログが削除される場合があります。"),
        "Core/Diagnostics.StorageMiB"=>T("写盘或轮转时，可能删除超出容量的旧常规日志和性能日志。",
            "寫入或輪替時，可能刪除超出容量的舊一般日誌和效能日誌。",
            "Writing or rotating logs may delete older regular and performance logs above this limit.",
            "書き込みやローテーション時に、容量を超えた古い通常ログと性能ログが削除される場合があります。"),
        _=>T("写盘或轮转时，可能删除超出容量的旧详细追踪日志。",
            "寫入或輪替時，可能刪除超出容量的舊詳細追蹤日誌。",
            "Writing or rotating logs may delete older detailed traces above this limit.",
            "書き込みやローテーション時に、容量を超えた古い詳細トレースログが削除される場合があります。")
    };
    private string RetentionWarning=>T("即使关闭数据记录，也会按上限自动清理超出的旧记录和回放。",
        "即使關閉資料記錄，也會按上限自動清理超出的舊記錄和回放。",
        "Older records and replays above the limits are removed automatically, even when recording is off.",
        "記録がオフでも、上限を超えた古い記録やリプレイは自動的に削除されます。");

    private Result<Unit> ConfirmRetention(SettingSnapshot setting,string? next)
    {
        // Reset resolves through layered defaults. Never infer the resulting limit from the built-in default.
        bool logs=IsLogLimit(setting.Key);
        string target=next??ResetText;
        string change=MenuText(setting.Title)+"   "+setting.EffectiveJson+" → "+target;
        string message=change+"\n"+(logs?LogRetentionEffect(setting.Key):RetentionWarning)+"\n"+T("清理后无法恢复。","清理後無法復原。",
            "Removed data can’t be recovered.","削除したデータは復元できません。");
        return ConfirmFieldChange(setting,next,logs?"AuraTools.LogRetention":"AuraTools.RecordRetention",
            logs?T("更改日志保留上限","變更日誌保留上限","Change log retention","ログ保存上限を変更"):
                T("更改保留上限","更改保留上限","Change retention limit","保存上限を変更"),
            message,T("确认更改","確認更改","Apply","変更する"));
    }

    private Result<Unit> ConfirmMapReset(SettingSnapshot setting)
    {
        string amount=MapSummary(setting.Key,Display(setting.PlayerJson));
        string message=MenuText(setting.Title)+"　"+amount+"\n"+
            T("将清除这组设置中所有个人选择，恢复默认值。清除后无法撤销。",
              "將清除這組設定中所有個人選擇，恢復預設值。清除後無法復原。",
              "All personal choices in this group will be cleared and reset to defaults. This cannot be undone.",
              "このグループの個人設定をすべて消去し、既定値に戻します。元に戻せません。");
        return ConfirmFieldChange(setting,null,"AuraTools.MediaReset",
            T("恢复整组设置","恢復整組設定","Reset this group","グループの設定をリセット"),message,
            T("恢复整组","恢復整組","Reset group","すべて戻す"));
    }

    private Result<Unit> ConfirmFieldChange(SettingSnapshot setting,string? next,string id,string title,string message,string apply)
    {
        var origin=context;
        var player=displayedPlayer;
        var request=new ChoiceRequest(id,origin,title,
            new[]{new ChoiceOption("cancel",CancelText),new ChoiceOption("apply",apply)},
            allowInspection:false,allowReselect:false).AsDialog(message,true);
        // Remount the confirmed input with the committed value. Escape and Cancel must drop the draft too.
        long editor=++editGeneration;
        var result=RequestFieldChoice(request,choice=>
        {
            if(choice=="cancel")return Result<Unit>.Success(Unit.Value);
            if(choice!="apply"||!open||!homeVisible||editGeneration!=editor||!context.Equals(origin)||
                !scopes.HasLocalPlayer||!player.Equals(scopes.LocalPlayer))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,PresetError(CoreErrorCode.ScopeClosed));
            return Save(setting,next,origin);
        });
        return result.IsSuccess?Refresh():result;
    }
}
