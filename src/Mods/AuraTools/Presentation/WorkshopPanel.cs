using Aura.Core.Api.GUI;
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
                new MountSpec(ViewSurface.Overlay, new ViewRect(.07f, .06f, .93f, .94f)),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Close"), Render, Click);
            if (!window.IsSuccess) return Result<Unit>.Failure(window.Error);
            panel = window.Value;
            var gui=((IGuiSource)views).Gui;
            foreach(var route in new[]{("Workshop","卡牌工坊",Page.Library),("PixelEmoji","像素表情",Page.Library),("PublishedWorks","已发布与收藏",Page.Releases)})
            {
                var button=gui.Register(new GuiEntry(route.Item1,route.Item2,GuiArea.Settings,_=>CloseWorkspace(true),order:70,group:"创作"),ctx=>
                {
                    if(!scopes.HasLocalPlayer||choices.HasPendingInput)
                        return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先完成当前选择并载入本机档案。");
                    if(!author.Equals(scopes.LocalPlayer)){ClearEditor();author=scopes.LocalPlayer;}
                    var target=route.Item1=="PixelEmoji"?WorkKind.PixelEmoji:WorkKind.Card;
                    if(kind!=target)
                    {
                        if(dirty&&draft!=null&&editing==null)
                        {
                            var preserved=workshop.SaveDraft(draft);
                            if(!preserved.IsSuccess)return Result<Unit>.Failure(preserved.Error);
                        }
                        ClearEditor();author=scopes.LocalPlayer;kind=target;newId="";
                    }
                    if(!dirty)page=route.Item3;
                    visible=true;return Refresh();
                });
                if(!button.IsSuccess)return Result<Unit>.Failure(button.Error);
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
        private Result<Unit> Fault(CoreError error) => Message(error.Message);

        private ViewComponent Render(ViewContext context)
        {
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>();
            if (page == Page.Library)
            {
                rows.Add(WorkKinds());
                if (kind == WorkKind.Card && workshop is IWorkshopEditHistoryApi)
                    rows.Add(Button("ResumeEditor", "继续上次卡牌编辑", !dirty));
                rows.Add(Input("WorkId",newId,kind==WorkKind.PixelEmoji?"表情名称":"卡牌名称"));rows.Add(GuiControls.Primary("New","新建草稿",newId.Trim().Length!=0));
                DrawExchange(rows);
                var list = workshop.ListDrafts(kind);
                if (list.IsSuccess)
                {
                    var names=new Dictionary<string,int>(StringComparer.Ordinal);
                    rows.Add(GuiControls.Section("Saved","已保存　"+list.Value.Count));
                    foreach(var summary in list.Value)
                    {
                        string title=string.IsNullOrWhiteSpace(summary.Name)?"未命名作品":summary.Name;
                        names.TryGetValue(title,out int previous);names[title]=previous+1;
                        rows.Add(GuiControls.Choice("Open/"+summary.LocalId,title+(previous==0?"":"（"+(previous+1)+"）"),
                            draft?.Kind==kind&&draft.LocalId==summary.LocalId));
                    }
                }
                else rows.Add(Label("ListFailure", list.Error.Message));
            }
            else if (page == Page.Releases) DrawReleases(rows);
            else if (draft != null)
            {
                if (page == Page.Card) DrawCard(rows);
                else if (page == Page.Graph) DrawGraph(rows);
                else DrawArt(rows);
            }
            var tabs=new List<ViewComponent>();
            void Tab(Page value,string caption)=>tabs.Add(GuiControls.Choice(value.ToString(),caption,page==value));
            Tab(Page.Library,"我的草稿");Tab(Page.Releases,"发布与收藏");
            if(draft!=null)
            {
                Tab(Page.Card,"作品信息");
                if(draft.Kind==WorkKind.Card)Tab(Page.Graph,"效果节点");
                Tab(Page.Art,"像素画布");
            }
            var top=new List<ViewComponent>{GuiControls.Segments("Tabs",tabs.ToArray())};
            var commands=new List<ViewComponent>();
            var primary=new List<ViewComponent>();
            bool editor=draft!=null&&page is not (Page.Library or Page.Releases);
            if(editor)
            {
                top.Add(GuiControls.Section("Identity",(string.IsNullOrWhiteSpace(draft!.Content.Name)?"未命名作品":draft.Content.Name)+(dirty?"　·　未保存":"")));
                primary.Add(GuiControls.Primary("Save","保存草稿"));
                if(draft.Kind==WorkKind.PixelEmoji)
                    primary.Add(Button("SaveFavorite","保存并收藏"));
                else
                {
                    primary.Add(Button("Validate","检查作品"));
                    primary.Add(Button("Publish","发布 "+version,!dirty&&draft.Revision.Value>0));
                }
            }
            if(editing!=null&&page==Page.Card)
            {
                primary.Insert(0,Button("WorkRedo","重做",editing.CanRedo));
                primary.Insert(0,Button("WorkUndo","撤销",editing.CanUndo));
            }
            primary.Add(Button("Close","关闭"));
            commands.Add(GuiControls.TableRow("Actions",primary.ToArray()));
            if(status.Length>0)rows.Insert(0,Label("Status",status));
            return GuiControls.Workspace("Window",new ViewComponent("WorkHeader",ComponentKind.Column,children:top),
                WorkArea(rows,editor),new ViewComponent("WorkFooter",ComponentKind.Column,children:commands));
        }
        private ViewComponent WorkKinds()=>GuiControls.Heading("Kinds",kind==WorkKind.Card?"卡牌工坊":"像素表情");
        private ViewComponent WorkArea(List<ViewComponent> rows,bool editor)
        {
            if(!editor)
            {
                int at=rows.FindIndex(c=>c.Key=="Saved");
                if(at<=0)return GuiControls.List("Body."+page,rows);
                return GuiControls.SplitColumns("LibraryPages",GuiControls.List("Creation",rows.Take(at)),GuiControls.List("Drafts",rows.Skip(at)));
            }
            var canvas=rows.FirstOrDefault(c=>c.Kind is ComponentKind.PixelCanvas or ComponentKind.Diagram);
            var fixedPane=new List<ViewComponent>();
            if(canvas!=null)
            {
                rows.Remove(canvas);
                return GuiControls.SplitColumns("Studio",GuiControls.List("Tools."+page,rows),canvas);
            }
            if(page==Page.Graph)
            {
                fixedPane.AddRange(rows.Where(c=>c.Key.StartsWith("Select/",StringComparison.Ordinal)));
                rows.RemoveAll(fixedPane.Contains);
            }
            else if(page==Page.Card)
            {
                var c=draft!.Content;
                fixedPane.Add(GuiControls.Heading("PreviewTitle",string.IsNullOrWhiteSpace(c.Name)?"未命名作品":c.Name));
                var image=rows.FirstOrDefault(row=>row.Key=="IconPreview");
                if(c.Art is {} art&&Editable(art,draft.Kind))
                    fixedPane.Add(new ViewComponent("WorkImage",new ViewBitmap(art.Width,art.Height,art.Frames[0].Rgba),"作品首帧"));
                else if(image!=null)fixedPane.Add(image);
                if(image!=null)rows.Remove(image);
                if(draft.Kind==WorkKind.Card)
                {
                    fixedPane.Add(GuiControls.Section("CardValues",c.Cost+" 费　"+c.Rarity+" 阶"+(c.Burnout?"　焚毁":"")+(c.Retain?"　保留":"")));
                    fixedPane.Add(Label("CardText",c.Description));
                    if(!string.IsNullOrEmpty(c.Note))fixedPane.Add(Label("CardNote",c.Note));
                }
            }
            return fixedPane.Count==0?GuiControls.List("Body."+page,rows):
                GuiControls.SplitColumns("Compare",GuiControls.List("CardFace."+page,fixedPane),GuiControls.List("Editor."+page,rows));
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
            if(draft.Kind==WorkKind.Card)rows.Add(Input("Version", version, "发布版本"));
            if (dirty) rows.Add(GuiControls.Danger("Discard", "放弃本次未保存编辑"));
            if (draft.Kind != WorkKind.Card) return;
            rows.Add(Input("Description", c.Description, "卡面说明"));
            rows.Add(Input("WorkNote",c.Note,"卡面风味文字（随发布同步）"));
            rows.Add(Row("CardTags",GuiControls.CheckBox("WorkBurnout","焚毁",c.Burnout),GuiControls.CheckBox("WorkRetain","保留",c.Retain)));
            DrawImportDetails(rows,c);
            rows.Add(Input("Cost", c.Cost.ToString(), "能量费用")); rows.Add(Input("Rarity", c.Rarity.ToString(), "稀有度"));
            rows.Add(Input("GameIcon", c.GameIcon, "游戏卡图"));
            if (c.Art == null && c.GameIcon != null && c.GameIcon.StartsWith("Icon/", StringComparison.Ordinal) && !System.IO.Path.HasExtension(c.GameIcon))
            {
                try { rows.Add(new ViewComponent("IconPreview", ComponentKind.Image, resource: GameMedia.Sprite(c.GameIcon))); }
                catch (ArgumentException) { rows.Add(Label("InvalidIcon", "卡图地址无效。")); }
            }
            rows.Add(Input("Dependency", dependency, "依赖的提供者/ID@版本#摘要")); rows.Add(Button("AddDependency", "添加依赖"));
            for (int i = 0; i < c.Dependencies.Count; i++) rows.Add(Button("RemoveDependency/" + i, "移除依赖 "+(i+1)+"　"+c.Dependencies[i].Id.Provider+" · "+c.Dependencies[i].Version));
        }

        private static string ReleaseKey(PublishedResourceRef entry)=>entry.Id+"@"+entry.Version+"#"+entry.Sha256;
        private void DrawReleases(List<ViewComponent> rows)
        {
            rows.Add(WorkKinds());
            var available = workshop.ListAvailable(kind);
            var fav = kind == WorkKind.PixelEmoji ? workshop.ListFavoriteEmojis() : Result<IReadOnlyList<PublishedResourceRef>>.Success(Array.Empty<PublishedResourceRef>());
            if (!available.IsSuccess || !fav.IsSuccess) { rows.Add(Label("Failure", !available.IsSuccess ? available.Error.Message : fav.Error.Message)); return; }
            browser = fav.Value.Union(available.Value).ToList();
            var names=new Dictionary<string,int>(StringComparer.Ordinal);
            for (int i = 0; i < browser.Count; i++)
            {
                var id = browser[i];string key=ReleaseKey(id);
                var read = workshop.ReadRelease(id);
                string title = read.IsSuccess ? read.Value.Content.Name : "来源不可用";
                string caption=kind==WorkKind.PixelEmoji?title:title+"　"+id.Id.Provider+"　"+id.Version;
                names.TryGetValue(caption,out int previous);names[caption]=previous+1;
                rows.Add(GuiControls.Section("Release/"+key,caption+(previous==0?"":"（"+(previous+1)+"）")));
                if(workshop is IWorkshopExchangeApi)rows.Add(Button("ExportRelease/"+key,"导出此发布原件"));
                if (kind == WorkKind.PixelEmoji)
                    rows.Add(Row("Emoji/" + key, Button("Send/" + key, "发送", available.Value.Contains(id)),
                        Button((fav.Value.Contains(id) ? "Unfavorite/" : "Favorite/") + key, fav.Value.Contains(id) ? "移除收藏" : "收藏")));
            }
        }

        private Result<Unit> Click(ViewContext context, ViewAction action)
        {
            if (action.Key == "Close")return CloseWorkspace(false);
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer) || choices.HasPendingInput)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "此输入已失去原玩家、当前面板或选择资格。");
            string key = action.Key, value = action.Value ?? "";
            if (key == "ResumeEditor") return ResumeEditor();
            if (key == "WorkUndo" || key == "WorkRedo") return MoveWorkHistory(key == "WorkRedo");
            if (key == "Diagram" && action.Diagram != null) return OnDiagram(action.Diagram);
            if (key.StartsWith("D/", StringComparison.Ordinal)) return DiagramButton(key.Substring(2), value);
            var exchange=ExchangeAction(key,value);if(exchange!=null)return exchange;
            if (Enum.TryParse<Page>(key, out var selectedPage)) { page = selectedPage; status = ""; return Refresh(); }
            if (key == "WorkId") { newId = value.Trim(); return Refresh(); }
            if (key == "New" || key.StartsWith("Open/", StringComparison.Ordinal))
            {
                if (dirty) return Message("请先保存当前草稿，或在作品信息中放弃编辑。");
                var opened = workshop.OpenDraft(kind, key == "New" ? "w"+Guid.NewGuid().ToString("N") : key.Substring(5), key == "New");
                if (!opened.IsSuccess) return Fault(opened.Error);
                if(key=="New"){opened.Value.Content.Name=newId.Trim();newId="";}
                return ActivateDraft(opened.Value);
            }
            if (key.StartsWith("Send/", StringComparison.Ordinal) || key.StartsWith("Favorite/", StringComparison.Ordinal) || key.StartsWith("Unfavorite/", StringComparison.Ordinal))
            {
                string identity=key.Substring(key.IndexOf('/')+1);
                int i=browser.FindIndex(entry=>ReleaseKey(entry)==identity);
                if(i<0)return Message("发布项已改变。");
                if (key.StartsWith("Send/",StringComparison.Ordinal))
                {
                    var result = workshop.SendEmoji(browser[i]);
                    return result.IsSuccess ? Message("已提交 " + result.Value.Submitted.Count + " 位玩家" +
                        (result.Value.Unavailable.Count > 0 ? "，未送达 "+result.Value.Unavailable.Count+" 人" : "")) : Fault(result.Error);
                }
                var fav = workshop.SetFavoriteEmoji(browser[i], key.StartsWith("Favorite/",StringComparison.Ordinal));
                return fav.IsSuccess ? Message("收藏已更新。") : Fault(fav.Error);
            }
            if (draft == null) return Message("请先打开草稿。");
            var c = draft.Content;
            switch (key)
            {
                case "SaveFavorite":
                    if(draft.Kind!=WorkKind.PixelEmoji)return Message("请先选择一个表情。");
                    if(dirty||draft.Revision.Value==0)
                    {
                        var stored=workshop.SaveDraft(draft);
                        if(!stored.IsSuccess)return Fault(stored.Error);
                        draft=stored.Value;dirty=false;
                    }
                    var original=workshop.PublishDraft(draft,new Version(1,0,checked((int)draft.Revision.Value)));
                    if(!original.IsSuccess)return Fault(original.Error);
                    var liked=workshop.SetFavoriteEmoji(original.Value.Reference,true);
                    return liked.IsSuccess?Message("已保存并收藏「"+draft.Content.Name+"」。"):Fault(liked.Error);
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
                        string.Join("\n", check.Value.Select(d => d.Message).Distinct(StringComparer.Ordinal)));
                case "Publish":
                    if (!Version.TryParse(version, out var parsed)) return Message("请输入完整版本号，例如 1.0.0。");
                    var released = workshop.PublishDraft(draft, parsed);
                    return released.IsSuccess ? Message("已发布 " + released.Value.Content.Name + "　" + released.Value.Reference.Version) : Fault(released.Error);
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
            if(kind==WorkKind.PixelEmoji){page=Page.Art;advanced=draft.Content.Art is {} art&&(art.Width!=24||art.Height!=24||art.Frames.Count>8);brush=palette[1];}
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
        private Result<Unit> CloseWorkspace(bool parentClosed)
        {
            if(visible&&scopes.HasLocalPlayer&&author.Equals(scopes.LocalPlayer)&&editing!=null)
            {
                var checkpoint=CheckpointWork();
                if(!checkpoint.IsSuccess){status=checkpoint.Error.Message;if(!parentClosed)return checkpoint;}
            }
            CloseExchange();
            choosing?.Dispose();choosing=null;
            visible=false;return Refresh();
        }
        private void ClearEditor() { CloseExchange(); editing = null; recoveredView = null; copiedFragment = ""; ResetArtEditor(); ResetGraphEditor(); visible = false; draft = null; author = null; dirty = false; page = Page.Library; status = ""; browser.Clear(); previewUnits.Clear(); }
        public void Dispose() { ClearEditor(); watch?.Dispose(); watch = null; }
    }
}
