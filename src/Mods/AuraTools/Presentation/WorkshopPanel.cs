using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed partial class WorkshopPanel : IDisposable
    {
        private enum Page { Library, Card, Graph, Art, Releases, Welcome, More, Preview, Files, Publication }
        private readonly IContentApi content;
        private readonly IViewApi views;
        private readonly IWorkshopApi workshop;
        private readonly IWorkshopImageFiles? imageFiles;
        private readonly ISettingsApi settings;
        private readonly IOperationApi operations;
        private SettingSnapshot? sharing;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly ISimulationApi simulation;
        private readonly ICardFileSelection fileSelection;
        private ViewRegistration? panel;
        private IDisposable? watch;
        private WorkDraft? draft;
        private Page page;
        private WorkKind kind;
        private string newId = "", version = "1.0.0", status = "";
        private bool visible, dirty;
        private OwnerRef? author;
        private List<PublishedResourceRef> browser = new List<PublishedResourceRef>();

        internal WorkshopPanel(ICoreSession session)
        {
            content = session.GetService<IContentApi>().Value;
            views = session.GetService<IViewApi>().Value; workshop = session.GetService<IWorkshopApi>().Value;
            fileSelection=session.GetService<ICardFileSelection>() is { IsSuccess:true } select ? select.Value : (ICardFileSelection)workshop;
            imageFiles=session.GetService<IWorkshopImageFiles>() is { IsSuccess:true } files ? files.Value : workshop as IWorkshopImageFiles;
            artworkApi=session.GetService<IWorkshopArtworkApi>() is { IsSuccess:true } art ? art.Value : workshop as IWorkshopArtworkApi;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
            simulation = session.GetService<ISimulationApi>().Value;
            settings=session.GetService<ISettingsApi>().Value;
            operations=session.GetService<IOperationApi>().Value;
        }

        internal Result<Unit> Register()
        {
            var window = views.RegisterView(new ViewDefinition("Workshop", "1", ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay, GuiControls.DetailBounds),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Close"), Render, Click);
            if (!window.IsSuccess) return Result<Unit>.Failure(window.Error);
            panel = window.Value;
            var gui=((IGuiSource)views).Gui;
            foreach(var route in new[]{("Workshop","卡牌工坊",Page.Library),("PixelEmoji","像素表情",Page.Library)})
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
                    if(kind==WorkKind.Card)return EnterStudio();
                    if(!dirty)page=route.Item3;
                    emojiDialog="";emojiPreview=null;emojiPlaying=false;
                    visible=true;return Refresh();
                });
                if(!button.IsSuccess)return Result<Unit>.Failure(button.Error);
            }
            var subscription = workshop.ObserveAvailable(() => { if(kind==WorkKind.Card){InvalidateCollection();if(visible)Refresh();}else if(visible&&page==Page.Releases)Refresh(); });
            if (!subscription.IsSuccess) return Result<Unit>.Failure(subscription.Error);
            watch = subscription.Value;
            return Result<Unit>.Success(Unit.Value);
        }

        private static ViewComponent Button(string key, string title, bool enabled = true) => new ViewComponent(key, ComponentKind.Button, title, enabled: enabled);
        private static ViewComponent Label(string key, string text) => new ViewComponent(key, ComponentKind.Text, text);
        private static ViewComponent Input(string key, string value, string title) =>
            Row("field." + key, Label("caption." + key, title), new ViewComponent(key, ComponentKind.Input, value, accessibleName: title));
        private static ViewComponent Row(string key, params ViewComponent[] children) => new ViewComponent(key, ComponentKind.Row, children: children);
        private Result<Unit> Refresh()
        {
            panOnly=false;
            return views.Refresh(panel!);
        }
        private Result<Unit> Message(string text) { status = text; return Refresh(); }
        private Result<Unit> Fault(CoreError error) => Message(error.Message);

        private ViewComponent Render(ViewContext context)
        {
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            return kind==WorkKind.Card?StudioWindow(context):EmojiWindow(context);
        }
        private static string ReleaseKey(PublishedResourceRef entry)=>entry.Id+"@"+entry.Version+"#"+entry.Sha256;
        private Result<Unit> Click(ViewContext context, ViewAction action)
        {
            if(action.Key=="Close"&&kind!=WorkKind.Card&&choices.HasPendingInput)return CloseWorkspace(false);
            if (!visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer) || choices.HasPendingInput)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "此输入已失去原玩家、当前面板或选择资格。");
            string key = action.Key, value = action.Value ?? "";
            if(kind==WorkKind.PixelEmoji&&EmojiAction(key,value) is {} decision)return decision;
            if(key is "ShareEmoji" or "ResetEmojiShare")
            {
                if(kind!=WorkKind.PixelEmoji||page!=Page.Library||sharing==null)
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新打开表情工坊。");
                var saved=MediaPreference.Save(settings,operations,scopes.LocalPlayer,context.Scope,sharing,
                    key=="ResetEmojiShare"?null:sharing.EffectiveJson=="true"?"false":"true");
                var updated=Message(saved.IsSuccess?"":saved.Error.Message);
                return saved.IsSuccess?updated:saved;
            }
            if(kind==WorkKind.Card)
            {
                if (page == Page.Graph && key.StartsWith("B/Extra/", StringComparison.Ordinal))
                    return EditorTool(key.Substring(8),value);
                var handled=StudioCommand(context,key,value);
                if(handled!=null)return handled;
            }
            if (key == "WorkUndo" || key == "WorkRedo") return MoveWorkHistory(key == "WorkRedo");
            if (key == "Diagram" && action.Diagram != null) return OnDiagram(action.Diagram);
            if (key.StartsWith("D/", StringComparison.Ordinal)) return DiagramButton(key.Substring(2), value);
            var exchange=ExchangeAction(key,value);if(exchange!=null)return exchange;
            if (Enum.TryParse<Page>(key, out var selectedPage)) { page = selectedPage; status = ""; return Refresh(); }
            if (key == "WorkId") { newId = value.Trim(); return Refresh(); }
            if (kind==WorkKind.PixelEmoji && (key == "New" || key.StartsWith("Open/", StringComparison.Ordinal)))
            {
                if (dirty) return Message("请先保存当前草稿，或在作品信息中放弃编辑。");
                if(key=="New"&&newId.Trim().Length==0)return Message("请先为表情取名。");
                var opened = workshop.OpenDraft(kind, key == "New" ? "w"+Guid.NewGuid().ToString("N") : key.Substring(5), key == "New");
                if (!opened.IsSuccess) return Fault(opened.Error);
                if(key=="New"){opened.Value.Content.Name=newId.Trim();newId="";}
                return ActivateDraft(opened.Value);
            }
            if (kind==WorkKind.PixelEmoji && page==Page.Releases && key.StartsWith("CopyExample/",StringComparison.Ordinal))
            {
                if (dirty) return Message("请先保存当前草稿。");
                int i=browser.FindIndex(entry=>ReleaseKey(entry)==key.Substring("CopyExample/".Length));
                if (i<0 || workshop is not IWorkshopExamples api) return Message("案例已变化，请重新选择。");
                var copy=api.CopyExample(browser[i]);
                return copy.IsSuccess?ActivateDraft(copy.Value,"已复制，副本尚未保存。"):Fault(copy.Error);
            }
            if (key.StartsWith("Favorite/", StringComparison.Ordinal) || key.StartsWith("Unfavorite/", StringComparison.Ordinal))
            {
                string identity=key.Substring(key.IndexOf('/')+1);
                int i=browser.FindIndex(entry=>ReleaseKey(entry)==identity);
                if(i<0)return Message("发布项已改变。");
                var fav = workshop.SetFavoriteEmoji(browser[i], key.StartsWith("Favorite/",StringComparison.Ordinal));
                return fav.IsSuccess ? Message("收藏已更新。") : Fault(fav.Error);
            }
            if (draft == null) return Message("请先打开草稿。");
            var c = draft.Content;
            switch (key)
            {
                case "Save": return SaveStudioDocument();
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
                    if (draft.Kind == WorkKind.Card && NeedsReview(CardText())) return ReviewCopy(beforePublish:true);
                    if (!Version.TryParse(version, out var parsed)) return Message("请输入完整版本号，例如 1.0.0。");
                    var released = workshop.PublishDraft(draft, parsed);
                    return released.IsSuccess ? Message("已发布 " + released.Value.Content.Name + "　" + released.Value.Reference.Version) : Fault(released.Error);
                case "Version": version = value.Trim(); return Refresh();
                case "Name": c.Name = value; break;
                case "Description":
                    if (!c.UseCustomDescription || page != Page.Card) return Message("请先切换为自定义说明。");
                    c.CustomDescription = value;
                    c.ReviewedEffects = CardText()?.Effects ?? "";
                    comparingCopy = false;
                    break;
                case "WorkNote": c.Note=value;break;
                case "WorkBurnout": c.Burnout=!c.Burnout;break;
                case "WorkRetain": c.Retain=!c.Retain;break;
                default:
                    return page == Page.Art ? EditArt(key, value) : page == Page.Graph ? EditGraph(key, value) : Message("该控件已失效。");
            }
            return Edited();
        }

        private bool CanEdit(WorkDraft work)=>work.Content.Blueprint!=null||
            workshop is IWorkshopBlueprintApi graphs&&graphs.ConvertGraph(work).IsSuccess;
        private const string UnavailableDesign="无法展开这份作品。请检查效果连线和引用的方案。";

        private Result<Unit> ActivateDraft(WorkDraft opened, string notice = "")
        {
            status = notice;
            if (opened.Kind == WorkKind.Card && workshop is IWorkshopEditHistoryApi editorApi)
            {
                if(!CanEdit(opened))return Message(UnavailableDesign);
                var resumed = editorApi.OpenEditor(opened);
                return resumed.IsSuccess ? RestoreWorkEditor(resumed.Value) : Fault(resumed.Error);
            }
            editing = null; recoveredView = null; ResetArtEditor(); ResetGraphEditor(); draft = opened; kind = draft.Kind; page = Page.Card; dirty = draft.Revision.Value == 0; frame = 0;
            if(kind==WorkKind.PixelEmoji){ResetEmoji();page=Page.Art;advanced=draft.Content.Art is {} art&&(art.Width!=24||art.Height!=24||art.Frames.Count>8);brush=palette[1];}
            width = draft.Content.Art?.Width ?? 16; height = draft.Content.Art?.Height ?? 16;
            selectedNode = draft.Content.Nodes.FirstOrDefault()?.Id ?? "";
            previewTrigger = draft.Content.Nodes.FirstOrDefault(n => n.Kind == WorkNodeKind.Start)?.Trigger ?? WorkTrigger.Use;
            return Refresh();
        }

        private Result<Unit> Edited()
        {
            if(kind==WorkKind.Card)ResetTrial(false);
            InvalidateCheck(); craftAttempt=null; dirty = true; status = "";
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
            deletingFragment="";
            if(kind==WorkKind.Card&&draft!=null)page=editorTab;
            if(visible&&scopes.HasLocalPlayer&&author.Equals(scopes.LocalPlayer)&&editing!=null)
            {
                var checkpoint=CheckpointWork();
                if(!checkpoint.IsSuccess){status=checkpoint.Error.Message;if(!parentClosed)return checkpoint;}
            }
            CloseExchange();
            ReleaseStudio();
            choosing?.Dispose();choosing=null;
            visible=false;return Refresh();
        }
        private void ClearEditor() { ResetEmoji();ResetStudioTools(); ReleaseStudio(); CloseExchange(); editing = null; recoveredView = null; copiedFragment = ""; ResetArtEditor(); ResetGraphEditor(); visible = false; draft = null; author = null; dirty = false; page = Page.Library; status = ""; browser.Clear(); }
        public void Dispose() { ClearEditor(); watch?.Dispose(); watch = null; }
    }
}
