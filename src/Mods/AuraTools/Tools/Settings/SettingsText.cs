using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    private string language="zh-CN";
    private string T(string chinese,string traditional,string english,string japanese)=>
        new GuiText(chinese,traditional,english,japanese).Resolve(language);

    // 目录仍由 Directory.json 排序、分组及定位。只翻译固定文案，保留玩家起的名字。
    private string MenuText(string title)=>title switch
    {
        "配置预设"=>T(title,"設定預設","Presets","プリセット"),
        "预设库"=>T(title,"預設庫","Preset library","プリセット一覧"),
        "导入预设"=>T(title,"匯入預設","Import preset","プリセットを読み込む"),
        "启用工具预设库"=>T(title,"啟用工具預設庫","Enable preset library","プリセット一覧を有効にする"),
        "内容来源"=>T(title,"內容來源","Content sources","コンテンツの提供元"),
        "失效的设置"=>T(title,"失效的設定","Unavailable settings","利用できない設定"),
        "来源查询"=>T(title,"來源查詢","Find sources","提供元を検索"),
        "列出已发布资源"=>T(title,"列出已發布資源","Show published resources","公開済みの素材を表示"),
        "妙妙工具"=>T(title,"妙妙工具","AuraTools","AuraTools"),
        "视觉资源"=>T(title,"視覺資源","Visual assets","画像素材"),
        "声音与演出"=>T(title,"聲音與演出","Audio & scenes","音声と演出"),
        "表现偏好"=>T(title,"表現偏好","Presentation preferences","表示と演出の設定"),
        "全部音画资源"=>T(title,"全部影音資源","All media","すべての素材"),
        "卡框与牌底"=>T(title,"卡框與牌底","Card frames & backgrounds","カード枠と背景"),
        "立绘与皮肤"=>T(title,"立繪與外觀","Portraits & skins","立ち絵とスキン"),
        "音乐与音效"=>T(title,"音樂與音效","Music & sound effects","音楽と効果音"),
        "演出资源"=>T(title,"演出資源","Scene assets","演出素材"),
        "卡牌材质的个人参数"=>T(title,"卡牌材質的個人參數","Card material parameters","カードの質感設定"),
        "角色皮肤"=>T(title,"角色外觀","Character skin","キャラクタースキン"),
        "卡面"=>T(title,"卡面","Card artwork","カードイラスト"),
        "卡框"=>T(title,"卡框","Card frame","カード枠"),
        "战斗背景音乐"=>T(title,"戰鬥背景音樂","Battle music","戦闘BGM"),
        "出牌音效"=>T(title,"出牌音效","Card play sound","カード使用音"),
        "角色语音"=>T(title,"角色語音","Character voice","キャラクターボイス"),
        "技能 CG"=>T(title,"技能 CG","Skill scene","スキル演出"),
        "出牌 CG"=>T(title,"出牌 CG","Card scene","カード演出"),
        "美餐 CG"=>T(title,"美餐 CG","Meal scene","食事演出"),
        "模式封面"=>T(title,"模式封面","Mode cover","モードの表紙"),
        "模式选中封面"=>T(title,"模式選取封面","Selected mode cover","選択時のモードの表紙"),
        "战斗场地"=>T(title,"戰鬥場地","Battlefield","戦闘背景"),
        "战斗场地表现"=>T(title,"戰鬥場地表現","Field visuals","戦場の演出"),
        "显示场地背景"=>T(title,"顯示場地背景","Show background","背景を表示"),
        "减少场地动态效果"=>T(title,"減少場地動態效果","Reduce motion","動きを軽減"),
        "场地光效强度"=>T(title,"場地光效強度","Light intensity","光の強さ"),
        "地图节点图"=>T(title,"地圖節點圖","Map node art","マップの地点画像"),
        "祝福图标"=>T(title,"祝福圖示","Blessing icon","祝福アイコン"),
        "状态图标"=>T(title,"狀態圖示","Status icon","状態アイコン"),
        "敌人图鉴头像"=>T(title,"敵人圖鑑頭像","Bestiary portrait","敵図鑑の肖像"),
        "卡牌动态材质"=>T(title,"卡牌動態材質","Animated card material","カードの動的な質感"),
        "工具栏图标"=>T(title,"工具列圖示","Toolbar icon","ツールバーのアイコン"),
        _ when title.EndsWith(" · 指定对象",System.StringComparison.Ordinal)=>
            MenuText(title.Substring(0,title.Length-" · 指定对象".Length))+T(" · 指定对象"," · 指定對象"," · Per target","・対象別"),
        "创作素材"=>T(title,"創作素材","Creative assets","創作素材"),
        "战斗开场演出"=>T(title,"戰鬥開場演出","Battle intro","戦闘開始演出"),
        "乌娜的战斗轨道火"=>T(title,"烏娜的戰鬥軌道火","WuNa’s orbiting flames in battle","戦闘中にウナの周囲を巡る炎"),
        "搜索结果"=>T(title,"搜尋結果","Search results","検索結果"),
        "向主机申请"=>T(title,"向主機申請","Request host approval","ホストに申請"),
        "全部"=>T(title,"全部","All","すべて"),
        "游戏体验"=>T(title,"遊戲體驗","Gameplay","ゲーム体験"),
        "表现资源"=>T(title,"表現資源","Presentation","演出素材"),
        "对局记录"=>T(title,"對局記錄","Records","プレイ記録"),
        "联机工具"=>T(title,"連線工具","Multiplayer","マルチプレイ"),
        "战术顾问"=>T(title,"戰術顧問","Tactical advisor","戦術顧問"),
        "投影自动战斗"=>T(title,"投影自動戰鬥","Projection tactics","投影の自動戦闘"),
        "扩展工具"=>T(title,"擴充工具","Extensions","拡張ツール"),
        "系统数据"=>T(title,"系統資料","System","システム"),
        "自定义开局"=>T(title,"自訂開局","Starting loadout","初期装備"),
        "天选模式"=>T(title,"天選模式","Random selection","ランダム選択"),
        "卡牌工坊"=>T(title,"卡牌工坊","Card workshop","カード工房"),
        "卡牌刷新"=>T(title,"卡牌刷新","Reward rerolls","報酬の再抽選"),
        "每次奖励刷新次数"=>T(title,"每次獎勵重抽次數","Rerolls per reward","報酬ごとの再抽選回数"),
        "战斗记录级别（下一场生效）"=>T("记录级别","記錄等級","Recording detail","記録レベル"),
        "保留冒险记录数"=>T(title,"保留冒險記錄數","Adventures to retain","冒険の保存件数"),
        "保留完整战斗回放数"=>T(title,"保留完整戰鬥回放數","Full replays to retain","完全リプレイの保存件数"),
        "日志模式"=>T(title,"日誌模式","Log mode","ログモード"),
        "文件日志最低级别"=>T(title,"檔案日誌最低等級","Minimum log level","最低ログレベル"),
        "保留本人日志文件数"=>T(title,"保留個人日誌檔案數","Log files to retain","ログの保存件数"),
        "游戏异常日志最低等级"=>T(title,"遊戲異常日誌最低等級","Minimum game error level","ゲームエラーの最低ログレベル"),
        "独立性能统计（战斗统计下一场生效）"=>T(title,"獨立效能統計（戰鬥統計下一場生效）","Separate performance metrics (from next battle)","個別の性能統計（次の戦闘から）"),
        "追踪 MOD（逗号分隔）"=>T(title,"追蹤 MOD（逗號分隔）","Mods to trace (comma-separated)","追跡する MOD（カンマ区切り）"),
        "追踪类别（逗号分隔）"=>T(title,"追蹤類別（逗號分隔）","Categories to trace (comma-separated)","追跡する種類（カンマ区切り）"),
        "追踪系统或角色（逗号分隔）"=>T(title,"追蹤系統或角色（逗號分隔）","Systems or characters to trace (comma-separated)","追跡するシステム・キャラ（カンマ区切り）"),
        "追踪操作标识"=>T(title,"追蹤操作標識","Operation to trace","追跡する操作"),
        "详细追踪时段"=>T(title,"詳細追蹤時段","Detailed trace period","詳細な追跡期間"),
        "常规日志容量（MiB）"=>T(title,"一般日誌容量（MiB）","Regular log size (MiB)","通常ログ容量（MiB）"),
        "详细追踪容量（MiB）"=>T(title,"詳細追蹤容量（MiB）","Trace size (MiB)","詳細ログ容量（MiB）"),
        "记录日志写盘耗时"=>T(title,"記錄日誌寫入耗時","Measure log write time","ログ書き込み時間を測定"),
        "记录游戏引擎日志"=>T(title,"記錄遊戲引擎日誌","Include game engine messages","ゲームエンジンのログを記録"),
        "记录游戏指令日志"=>T(title,"記錄遊戲指令日誌","Include game commands","ゲームコマンドを記録"),
        "本场诊断"=>T(title,"本場診斷","Battle diagnostics","戦闘の診断"),
        "本局诊断"=>T(title,"本局診斷","Adventure diagnostics","冒険の診断"),
        "进入战斗后可用"=>T(title,"進入戰鬥後可用","Available during battle","戦闘中に利用できます"),
        "进入冒险后可用"=>T(title,"進入冒險後可用","Available during an adventure","冒険中に利用できます"),
        "引擎日志类型 Log"=>T("一般消息","一般訊息","Messages","通常メッセージ"),
        "引擎日志类型 Warning"=>T("警告","警告","Warnings","警告"),
        "引擎日志类型 Error"=>T("错误","錯誤","Errors","エラー"),
        "引擎日志类型 Exception"=>T("异常","例外","Exceptions","例外"),
        "引擎日志类型 Assert"=>T("断言","斷言","Assertions","アサーション"),
        "文件日志调用栈"=>T(title,"檔案日誌呼叫堆疊","Include stack traces","スタックトレースを含める"),
        "只记录这些指令标签（逗号分隔）"=>T(title,"只記錄這些指令標籤（逗號分隔）","Include tags (comma-separated)","記録対象のタグ（カンマ区切り）"),
        "排除这些指令标签（逗号分隔）"=>T(title,"排除這些指令標籤（逗號分隔）","Exclude tags (comma-separated)","除外するタグ（カンマ区切り）"),
        "本机日志文件名"=>T(title,"本機日誌檔案名稱","Local log filename","ログのファイル名"),
        "文件日志队列容量"=>T(title,"檔案日誌佇列容量","Log queue size","ログキュー容量"),
        "写盘间隔（毫秒）"=>T(title,"寫入間隔（毫秒）","Write interval (ms)","書き込み間隔（ミリ秒）"),
        "手动"=>T(title,"手動","Manual","手動"),
        "五分钟"=>T(title,"五分鐘","Five minutes","5分間"),
        "下一场战斗"=>T(title,"下一場戰鬥","Next battle","次の戦闘"),
        "本次冒险"=>T(title,"本次冒險","This adventure","今回の冒険"),
        "当前界面"=>T(title,"目前介面","Current screen","現在の画面"),
        "基础"=>T(title,"基礎","Basic","基本"),
        "详细"=>T(title,"詳細","Detailed","詳細"),
        "完整"=>T(title,"完整","Full","完全"),
        "标准"=>T(title,"標準","Standard","標準"),
        "诊断"=>T(title,"診斷","Diagnostics","診断"),
        "开发"=>T(title,"開發","Development","開発"),
        "每批食物上限"=>T(title,"每批食物上限","Dishes per batch","一度の食事数の上限"),
        "一键美餐"=>T(title,"一鍵美餐","One-click meal","まとめて食事"),
        "随身保险箱"=>T(title,"隨身保險箱","Safe shortcut","金庫"),
        "卡牌视觉"=>T(title,"卡牌視覺","Card visuals","カード外観"),
        "像素表情"=>T(title,"像素表情","Pixel emoji","ドット絵文字"),
        "角色 CG"=>T(title,"角色 CG","Character scenes","キャラクター CG"),
        "卡牌 CG"=>T(title,"卡牌 CG","Card scenes","カード CG"),
        "数据记录"=>T(title,"資料記錄","Recording","データ記録"),
        "DPT 统计"=>T(title,"DPT 統計","DPT statistics","DPT 統計"),
        "冒险历程"=>T(title,"冒險歷程","Adventure history","冒険履歴"),
        "战斗回放"=>T(title,"戰鬥回放","Battle replays","戦闘リプレイ"),
        "战斗样本与导出"=>T(title,"戰鬥樣本與匯出","Samples & export","戦闘サンプルと出力"),
        "MOD 配置同步"=>T(title,"MOD 設定同步","Sync enabled mods","MOD 設定の同期"),
        "大厅状态面板"=>T(title,"大廳狀態面板","Lobby status","ロビー状況"),
        "版本与资源一致性检查"=>T(title,"版本與資源一致性檢查","Version and resource check","バージョンと素材の照合"),
        "文件日志"=>T(title,"檔案日誌","File logging","ファイルログ"),
        "妙妙方案库"=>T(title,"妙妙方案庫","Preset library","プリセット"),
        "MOD 健康检查"=>T(title,"MOD 健康檢查","Mod health","MOD 診断"),
        _=>title
    };
    private string MenuHint(MenuItem item)=>item.Key switch
    {
        "page:presets"=>T(item.Hint,"儲存目前設定，或管理自己的預設。","Save your settings or manage saved presets.","現在の設定を保存し、プリセットを管理します。"),
        "page:import"=>T(item.Hint,"預覽差異，選擇要套用的設定。","Preview changes and choose what to apply.","変更点を確認し、適用する設定を選びます。"),
        "page:sources"=>T(item.Hint,"查詢卡牌與資源的來源。","Look up card and resource sources.","カードや素材の提供元を確認します。"),
        "field:AuraTools/ListPublishedResources"=>T(item.Hint,"在來源頁顯示資源清單。","Show the resource list on the sources page.","提供元のページに素材一覧を表示します。"),
        _=>item.Hint
    };
    private string CancelText=>T("取消","取消","Cancel","キャンセル");
    private string PreviewText=>T("预览","預覽","Preview","プレビュー");
    private string ListenText=>T("试听","試聽","Listen","試聴");
    private string StopText=>T("停止","停止","Stop","停止");
    private string NativeText=>T("原版","原版","Original","標準");
    private string ResetText=>T("恢复默认","恢復預設","Reset","初期値に戻す");
    private string NoResource=>T("暂无可用资源","暫無可用資源","No resources available","利用できる素材はありません");
    private string ResourceChanged=>T("资源或设置有变动，请重新选择。","資源或設定有變動，請重新選擇。","The resource or setting changed. Select it again.","素材または設定が変更されました。選び直してください。");
    private string DisabledPresets=>T("预设库已停用","預設庫已停用","Preset library disabled","プリセット一覧は無効です");
    private string MissingProfile=>T("请先选择玩家档案。","請先選擇玩家檔案。","Choose a player profile first.","先にプロフィールを選んでください。");
    private string ChooseFileText=>T("从文件预览","從檔案預覽","Preview a file","ファイルを確認");
    private string UnreadableText=>T("无法读取","無法讀取","Unreadable","読み込み不可");
    private string SourceUnavailable=>T("来源不可用","來源無法使用","Source unavailable","提供元が見つかりません");
    private string ChangedPreset=>T("预设已更改，请重新选择。","預設已變更，請重新選擇。","This preset changed. Select it again.","プリセットが変更されました。選び直してください。");
    private string InvalidName=>T("请输入有效的预设名称。","請輸入有效的預設名稱。","Enter a valid preset name.","有効な名前を入力してください。");
    private string PresetError(CoreErrorCode code)=>code switch
    {
        CoreErrorCode.CapabilityUnavailable=>T("暂时无法管理预设。","暫時無法管理預設。","Preset management is unavailable.","現在プリセットを管理できません。"),
        CoreErrorCode.Conflict=>T("同名预设已存在或正在使用。","同名預設已存在或正在使用。","This name already exists or is in use.","同じ名前が既に存在するか、使用中です。"),
        CoreErrorCode.StaleRevision=>ChangedPreset,
        CoreErrorCode.NeedsReconciliation=>T("上次操作还在处理中。","上次操作還在處理中。","The previous change is still pending.","前の操作を処理中です。"),
        CoreErrorCode.NotAuthorized=>T("你没有操作权限。","你沒有操作權限。","You don’t have permission to do this.","操作する権限がありません。"),
        CoreErrorCode.SourceUnavailable=>T("找不到预设或暂时无法读取。","找不到預設或暫時無法讀取。","Preset missing or unavailable.","プリセットが見つからないか、読み込めません。"),
        CoreErrorCode.UnsupportedVersion=>T("此预设需要其他版本。","此預設需要其他版本。","This preset needs a different version.","このプリセットには別のバージョンが必要です。"),
        CoreErrorCode.ScopeClosed=>T("设置页已关闭。","設定頁已關閉。","Settings closed.","設定画面は閉じられました。"),
        _=>T("无法读取这份预设。","無法讀取這份預設。","Couldn’t read this preset.","プリセットを読み込めませんでした。")
    };
    private string ApplyError(CoreErrorCode code)=>code switch
    {
        CoreErrorCode.StaleRevision or CoreErrorCode.Conflict=>T("设置有变动，请重新预览。","設定有變動，請重新預覽。","Settings changed. Review the changes again.","設定が変わりました。もう一度確認してください。"),
        CoreErrorCode.NotAuthorized or CoreErrorCode.NeedsReconciliation=>PresetError(code),
        CoreErrorCode.SourceUnavailable=>SourceUnavailable,
        _=>T("未能应用设置。","未能套用設定。","Couldn’t apply settings.","設定を適用できませんでした。")
    };
}
