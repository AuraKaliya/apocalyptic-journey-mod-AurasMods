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
        "通用设置"=>T(title,"通用設定","General","一般設定"),
        "配置预设"=>T(title,"設定預設","Presets","プリセット"),
        "预设库"=>T(title,"預設庫","Preset library","プリセット一覧"),
        "导入预设"=>T(title,"匯入預設","Import preset","プリセットを読み込む"),
        "启用工具预设库"=>T(title,"啟用工具預設庫","Enable preset library","プリセット一覧を有効にする"),
        "内容来源"=>T(title,"內容來源","Content sources","コンテンツの提供元"),
        "来源查询"=>T(title,"來源查詢","Find sources","提供元を検索"),
        "列出已发布资源"=>T(title,"列出已發布資源","Show published resources","公開済みの素材を表示"),
        "冒险工具"=>T(title,"冒險工具","Adventure","冒険ツール"),
        "妙妙工具"=>T(title,"妙妙工具","AuraTools","AuraTools"),
        "战斗工具"=>T(title,"戰鬥工具","Battle","戦闘ツール"),
        "数据记录与回放"=>T(title,"資料記錄與回放","Records & replay","記録とリプレイ"),
        "视觉与音频"=>T(title,"視覺與音訊","Visuals & audio","映像と音声"),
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
        "事件 CG"=>T(title,"事件 CG","Event scene","イベント演出"),
        "模式封面"=>T(title,"模式封面","Mode cover","モードの表紙"),
        "模式选中封面"=>T(title,"模式選取封面","Selected mode cover","選択時のモードの表紙"),
        "战斗场地"=>T(title,"戰鬥場地","Battlefield","戦闘背景"),
        "地图节点图"=>T(title,"地圖節點圖","Map node art","マップの地点画像"),
        "祝福图标"=>T(title,"祝福圖示","Blessing icon","祝福アイコン"),
        "状态图标"=>T(title,"狀態圖示","Status icon","状態アイコン"),
        "敌人图鉴头像"=>T(title,"敵人圖鑑頭像","Bestiary portrait","敵図鑑の肖像"),
        "卡牌动态材质"=>T(title,"卡牌動態材質","Animated card material","カードの動的な質感"),
        "工具栏图标"=>T(title,"工具列圖示","Toolbar icon","ツールバーのアイコン"),
        _ when title.EndsWith(" · 指定对象",System.StringComparison.Ordinal)=>
            MenuText(title.Substring(0,title.Length-" · 指定对象".Length))+T(" · 指定对象"," · 指定對象"," · Per target","・対象別"),
        "创作工坊"=>T(title,"創作工坊","Workshop","ワークショップ"),
        "MOD 内容设置"=>T(title,"MOD 內容設定","Mod settings","MOD 設定"),
        "战斗开场演出"=>T(title,"戰鬥開場演出","Battle intro","戦闘開始演出"),
        "乌娜的战斗轨道火"=>T(title,"烏娜的戰鬥軌道火","WuNa’s orbiting flames in battle","戦闘中にウナの周囲を巡る炎"),
        "在战斗中显示乌娜立绘"=>T(title,"在戰鬥中顯示烏娜立繪","Show WuNa’s portrait in battle","戦闘中にウナの立ち絵を表示"),
        "乌娜立绘"=>T(title,"烏娜立繪","WuNa’s portrait","ウナの立ち絵"),
        "乌娜语音"=>T(title,"烏娜語音","WuNa’s voice","ウナのボイス"),
        "高级设置与诊断"=>T(title,"進階設定與診斷","Advanced & diagnostics","詳細設定と診断"),
        "搜索结果"=>T(title,"搜尋結果","Search results","検索結果"),
        "向主机申请"=>T(title,"向主機申請","Request host approval","ホストに申請"),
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
