using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed partial class WorkshopPanel : IDisposable
    {
        private enum Page { Library, Card, Graph, Art, Releases }
        private readonly IViewApi views;
        private readonly IWorkshopApi workshop;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly ISimulationApi simulation;
        private ViewRegistration? panel;
        private IDisposable? watch;
        private WorkDraft? draft;
        private IReadOnlyList<LegacyEmojiDraft> legacy = Array.Empty<LegacyEmojiDraft>();
        private IDisposable? choosingLibrary;
        private Page page;
        private WorkKind kind;
        private string newId = "", version = "1.0.0", status = "", dependency = "";
        private bool visible, dirty;
        private OwnerRef? author;
        private List<PublishedResourceRef> browser = new List<PublishedResourceRef>();

        internal WorkshopPanel(ICoreSession session)
        {
            views = session.GetService<IViewApi>().Value; workshop = session.GetService<IWorkshopApi>().Value;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
            simulation = session.GetService<ISimulationApi>().Value;
        }

        internal Result<Unit> Register()
        {
            var window = views.RegisterView(new ViewDefinition("Workshop", "1", ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay, new ViewRect(.09f, .07f, .91f, .93f)), capturesInput: true), Render, Click);
            if (!window.IsSuccess) return Result<Unit>.Failure(window.Error);
            panel = window.Value;
            foreach (var surface in new[] { ViewSurface.Menu, ViewSurface.Lobby, ViewSurface.BattleHud })
            {
                bool battle = surface == ViewSurface.BattleHud;
                var button = views.RegisterView(new ViewDefinition("OpenWorkshop" + surface, "1", ScopeKind.Runtime,
                    new MountSpec(surface, battle ? BattleHudButtons.Workshop : new ViewRect(.28f,.025f,.47f,.085f)), battle ? BattleHudButtons.Theme : null),
                    ctx => battle ? BattleHudButtons.Button("工坊", "创作工坊") : Button("Open", "创作工坊"), (ctx, action) =>
                    {
                        if (!scopes.HasLocalPlayer || choices.HasPendingInput)
                            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先完成当前选择并载入本机档案。");
                        if (!author.Equals(scopes.LocalPlayer)) { ClearEditor(); author = scopes.LocalPlayer; }
                        visible = true;
                        return Refresh();
                    });
                if (!button.IsSuccess) return Result<Unit>.Failure(button.Error);
            }
            var subscription = workshop.ObserveAvailable(() => { if (visible && page == Page.Releases) Refresh(); });
            if (!subscription.IsSuccess) return Result<Unit>.Failure(subscription.Error);
            watch = subscription.Value;
            return Result<Unit>.Success(Unit.Value);
        }

        private static ViewComponent Button(string key, string title, bool enabled = true) => new ViewComponent(key, ComponentKind.Button, title, enabled: enabled);
        private static ViewComponent Label(string key, string text) => new ViewComponent(key, ComponentKind.Text, text);
        private static ViewComponent Input(string key, string value, string title) =>
            Row("field." + key, Label("caption." + key, title), new ViewComponent(key, ComponentKind.Input, value, accessibleName: title));
        private static ViewComponent Row(string key, params ViewComponent[] children) => new ViewComponent(key, ComponentKind.Row, children: children);
        private Result<Unit> Refresh() => views.Refresh(panel!);
        private Result<Unit> Message(string text) { status = text; return Refresh(); }
        private Result<Unit> Fault(CoreError error) => Message((error.FieldPath == null ? "" : error.FieldPath + "　") + error.Message);

        private ViewComponent Render(ViewContext context)
        {
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>();
            if (page == Page.Library)
            {
                rows.Add(Row("Kinds", Button("KindCard", "卡牌", kind != WorkKind.Card), Button("KindEmoji", "像素表情", kind != WorkKind.PixelEmoji)));
                if (kind == WorkKind.Card && workshop is IWorkshopEditHistoryApi)
                    rows.Add(Button("ResumeEditor", "继续上次卡牌编辑", !dirty));
                rows.Add(Input("WorkId", newId, "新作品 ID")); rows.Add(Button("New", "新建草稿", newId.Trim().Length != 0));
                DrawLegacyEditor(rows);
                DrawExchange(rows);
                if (kind == WorkKind.PixelEmoji && workshop is IWorkshopImageFiles)
                {
                    rows.Add(Button("ChooseLegacy", "打开旧表情库", !dirty));
                    for (int i = 0; i < legacy.Count; i++)
                        rows.Add(legacy[i].Draft != null ? Button("Legacy/" + i, "导入　" + legacy[i].Name, !dirty) :
                            Label("LegacyIssue." + i, legacy[i].Name + "　" + legacy[i].Issue));
                }
                var list = workshop.ListDrafts(kind);
                if (list.IsSuccess)
                    foreach (string id in list.Value) rows.Add(Button("Open/" + id, id));
                else rows.Add(Label("ListFailure", list.Error.Message));
            }
            else if (page == Page.Releases) DrawReleases(rows);
            else if (draft != null)
            {
                rows.Add(Label("Identity", draft.LocalId + "　草稿修订 " + draft.Revision + (dirty ? "　有未保存编辑" : "")));
                if (page == Page.Card) DrawCard(rows);
                else if (page == Page.Graph) DrawGraph(rows);
                else DrawArt(rows);
            }
            var tabs = new List<ViewComponent> { Button("Library", "我的草稿"), Button("Releases", "已发布与收藏") };
            if (draft != null)
            {
                tabs.Add(Button("Card", "作品信息"));
                if (draft.Kind == WorkKind.Card) tabs.Add(Button("Graph", "效果节点"));
                tabs.Add(Button("Art", "像素画布"));
            }
            tabs.Add(Button("Close", "关闭"));
            var layout = new List<ViewComponent> { Row("Tabs", tabs.ToArray()), new ViewComponent("Body." + page, ComponentKind.Scroll, children: rows) };
            if (draft != null && page != Page.Library && page != Page.Releases)
                layout.Add(Row("Actions", Button("Save", "保存草稿"), Button("Validate", "检查作品"), Button("Publish", "发布 " + version, !dirty && draft.Revision.Value > 0)));
            if (editing != null && page == Page.Card)
                layout.Add(Row("FullHistory", Button("WorkUndo","撤销",editing.CanUndo), Button("WorkRedo","重做",editing.CanRedo)));
            if (status.Length > 0) layout.Add(Label("Status", status));
            return new ViewComponent("Window", ComponentKind.Column, children: layout);
        }

        private void DrawCard(List<ViewComponent> rows)
        {
            var c = draft!.Content;
            rows.Add(Input("Name", c.Name, "作品名称"));
            if(workshop is IWorkshopExchangeApi)
            {
                rows.Add(Button("ExportWork","导出当前草稿文件"));
                if(draft.HasImportOriginal)rows.Add(Button("ExportDraftOriginal","导出导入时的完整原文件"));
            }
            rows.Add(Input("Version", version, "发布版本"));
            if (dirty) rows.Add(Button("Discard", "放弃本次未保存编辑"));
            if (draft.Kind != WorkKind.Card) return;
            rows.Add(Input("Description", c.Description, "卡面说明"));
            rows.Add(Input("WorkNote",c.Note,"卡面风味文字（随发布同步）"));
            rows.Add(Row("CardTags",Button("WorkBurnout",c.Burnout?"焚毁　开":"焚毁　关"),Button("WorkRetain",c.Retain?"保留　开":"保留　关")));
            DrawImportDetails(rows,c);
            rows.Add(Input("Cost", c.Cost.ToString(), "能量费用")); rows.Add(Input("Rarity", c.Rarity.ToString(), "稀有度"));
            rows.Add(Input("GameIcon", c.GameIcon, "游戏卡图"));
            if (c.Art == null && c.GameIcon != null && c.GameIcon.StartsWith("Icon/", StringComparison.Ordinal) && !System.IO.Path.HasExtension(c.GameIcon))
            {
                try { rows.Add(new ViewComponent("IconPreview", ComponentKind.Image, resource: GameMedia.Sprite(c.GameIcon))); }
                catch (ArgumentException) { rows.Add(Label("InvalidIcon", "卡图地址无效。")); }
            }
            rows.Add(Input("Dependency", dependency, "依赖的提供者/ID@版本#摘要")); rows.Add(Button("AddDependency", "添加依赖"));
            for (int i = 0; i < c.Dependencies.Count; i++) rows.Add(Button("RemoveDependency/" + i, "移除 " + c.Dependencies[i]));
        }

        private void DrawReleases(List<ViewComponent> rows)
        {
            rows.Add(Row("Types", Button("KindCard", "卡牌", kind != WorkKind.Card), Button("KindEmoji", "表情", kind != WorkKind.PixelEmoji)));
            var available = workshop.ListAvailable(kind);
            var fav = kind == WorkKind.PixelEmoji ? workshop.ListFavoriteEmojis() : Result<IReadOnlyList<PublishedResourceRef>>.Success(Array.Empty<PublishedResourceRef>());
            if (!available.IsSuccess || !fav.IsSuccess) { rows.Add(Label("Failure", !available.IsSuccess ? available.Error.Message : fav.Error.Message)); return; }
            browser = available.Value.Union(fav.Value).ToList();
            for (int i = 0; i < browser.Count; i++)
            {
                var id = browser[i];
                var read = workshop.ReadRelease(id);
                string title = read.IsSuccess ? read.Value.Content.Name : "来源不可用";
                rows.Add(Label("Release" + i, title + "　" + id.Id.Provider + "　" + id.Version + "　" + id.Sha256.Substring(0,8)));
                if(workshop is IWorkshopExchangeApi)rows.Add(Button("ExportRelease/"+id.Sha256,"导出此发布原件"));
                if (kind == WorkKind.PixelEmoji)
                    rows.Add(Row("Emoji" + i, Button("Send/" + i, "发送", available.Value.Contains(id)),
                        Button((fav.Value.Contains(id) ? "Unfavorite/" : "Favorite/") + i, fav.Value.Contains(id) ? "移除收藏" : "收藏")));
            }
        }

        private Result<Unit> Click(ViewContext context, ViewAction action)
        {
            if (action.Key == "Close")
            {
                if (visible && scopes.HasLocalPlayer && author.Equals(scopes.LocalPlayer) && editing != null)
                {
                    var checkpoint = CheckpointWork();
                    if (!checkpoint.IsSuccess) return checkpoint;
                }
                CloseExchange(); ClearLegacyEditor();
                choosing?.Dispose(); choosing = null; choosingLibrary?.Dispose(); choosingLibrary = null;
                visible = false; return Refresh();
            }
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer) || choices.HasPendingInput)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "此输入已失去原玩家、当前面板或选择资格。");
            string key = action.Key, value = action.Value ?? "";
            if (key.StartsWith("OldEditor.",StringComparison.Ordinal)) return LegacyEditorAction(key);
            if (key == "ResumeEditor") return ResumeEditor();
            if (key == "WorkUndo" || key == "WorkRedo") return MoveWorkHistory(key == "WorkRedo");
            if (key == "Diagram" && action.Diagram != null) return OnDiagram(action.Diagram);
            if (key.StartsWith("D/", StringComparison.Ordinal)) return DiagramButton(key.Substring(2), value);
            var exchange=ExchangeAction(key,value);if(exchange!=null)return exchange;
            if (Enum.TryParse<Page>(key, out var selectedPage)) { page = selectedPage; status = ""; return Refresh(); }
            if (key == "KindCard" || key == "KindEmoji") { kind = key == "KindCard" ? WorkKind.Card : WorkKind.PixelEmoji; return Refresh(); }
            if (key == "WorkId") { newId = value.Trim(); return Refresh(); }
            if (key == "ChooseLegacy" && kind == WorkKind.PixelEmoji && workshop is IWorkshopImageFiles files && !dirty)
            {
                var choose = files.ChooseLegacyEmojis(result =>
                {
                    choosingLibrary = null;
                    if (!result.IsSuccess) { Fault(result.Error); return; }
                    legacy = result.Value; Message("已读取 " + legacy.Count + " 项，选择作品后可编辑并保存。");
                });
                if (!choose.IsSuccess) return Fault(choose.Error);
                choosingLibrary = choose.Value; return Message("请选择旧表情库。");
            }
            if (key.StartsWith("Legacy/", StringComparison.Ordinal))
            {
                if (dirty || kind != WorkKind.PixelEmoji || !Index(key, "Legacy/", legacy.Count, out int i) || legacy[i].Draft == null)
                    return Message("请先保存当前编辑并选定可导入的作品。");
                editing = null; recoveredView = null; ResetArtEditor(); ResetGraphEditor(); draft = legacy[i].Draft!; legacy = Array.Empty<LegacyEmojiDraft>(); dirty = true;
                frame = 0; width = draft.Content.Art!.Width; height = draft.Content.Art.Height; page = Page.Art; return Refresh();
            }
            if (key == "New" || key.StartsWith("Open/", StringComparison.Ordinal))
            {
                if (dirty) return Message("请先保存当前草稿，或在作品信息中放弃编辑。");
                var opened = workshop.OpenDraft(kind, key == "New" ? newId : key.Substring(5), key == "New");
                if (!opened.IsSuccess) return Fault(opened.Error);
                return ActivateDraft(opened.Value);
            }
            if (key.StartsWith("Send/", StringComparison.Ordinal) || key.StartsWith("Favorite/", StringComparison.Ordinal) || key.StartsWith("Unfavorite/", StringComparison.Ordinal))
            {
                var parts = key.Split('/');
                if (!int.TryParse(parts[1], out int i) || i < 0 || i >= browser.Count) return Message("发布项已改变。");
                if (parts[0] == "Send")
                {
                    var result = workshop.SendEmoji(browser[i]);
                    return result.IsSuccess ? Message("已提交 " + result.Value.Submitted.Count + " 位玩家" +
                        (result.Value.Unavailable.Count > 0 ? "，传递失败 " + string.Join("、", result.Value.Unavailable) : "")) : Fault(result.Error);
                }
                var fav = workshop.SetFavoriteEmoji(browser[i], parts[0] == "Favorite");
                return fav.IsSuccess ? Message("收藏已更新。") : Fault(fav.Error);
            }
            if (draft == null) return Message("请先打开草稿。");
            var c = draft.Content;
            switch (key)
            {
                case "Save":
                    if (editing != null && workshop is IWorkshopEditHistoryApi saveApi)
                    {
                        var savedWork = saveApi.SaveEditor(editing,CaptureWorkView());
                        if (!savedWork.IsSuccess) return Fault(savedWork.Error);
                        editing = savedWork.Value; draft = editing.Draft; dirty = editing.Dirty;
                        return Message("已保存修订 " + draft.Revision);
                    }
                    var saved = workshop.SaveDraft(draft);
                    if (!saved.IsSuccess) return Fault(saved.Error);
                    draft = saved.Value; dirty = false; return Message("已保存修订 " + draft.Revision);
                case "Discard":
                    if (editing != null && workshop is IWorkshopEditHistoryApi discardApi)
                    {
                        var discarded = discardApi.DiscardEditor(editing);
                        if (!discarded.IsSuccess) return Fault(discarded.Error);
                    }
                    editing = null; recoveredView = null; ResetArtEditor(); ResetGraphEditor(); draft = null; dirty = false; page = Page.Library; return Message("已放弃本次编辑。");
                case "Validate":
                    var check = workshop.ValidateDraft(draft);
                    return !check.IsSuccess ? Fault(check.Error) : Message(check.Value.Count == 0 ? "作品检查通过。" :
                        string.Join("\n", check.Value.Select(d => d.Path + "　" + d.Message)));
                case "Publish":
                    if (!Version.TryParse(version, out var parsed)) return Message("请输入完整版本号，例如 1.0.0。");
                    var released = workshop.PublishDraft(draft, parsed);
                    return released.IsSuccess ? Message("已发布 " + released.Value.Content.Name + "　" + released.Value.Reference.Version + "　" + released.Value.Reference.Sha256.Substring(0, 12)) : Fault(released.Error);
                case "Version": version = value.Trim(); return Refresh();
                case "Name": c.Name = value; break;
                case "Description": c.Description = value; break;
                case "WorkNote": c.Note=value;break;
                case "WorkBurnout": c.Burnout=!c.Burnout;break;
                case "WorkRetain": c.Retain=!c.Retain;break;
                case "Cost": if (!int.TryParse(value, out int cost)) return Message("请输入整数费用。"); c.Cost = cost; break;
                case "Rarity": if (!int.TryParse(value, out int rarity)) return Message("请输入整数稀有度。"); c.Rarity = rarity; break;
                case "GameIcon": c.GameIcon = value.Trim(); break;
                case "Dependency": dependency = value.Trim(); return Refresh();
                case "AddDependency":
                    int at = dependency.IndexOf('@'), hash = dependency.IndexOf('#');
                    if (at <= 0 || hash <= at + 1 || !ResourceId.TryParse(dependency.Substring(0, at), out var rid) ||
                        !Version.TryParse(dependency.Substring(at + 1, hash - at - 1), out var v) ||
                        dependency.Length - hash - 1 != 64 || !dependency.Substring(hash + 1).All(Uri.IsHexDigit))
                        return Message("请输入完整的发布身份、版本和 SHA-256 摘要。");
                    c.Dependencies.Add(new PublishedResourceRef(rid, v, dependency.Substring(hash + 1))); dependency = ""; break;
                default:
                    if (Index(key, "RemoveDependency/", c.Dependencies.Count, out int di)) c.Dependencies.RemoveAt(di);
                    else return page == Page.Art ? EditArt(key, value) : page == Page.Graph ? EditGraph(key, value) : Message("该控件已失效。");
                    break;
            }
            return Edited();
        }

        private Result<Unit> ActivateDraft(WorkDraft opened, string notice = "")
        {
            status = notice;
            if (opened.Kind == WorkKind.Card && workshop is IWorkshopEditHistoryApi editorApi)
            {
                var resumed = editorApi.OpenEditor(opened);
                return resumed.IsSuccess ? RestoreWorkEditor(resumed.Value) : Fault(resumed.Error);
            }
            editing = null; recoveredView = null; ResetArtEditor(); ResetGraphEditor(); draft = opened; kind = draft.Kind; page = Page.Card; dirty = draft.Revision.Value == 0; frame = 0;
            width = draft.Content.Art?.Width ?? 16; height = draft.Content.Art?.Height ?? 16;
            selectedNode = draft.Content.Nodes.FirstOrDefault()?.Id ?? "";
            previewTrigger = draft.Content.Nodes.FirstOrDefault(n => n.Kind == WorkNodeKind.Start)?.Trigger ?? WorkTrigger.Use;
            linkTo = ""; return Refresh();
        }

        private Result<Unit> Edited()
        {
            dirty = true; status = "";
            if (editing != null)
            {
                var saved = CheckpointWork();
                if (!saved.IsSuccess) return saved;
            }
            return Refresh();
        }
        private static bool Index(string key, string prefix, int count, out int index)
        { index = -1; return key.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(key.Substring(prefix.Length), out index) && index >= 0 && index < count; }
        private void ClearEditor() { CloseExchange(); ClearLegacyEditor(); editing = null; recoveredView = null; copiedFragment = ""; choosingLibrary?.Dispose(); choosingLibrary = null; legacy = Array.Empty<LegacyEmojiDraft>(); ResetArtEditor(); ResetGraphEditor(); visible = false; draft = null; author = null; dirty = false; page = Page.Library; status = ""; browser.Clear(); previewUnits.Clear(); }
        public void Dispose() { ClearEditor(); watch?.Dispose(); watch = null; }
    }
}
