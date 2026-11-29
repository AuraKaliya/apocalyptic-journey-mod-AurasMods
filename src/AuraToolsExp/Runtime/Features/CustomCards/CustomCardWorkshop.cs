using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Features.Settings;
using AuraTools.DetailUi;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace AuraToolsExp.Dll.Features.CustomCards;

public static class CustomCardWorkshop
{
    public static void Show(Transform parent)
    {
        CustomCardWorkshopController? controller=null;
        var window=CustomCardWorkshopController.Overlay("AuraTools.CustomCards",parent,TextCatalog.Text("卡牌工坊"),fullWindow:true,canClose:()=>controller==null||controller.SaveBeforeClose());
        controller=window.AddComponent<CustomCardWorkshopController>();controller.Build(window.transform);
    }
}

internal sealed partial class CustomCardWorkshopController : MonoBehaviour
{
    private CustomCardDocument doc=new();
    private readonly CardBlueprintHistory history=new();
    private readonly CardBlueprintCompilationCache compilationCache=new();
    private CardBlueprintDependencyReport? dependencyReport;
    private CustomCardDocument? dependencyOwner;
    private IDisposable? resourceWatch;
    private volatile bool resourceRefreshPending;
    private CustomCardGraphEditor? graphEditor;
    private Transform root=null!,content=null!;
    private TMP_Text status=null!;
    private TMP_Text? documentTitle;
    private TMP_Text? saveState;
    private readonly Dictionary<int,Button> workspaceTabs=new();
    private Button craft=null!;
    private Button undoButton=null!,redoButton=null!,previewButton=null!;
    private Button moreButton=null!;
    private GameObject? sideRoot;
    private CustomCardPreview sidePreview=null!;
    private TMP_Text previewIssue=null!;
    private CustomCardCompilation? compilation;
    private string librarySearch="";
    private bool libraryTemplates;
    private bool showGameArtwork;
    private string artworkSelection="";
    private Transform workspace=null!;
    private int tab;
    private bool dirty;
    private bool pendingSemanticEdit;
    private bool rebuilding;
    private bool viewPending;
    private int renderedTab=-1;
    private readonly Dictionary<int,float> scrollPositions=new();
    private readonly Dictionary<string,float> innerScrollPositions=new();
    private int editorTab;
    private string graphDocumentId="";
    private string[] graphSelection=Array.Empty<string>();

    internal void Build(Transform parent)
    {
        root=parent;
        LoadEditorSession();
        resourceWatch=CustomCardArtworkCatalog.Watch(()=>resourceRefreshPending=true);
        var windowLayout=parent.GetComponent<VerticalLayoutGroup>();windowLayout.padding=new(0,0,0,0);windowLayout.spacing=0;
        var header=parent.Find("Header");var close=header.GetComponentsInChildren<Button>().FirstOrDefault();
        var headerLayout=header.GetComponent<HorizontalLayoutGroup>();headerLayout.padding=new(20,20,10,10);headerLayout.spacing=8;
        var title=header.GetComponentInChildren<TMP_Text>();title.GetComponent<LayoutElement>().flexibleWidth=0;title.GetComponent<LayoutElement>().preferredWidth=100;
        var mark=CustomCardUi.CreateRect("WorkshopMark",header,new(.5f,.5f),new(.5f,.5f),new(.5f,.5f),new(18,18));CustomCardUi.SetFixedSize(mark,20,20);var glyph=mark.AddComponent<CustomCardIcon>();glyph.Icon=CardIcon.Layers;glyph.color=CustomCardVisuals.Gold;glyph.raycastTarget=false;mark.transform.SetAsFirstSibling();
        title.transform.SetSiblingIndex(1);
        if(close!=null)Secondary(Button(header,TextCatalog.Text("返回"),()=>close.onClick.Invoke(),56)).transform.SetAsFirstSibling();
        documentTitle=CustomCardUi.AddTmpText(header,"",16,TextAnchor.MiddleLeft,CustomCardVisuals.Ink,36,0,160);
        documentTitle.textWrappingMode=TextWrappingModes.NoWrap;
        saveState=CustomCardUi.AddTmpText(header,"",12,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,36,0,52);
        Spacer(header);
        Secondary(Button(header,TextCatalog.Text("作品库"),Library,84));saveButton=Button(header,TextCatalog.Text("保存"),Save,56);
        craft=Button(header,TextCatalog.Text("制作到仓库"),Craft,124);CustomCardControls.Style(craft,CardControlKind.Primary);
        moreButton=CustomCardControls.IconButton(header,CardIcon.More,TextCatalog.Text("更多"),DocumentMenu);if(close!=null)close.transform.SetAsLastSibling();
        CustomCardUi.SetFixedHeight(header.gameObject,60);CustomCardControls.Rule(parent);
        var tabs=CommandRow(parent,"Tabs");tabs.GetComponent<HorizontalLayoutGroup>().padding=new(20,20,0,0);tabs.GetComponent<HorizontalLayoutGroup>().spacing=8;
        CustomCardUi.SetFixedHeight(tabs.gameObject,48);
        foreach(var item in new[]{(0,TextCatalog.Text("效果蓝图")),(1,TextCatalog.Text("卡牌属性")),(2,TextCatalog.Text("卡面"))})
        {int index=item.Item1;workspaceTabs[index]=Button(tabs,item.Item2,()=>Navigate(index),index<2?78:48,48);}
        Spacer(tabs);
        Secondary(Button(tabs,TextCatalog.Text("节点指南"),()=>Guide(),88));
        undoButton=CustomCardControls.IconButton(tabs,CardIcon.Undo,TextCatalog.Text("撤销"),()=>History(false));redoButton=CustomCardControls.IconButton(tabs,CardIcon.Redo,TextCatalog.Text("重做"),()=>History(true));
        previewButton=Secondary(Button(tabs,TextCatalog.Text("成品预览"),Preview,104,40));CustomCardControls.Rule(parent);
        var body=CustomCardUi.CreateLayout("CustomCardWorkspace",parent);workspace=body.transform;body.AddComponent<LayoutElement>().flexibleHeight=1;
        var workspaceLayout=body.AddComponent<ToolboxWorkspaceLayout>();workspaceLayout.padding=new(24,24,20,20);
        content=CustomCardUi.CreateScroll(workspace,"CustomCards");
        var side=Column(workspace,"CustomCardSidePreview");sideRoot=side.gameObject;
        var sideLayout=sideRoot.AddComponent<LayoutElement>();sideLayout.minWidth=0;sideLayout.preferredWidth=248;sideLayout.flexibleWidth=0;
        side.GetComponent<VerticalLayoutGroup>().padding=new(16,16,20,20);CustomCardUi.AddImage(sideRoot,CustomCardVisuals.Node);
        CustomCardControls.Border(sideRoot,ToolboxDesignTokens.BorderSubtle);
        var heading=CommandRow(side,"PreviewHeading");CustomCardUi.AddTmpText(heading,TextCatalog.Text("实时预览"),12,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,36,1);CustomCardControls.IconButton(heading,CardIcon.Expand,TextCatalog.Text("放大"),Preview);
        sidePreview=CustomCardPreview.Create(side,320,Preview);previewIssue=CustomCardUi.AddTmpText(side,"",13,TextAnchor.UpperLeft,CustomCardVisuals.Error,60);
        var previewLayout=sidePreview.GetComponent<LayoutElement>();previewLayout.minHeight=240;previewLayout.flexibleHeight=1;
        var issueLayout=previewIssue.GetComponent<LayoutElement>();issueLayout.minHeight=0;issueLayout.preferredHeight=-1;
        CustomCardControls.Rule(parent);status=CustomCardUi.AddTmpText(parent,"",12,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,24);status.margin=new(20,0,20,0);
        Render();
    }
    private void Navigate(int page){if(!CustomCardInputFeedback.CommitAll(root))return;CaptureEditorViews();CustomCardUiLifetime.ReleaseFocus(root);if(tab<=2)editorTab=tab;tab=page;recoveryWritten=false;Render();}
    private void Guide(CardGraphNode? node=null)=>CustomCardGuide.Show(root,root,node);
    private void Render()
    {
        if(rebuilding || this==null)return;
        BindHistory();CaptureEditorViews();
        rebuilding=true;
        var scroll=content.GetComponentInParent<ScrollRect>();
        foreach(var inner in content.GetComponentsInChildren<ScrollRect>())innerScrollPositions[renderedTab+"/"+inner.name]=inner.verticalNormalizedPosition;
        if(renderedTab>=0&&scroll!=null)scrollPositions[renderedTab]=scroll.content.rect.height>scroll.viewport.rect.height?scroll.verticalNormalizedPosition:1;
        var position=scrollPositions.TryGetValue(tab,out var savedPosition)?savedPosition:1;renderedTab=tab;
        if(graphEditor!=null&&graphDocumentId==doc.Id)graphSelection=graphEditor.Selection.ToArray();
        CustomCardUiLifetime.Clear(content);
        var contentLayout=content.GetComponent<VerticalLayoutGroup>();contentLayout.childForceExpandWidth=true;contentLayout.childAlignment=TextAnchor.UpperLeft;contentLayout.spacing=16;contentLayout.padding=tab==0?new RectOffset():new(0,0,0,12);
        if(scroll!=null)
        {
            var surface=scroll.GetComponent<Image>()??scroll.gameObject.AddComponent<Image>();
            surface.color=tab==1?CustomCardVisuals.Node:Color.clear;
            if(tab==1)CustomCardControls.Border(scroll.gameObject,ToolboxDesignTokens.BorderSubtle);
            var surfaceBorder=scroll.transform.Find("ControlBorder");if(surfaceBorder!=null)surfaceBorder.gameObject.SetActive(tab==1);
        }
        graphEditor=null;pixelEditor=null;
        foreach(var item in workspaceTabs)CustomCardControls.Style(item.Value,item.Key==tab?CardControlKind.ActiveTab:CardControlKind.Tab);
        UpdateSidebarVisibility();
        if(!hasDocument&&tab!=6)Welcome();else switch(tab){case 0:Rules();break;case 1:Basics();break;case 2:Artwork();break;case 6:LibraryPage();break;default:Scripts();break;}
        UpdateSidebarVisibility();RefreshState();
        rebuilding=false;
        Canvas.ForceUpdateCanvases();if(scroll!=null)scroll.verticalNormalizedPosition=position;
        foreach(var inner in content.GetComponentsInChildren<ScrollRect>())if(innerScrollPositions.TryGetValue(tab+"/"+inner.name,out var innerPosition))inner.verticalNormalizedPosition=innerPosition;
        InputStateChanged();
    }
    private void QueueRender()
    {
        if(viewPending)return;viewPending=true;StartCoroutine(NextRender());
    }
    private IEnumerator NextRender(){yield return null;viewPending=false;Render();}
    internal void Change(Action action,bool render=true,CardBlueprintEditPart part=CardBlueprintEditPart.Attributes)
    {
        if(!hasDocument||!CustomCardInputFeedback.CommitAll(root))return;
        Record(part);try{action();}finally{FinishEdit();}
        if(render)QueueRender();else RefreshState();
    }
    internal void Record(CardBlueprintEditPart part=CardBlueprintEditPart.All,bool semantic=true)
    {
        if(!hasDocument)return;BindHistory();FinishEdit();history.Record(doc,part);pendingSemanticEdit=semantic;recoveryWritten=false;
    }
    private void BindHistory(){if(hasDocument&&history.EnsureDocument(doc)){pendingSemanticEdit=false;dirty=doc.Revision==0;}}
    private void FinishEdit()
    {
        if(!hasDocument){dirty=false;return;}BindHistory();bool changed=history.Commit(doc);
        if(changed&&pendingSemanticEdit)InvalidateCompilation();pendingSemanticEdit=false;
        dirty=doc.Revision==0||history.HasChanges||inputBuffers.Count>0;
    }
    private void History(bool redo)
    {
        if(!hasDocument||!CustomCardInputFeedback.CommitAll(root))return;
        FinishEdit();if(!(redo?history.Redo(doc):history.Undo(doc)))return;
        InvalidateCompilation();dirty=doc.Revision==0||history.HasChanges||inputBuffers.Count>0;recoveryWritten=false;Render();
    }
    private void InvalidateCompilation(){compilationCache.Invalidate();dependencyReport=null;}
    private CustomCardCompilation CompileDraft()=>compilationCache.Get(doc,CustomCardNative.BuffName);
    private CardBlueprintDependencyReport Dependencies()
    {
        if(dependencyReport==null||dependencyOwner!=doc){dependencyOwner=doc;dependencyReport=CardBlueprintDependencies.Analyze(doc,CustomCardNative.ResolveReference);}
        return dependencyReport;
    }
    private void Update()
    {
        if(!resourceRefreshPending)return;resourceRefreshPending=false;InvalidateCompilation();
        if(root!=null){RefreshState();graphEditor?.Refresh();}
    }
    private void RefreshState()
    {
        dirty=hasDocument&&(doc.Revision==0||history.HasChanges||inputBuffers.Count>0);
        saveButton.interactable=hasDocument;foreach(var item in workspaceTabs)item.Value.interactable=hasDocument;
        if(!hasDocument)
        {
            if(documentTitle!=null)documentTitle.text=TextCatalog.Text("尚未打开蓝图");if(saveState!=null)saveState.text="";
            craft.interactable=undoButton.interactable=redoButton.interactable=false;previewIssue.gameObject.SetActive(false);status.text=recoveryError;return;
        }
        if(documentTitle!=null){documentTitle.text=doc.Name;documentTitle.GetComponent<LayoutElement>().preferredWidth=Mathf.Min(documentTitle.GetPreferredValues(doc.Name).x+4,Mathf.Max(60,Mathf.Min(320,((RectTransform)root).rect.width-760)));}
        if(saveState!=null)saveState.text=dirty?TextCatalog.Text("未保存"):doc.Revision>0?TextCatalog.Text("已保存"):TextCatalog.Text("新作品");
        var validation=compilation=CompileDraft();var dependencies=Dependencies();
        craft.interactable=validation.Success&&!dependencies.BlocksCraft;
        status.text=validation.Success?dependencies.BlocksCraft?TextCatalog.Text("制作所需资源缺失，请在“更多 → 蓝图依赖”中查看。"):"":validation.Issues.FirstOrDefault()?.Message??TextCatalog.Text("无法制作");
        status.color=CustomCardVisuals.Error;
        undoButton.interactable=history.UndoCount>0;redoButton.interactable=history.RedoCount>0;
        previewIssue.text=validation.Success?"":validation.Issues.FirstOrDefault()?.Message??"";
        previewIssue.gameObject.SetActive(!validation.Success);
        sidePreview.Bind(doc,validation);
        InputStateChanged();
    }
    private void Report(string message,bool error=false){status.text=message;status.color=error?CustomCardUi.ErrorText:CustomCardUi.SuccessText;}
    internal void InputStateChanged()
    {
        if(rebuilding||root==null)return;
        bool invalid=root.GetComponentsInChildren<CustomCardInputFeedback>().Any(f=>f.HasError);
        if(craft!=null)craft.interactable=hasDocument&&compilation?.Success==true&&!Dependencies().BlocksCraft&&!invalid;
        if(graphEditor!=null)graphEditor.SetInputError(invalid);
    }
    private void Do(Action action){try{action();}catch(Exception ex){Report(ex.Message,true);}}
    private void Save()=>SaveCurrent();
    private bool SaveCurrent()
    {
        if(!hasDocument||!CustomCardInputFeedback.CommitAll(root))return false;CustomCardUiLifetime.ReleaseFocus(root);
        if(inputBuffers.Count>0){Report(TextCatalog.Text("仍有未提交的输入，请返回对应字段修正后保存。"),true);return false;}
        try{FinishEdit();CustomCardLibrary.Save(doc);history.MarkSaved(doc);dirty=false;recoveryWritten=false;RefreshState();if(!SaveEditorSession())Report(TextCatalog.Text("作品已保存，但编辑恢复记录更新失败。请在关闭前重试。"),true);return true;}
        catch(Exception ex){Report(TextCatalog.Text("保存失败：{0}", ex.Message),true);return false;}
    }
    internal bool SaveBeforeClose()
    {
        if(recoveryError.Length>0&&!hasDocument)return true;
        graphEditor?.CancelInteraction();
        if(!SaveEditorSession())return false;
        using(CustomCardInputFeedback.SuspendEditing(root))CustomCardUiLifetime.ReleaseFocus(root);
        return true;
    }
    private void Craft()
    {
        if(!hasDocument||!CustomCardInputFeedback.CommitAll(root))return;
        if(inputBuffers.Count>0){Report(TextCatalog.Text("仍有未提交的输入，请修正后制作。"),true);return;}
        CustomCardUiLifetime.ReleaseFocus(root);
        Do(()=>{CustomCardNative.Craft(doc);Report(TextCatalog.Text("已将「{0}」制作到仓库。", doc.Name));});
    }
    private void Export()
    {
        if(!hasDocument||!CustomCardInputFeedback.CommitAll(root))return;
        Do(()=>{var path=CustomCardLibrary.ExportWithReferences(doc,Dependencies().Items.Select(i=>i.Reference).ToArray());GUIUtility.systemCopyBuffer=path;Report(TextCatalog.Text("蓝图已导出，路径已复制：{0}", path));ShowDependencies(TextCatalog.Text("蓝图已导出；文件路径已复制。"));});
    }
    private void Import()
    {
        OptionalFileDialog.PickFileAsync(TextCatalog.Text("导入自建卡牌"),new[]{new OptionalFileDialogFilter(TextCatalog.Text("自建卡牌作品"),"*.auracard.json;*.json")},"json",Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),result=>
        {if(this==null)return;if(result.Selected)Do(()=>SwitchTo(CustomCardLibrary.Import(result.Path),()=>ShowDependencies(TextCatalog.Text("蓝图已导入。缺少资源仍可保存和编辑。"))));else if(result.Status!=OptionalFileDialogStatus.Cancelled)Report(result.Message,true);});
    }
    private void Switch(CustomCardDocument next)=>SwitchTo(next,null);
    private void NewDocument()=>SwitchTo(new(),null);
    private void SwitchTo(CustomCardDocument next,Action? applied)
    {
        if(recoveryError.Length>0){Report(recoveryError,true);return;}
        CustomCardInputFeedback.CommitForRecovery(root);
        FinishEdit();
        void Apply()
        {
            var previous=CaptureEditorState();using var suspended=CustomCardInputFeedback.SuspendEditing(root);
            hasDocument=true;doc=next;history.Clear();history.EnsureDocument(doc);pendingSemanticEdit=false;InvalidateCompilation();
            inputBuffers.Clear();graphSelection=Array.Empty<string>();graphView=null;pixelView=new();graphDocumentId=pixelDocumentId="";
            scrollPositions.Clear();innerScrollPositions.Clear();tab=editorTab=0;showGameArtwork=false;artworkSelection=next.Artwork.TemplateIcon;
            TryConvertLegacyArtwork();FinishEdit();Render();recoveryWritten=false;
            if(!SaveEditorSession()){ApplyEditorState(previous);Render();Report(TextCatalog.Text("切换失败，原编辑内容已保留。"),true);return;}
            applied?.Invoke();
        }
        if(!hasDocument||!dirty){Apply();return;}
        var window=Overlay("CustomCards.Switch",root,TextCatalog.Text("切换作品"),maxWidth:620,preferredHeight:250);
        Hint(window.transform,TextCatalog.Text("「{0}」有未保存的修改。", doc.Name));var row=Row(window.transform,"SwitchActions");
        void Close()=>CustomCardUiLifetime.Destroy(window.transform.parent.gameObject);
        Button(row,TextCatalog.Text("保存并切换"),()=>{if(SaveCurrent()){Close();Apply();}},140);
        Secondary(Button(row,TextCatalog.Text("丢弃并切换"),()=>{Close();Apply();},130));Secondary(Button(row,TextCatalog.Text("取消"),Close,70));
    }
    private void Library()
    {
        Navigate(6);
    }
    private void LibraryPage()
    {
        var toolbar=Row(content,"LibraryToolbar");
        Secondary(Button(toolbar,TextCatalog.Text("返回编辑"),()=>Navigate(editorTab),94));
        CustomCardControls.Segments(toolbar,new[]{TextCatalog.Text("我的作品"),TextCatalog.Text("内置模板")},libraryTemplates?1:0,i=>{libraryTemplates=i==1;QueueRender();},110,false);
        Button(toolbar,TextCatalog.Text("新建卡牌"),NewDocument,110);Secondary(Button(toolbar,TextCatalog.Text("导入作品"),Import,96));
        var input=CustomCardUi.AddTmpInput(content,librarySearch,TextCatalog.Text("搜索作品"),_=>{},320);CustomCardFormStyle.Input(input);
        var list=CustomCardUi.CreateLayout("LibraryItems",content);
        list.AddComponent<CustomCardFillAvailable>().Configure(content.GetComponentInParent<ScrollRect>().viewport,124,240);
        var browser=list.AddComponent<CustomCardLibraryBrowser>();
        browser.Build(libraryTemplates,librarySearch,item=>Switch(item),item=>{if(hasDocument&&doc.Id==item.Id){ClearActiveDocument();RefreshState();SaveEditorSession();}},Do,message=>Report(message),PreviewDocument);
        input.onValueChanged.RemoveAllListeners();input.onValueChanged.AddListener(v=>{librarySearch=v;browser.Search(v);});
    }
    private void Basics()
    {
        var sheet=Column(content,"CardPropertiesSheet");
        var stack=sheet.GetComponent<VerticalLayoutGroup>();stack.padding=new(24,24,16,16);stack.spacing=16;
        var basic=Section(sheet,TextCatalog.Text("基础属性"));
        var basicTitle=basic.GetComponentInChildren<TMP_Text>();basicTitle.fontSize=20;CustomCardUi.SetFixedHeight(basicTitle.gameObject,32);
        Field(basic,TextCatalog.Text("卡牌名称"),doc.Name,v=>Change(()=>doc.Name=v,false));
        var pair=CustomCardUi.CreateLayout("CostAndRarity",basic);pair.AddComponent<ToolboxFieldPairLayout>();
        var cost=Bound(pair.transform,200,"Cost");
        CustomCardUi.AddTmpText(cost,TextCatalog.Text("能量费用"),14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,24);
        var stepper=CommandRow(cost,"CostStepper");CustomCardUi.SetFixedSize(stepper.gameObject,160,40);
        stepper.GetComponent<HorizontalLayoutGroup>().spacing=0;
        CustomCardUi.AddImage(stepper.gameObject,CustomCardVisuals.Well);CustomCardControls.Border(stepper.gameObject,CustomCardVisuals.Border);
        Secondary(Button(stepper,"−",()=>Change(()=>doc.Cost=Math.Max(0,doc.Cost-1)),32));
        var costInput=NumberInput(stepper,doc.Cost,v=>Change(()=>doc.Cost=double.IsNaN(v)?-1:(int)v,false),70);
        CustomCardFormStyle.Input(costInput,false);costInput.textComponent.alignment=TextAlignmentOptions.Center;costInput.targetGraphic.color=Color.clear;
        var costSize=costInput.GetComponent<LayoutElement>();costSize.minWidth=0;costSize.flexibleWidth=1;
        costInput.transform.Find("ControlBorder").gameObject.SetActive(false);
        CustomCardInputFeedback.Attach(costInput).SetSurface(stepper.gameObject);
        CustomCardInputFeedback.BindNumber(costInput,CardNumber.Plain(doc.Cost),v=>Change(()=>doc.Cost=(int)v,false),true,0,99);
        CustomCardInputFeedback.SetRecoveryKey(costInput,"card.cost");
        Secondary(Button(stepper,"＋",()=>Change(()=>doc.Cost=Math.Min(99,doc.Cost+1)),32));
        var rarity=Bound(pair.transform,240,"Rarity");
        CustomCardUi.AddTmpText(rarity,TextCatalog.Text("稀有度"),14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,24);
        Select(rarity,new[]{TextCatalog.Text("一阶"),TextCatalog.Text("二阶"),TextCatalog.Text("三阶")},doc.Rarity-1,i=>Change(()=>doc.Rarity=i+1,false),240);
        var type=Bound(basic,320,"CardType");
        CustomCardUi.AddTmpText(type,TextCatalog.Text("卡牌类型"),14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,24);
        CustomCardControls.Segments(type,new[]{TextCatalog.Text("攻击牌"),TextCatalog.Text("技能牌")},doc.Targeted?0:1,i=>Change(()=>doc.Targeted=i==0),160,false);
        CustomCardControls.Rule(sheet);
        var traits=Section(sheet,TextCatalog.Text("特性与风味"));
        var traitsTitle=traits.GetComponentInChildren<TMP_Text>();traitsTitle.fontSize=20;CustomCardUi.SetFixedHeight(traitsTitle.gameObject,32);
        var tags=Row(Bound(traits,560,"Traits"),"Tags");
        CustomCardControls.Check(tags,TextCatalog.Text("焚毁"),doc.Burnout,v=>Change(()=>doc.Burnout=v,false));
        CustomCardControls.Check(tags,TextCatalog.Text("保留"),doc.Retain,v=>Change(()=>doc.Retain=v,false));
        Field(traits,TextCatalog.Text("风味文字 · 可选"),doc.Note,v=>Change(()=>doc.Note=v,false),96,560);
    }
    private void Rules()
    {
        if(doc.MigrationReview.Count>0)
        {
            Hint(content,TextCatalog.Text("迁移待修订：{0}", string.Join("；",doc.MigrationReview)),CustomCardUi.ErrorText);
            Button(content,TextCatalog.Text("已检查，采用蓝图中的明确顺序"),()=>Change(()=>doc.MigrationReview.Clear()),330);
        }
        var host=CustomCardUi.CreateLayout("BlueprintEditor",content);
        graphEditor=host.AddComponent<CustomCardGraphEditor>();
        graphEditor.Build(doc,()=>Record(CardBlueprintEditPart.Graph),change=>
        {
            // Fitting, zooming and locating only change the viewport. They must not
            // enroll the untouched starting document in close/interruption autosave.
            recoveryWritten=false;if(change==CustomCardGraphChange.View)return;
            FinishEdit();
            if(change==CustomCardGraphChange.Content)RefreshState();
            else {if(saveState!=null)saveState.text=dirty?TextCatalog.Text("未保存"):doc.Revision>0?TextCatalog.Text("已保存"):TextCatalog.Text("新作品");undoButton.interactable=history.UndoCount>0;redoButton.interactable=history.RedoCount>0;}
        },(parent,current,picked)=>Do(()=>CustomCardStatePicker.Show(parent,current,picked)),message=>Report(message),Guide,CompileDraft,()=>Record(CardBlueprintEditPart.Graph,false));
        if(graphView!=null)graphEditor.RestoreView(graphView);
        if(graphDocumentId==doc.Id)graphEditor.RestoreSelection(graphSelection);
        graphDocumentId=doc.Id;
    }
    private void OpenIssue(string id)
    {
        if(tab!=0){tab=0;Render();}
        graphEditor?.FocusNode(id);
    }
    private void DocumentMenu()
    {
        var anchor=moreButton.transform;
        if(!hasDocument){CustomCardPopover.Show(anchor,new[]{TextCatalog.Text("新建蓝图"),TextCatalog.Text("导入蓝图"),TextCatalog.Text("节点指南")},-1,i=>{if(i==0)NewDocument();else if(i==1)Import();else Guide();});return;}
        Action[] actions={ NewDocument,()=>Switch(doc.Duplicate()),Import,Export,()=>ShowDependencies(),()=>Navigate(5),()=>Guide() };
        CustomCardPopover.Show(anchor,new[]{TextCatalog.Text("新建卡牌"),TextCatalog.Text("另存副本"),TextCatalog.Text("导入作品"),TextCatalog.Text("导出作品"),TextCatalog.Text("蓝图依赖"),TextCatalog.Text("查看生成脚本"),TextCatalog.Text("节点指南")},-1,i=>actions[i]());
    }
    private void Artwork()
    {
        var source=Bound(content,320,"ArtworkSource");
        CustomCardControls.Segments(source,new[]{TextCatalog.Text("自绘卡面"),TextCatalog.Text("游戏卡面")},showGameArtwork?1:0,i=>{if(!CustomCardInputFeedback.CommitAll(root))return;showGameArtwork=i==1;QueueRender();},160,false);
        if(showGameArtwork)
        {
            var browser=CustomCardUi.CreateLayout("GameArtworkBrowser",content);
            browser.AddComponent<CustomCardFillAvailable>().Configure(content.GetComponentInParent<ScrollRect>().viewport,68,240);
            browser.AddComponent<CustomCardArtworkBrowser>().Build(doc,key=>
            {
                artworkSelection=key;return true;
            },(RectTransform)workspace,48,sprite=>Do(()=>RecreateArtwork(sprite)),artworkSelection);
            return;
        }
        if(!doc.Artwork.UsePixels)
        {
            Hint(content,TextCatalog.Text("旧版卡面尚未转换到画布。可以转换原素材，也可以导入图片或重新绘制。"),CustomCardVisuals.Error);
            Button(content,TextCatalog.Text("转换旧卡面"),()=>Do(()=>{if(!TryConvertLegacyArtwork())throw new InvalidOperationException(TextCatalog.Text("原卡面尚不可用，请加载对应资源或选择其他素材。"));QueueRender();}),150);
        }
        var host=Column(content,"EmbeddedPixelEditor");
        host.gameObject.AddComponent<CustomCardFillAvailable>().Configure(content.GetComponentInParent<ScrollRect>().viewport,doc.Artwork.UsePixels?68:160,240);
        var pixel=host.gameObject.AddComponent<CardPixelEditorController>();pixel.Build(host,doc.Artwork,()=>Record(CardBlueprintEditPart.Artwork),()=>{FinishEdit();RefreshState();});
        pixel.RestoreView(pixelView);pixelEditor=pixel;pixelDocumentId=doc.Id;
    }
    private bool TryConvertLegacyArtwork()
    {
        if(doc.Artwork.UsePixels)return false;
        try
        {
            var sprite=CustomCardArtworkCatalog.Load(new(){Key=doc.Artwork.TemplateIcon});if(sprite==null)return false;
            using var source=CustomCardImageSource.FromSprite(sprite);
            var next=CardBlueprintImage.Convert(source.Raster,doc.Artwork.Size==128?128:64,new());
            Record(CardBlueprintEditPart.Artwork);doc.Artwork=next;FinishEdit();return true;
        }
        catch(Exception error){AuraToolsLog.Warn("[CustomCard] legacy artwork remains pending: "+error.Message);return false;}
    }
    private void RecreateArtwork(Sprite sprite)
    {
        if(!CustomCardInputFeedback.CommitAll(root))return;
        using var source=CustomCardImageSource.FromSprite(sprite);
        var next=CardBlueprintImage.Convert(source.Raster,doc.Artwork.Size==128?128:64,new());
        Change(()=>{doc.Artwork=next;showGameArtwork=false;},part:CardBlueprintEditPart.Artwork);
    }
    private void Preview()
    {
        if(!hasDocument)return;
        CustomCardUiLifetime.ReleaseFocus(root);PreviewDocument(doc);
    }
    private void PreviewDocument(CustomCardDocument document)
    {
        var window=Overlay("CustomCards.Preview",root,document.Name,maxWidth:520,preferredHeight:720);
        var preview=CustomCardPreview.Create(window.transform,560);preview.GetComponent<LayoutElement>().flexibleHeight=1;preview.GetComponent<LayoutElement>().minHeight=240;
        var result=document==doc?CompileDraft():CustomCardCompiler.Compile(document,CustomCardNative.BuffName);preview.Bind(document,result);
        if(!result.Success)Hint(window.transform,result.Issues.FirstOrDefault()?.Message??TextCatalog.Text("效果尚未完成"),CustomCardVisuals.Error);
    }
    private void Scripts()
    {
        Secondary(Button(content,TextCatalog.Text("返回编辑"),()=>Navigate(editorTab),94));
        var compilation=CompileDraft();
        if(!compilation.Success){foreach(var issue in compilation.Issues)Hint(content,issue.Message,CustomCardUi.ErrorText);return;}
        var row=Row(content,"ScriptActions");Button(row,TextCatalog.Text("检查游戏 Lua 语法"),()=>Do(()=>{CustomCardNative.CheckLua(compilation);Report(TextCatalog.Text("所有生成脚本的 Lua 语法检查通过；未执行战斗效果。"));}),230);
        Button(row,TextCatalog.Text("复制全部脚本"),()=>{GUIUtility.systemCopyBuffer=string.Join("\n\n",compilation.Scripts.Select(p=>"-- "+p.Key+"\n"+p.Value));Report(TextCatalog.Text("生成脚本已复制。"));},190);
        foreach(var pair in compilation.Scripts)
        {
            Hint(content,pair.Key);
            var text=CustomCardUi.AddTmpText(content,pair.Value,13,TextAnchor.UpperLeft,CustomCardUi.Text,Math.Max(70,pair.Value.Split('\n').Length*18));text.richText=false;
        }
    }
    private void OnDestroy()
    {
        resourceWatch?.Dispose();
        if(sessionReady&&!recoveryWritten&&recoveryError.Length==0&&!SaveEditorSession())AuraToolsLog.Warn("[CustomCard] interrupted editor recovery write failed.");
    }
    private void OnRectTransformDimensionsChange()=>UpdateSidebarVisibility();
    private void UpdateSidebarVisibility()
    {
        if(sideRoot==null||root==null)return;
        float width=Mathf.Max(0,((root as RectTransform)?.rect.width??0)-48);
        bool visible=hasDocument&&tab==1&&width>=960;
        var layout=workspace.GetComponent<ToolboxWorkspaceLayout>();
        layout.Maximum=tab==1?1144:tab==2||tab==6?1440:float.MaxValue;
        layout.PreviewWidth=width>=1200?320:280;
        layout.padding=tab==0?new RectOffset():new(24,24,20,20);
        if(sideRoot.activeSelf!=visible)sideRoot.SetActive(visible);
        if(previewButton!=null)previewButton.gameObject.SetActive(hasDocument&&(tab==1||tab==2));
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)workspace);
    }
    internal static Transform Row(Transform parent,string name)
    {
        var row=CustomCardUi.CreateLayout(name,parent);row.AddComponent<CustomCardFlowLayout>();return row.transform;
    }
    internal static Transform Column(Transform parent,string name)
    {
        var col=CustomCardUi.CreateLayout(name,parent);var layout=col.AddComponent<VerticalLayoutGroup>();layout.spacing=5;layout.childControlHeight=true;layout.childControlWidth=true;layout.childForceExpandHeight=false;return col.transform;
    }
    internal static Button Button(Transform parent,string name,Action action,float width=120,float height=36)
    {
        // The workshop owns this skin and its feedback; the shared toolbox button has a separate theme state machine.
        var root=CustomCardUi.CreateLayout("CardAction."+name,parent);CustomCardUi.SetFixedSize(root,Math.Min(width,Math.Max(180,Screen.width-112)),height);
        var background=CustomCardUi.AddImage(root,Color.white);var button=root.AddComponent<Button>();button.targetGraphic=background;
        button.onClick.AddListener(()=>CustomCardUi.RunConfigAction(action));root.AddComponent<AuraUiButtonSoundRelay>().Configure(button,AuraUiButtonSoundStyle.Pure);
        var label=CustomCardUi.AddTmpText(root.transform,name,15,TextAnchor.MiddleCenter,CustomCardVisuals.Ink,height);label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;
        label.rectTransform.anchorMin=Vector2.zero;label.rectTransform.anchorMax=Vector2.one;label.rectTransform.offsetMin=new(6,2);label.rectTransform.offsetMax=new(-6,-2);
        CustomCardVisuals.Button(button);return button;
    }
    internal static Button Secondary(Button button){CustomCardControls.Style(button,CardControlKind.Secondary);return button;}
    internal static Button Destructive(Button button){CustomCardControls.Style(button,CardControlKind.Destructive);return button;}
    internal static GameObject Overlay(string name,Transform parent,string title,Action? close=null,float maxWidth=1180,Func<bool>? canClose=null,float preferredHeight=0,bool fullWindow=false)
    {
        var window=CustomCardUi.CreateOverlay(name,parent,title,close,maxWidth:maxWidth,canClose:canClose,fullWindow:fullWindow,preferredHeight:preferredHeight);window.transform.parent.gameObject.AddComponent<CustomCardFocusOwner>();CustomCardWindowStyle.Skin(window);return window;
    }
    internal static Transform Section(Transform parent,string title,string subtitle="")
    {
        var panel=Column(parent,"Section."+title);var layout=panel.GetComponent<VerticalLayoutGroup>();layout.padding=new RectOffset();layout.spacing=8;layout.childForceExpandWidth=true;
        var heading=CustomCardUi.AddTmpText(panel,title,16,TextAnchor.MiddleLeft,CustomCardVisuals.Ink,24);
        if(subtitle.Length>0)CustomCardUi.AddTmpText(panel,subtitle,12,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,22);
        return panel;
    }
    private static Transform Bound(Transform parent,float maximum,string name)
    {
        var root=CustomCardUi.CreateLayout(name,parent);root.AddComponent<ToolboxFieldSlot>().Maximum=maximum;return root.transform;
    }
    private static void Field(Transform parent,string title,string value,Action<string> change,float height=40,float maximum=480)
    {
        var slot=Bound(parent,maximum,"Field."+title);
        CustomCardUi.AddTmpText(slot,title,14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,24);
        var input=CustomCardUi.AddTmpInput(slot,value,height>40?TextCatalog.Text("为这张卡留下一句话…"):title,_=>{},maximum,height);
        CustomCardFormStyle.Input(input,false);
        if(height>40){input.lineType=TMP_InputField.LineType.MultiLineNewline;input.textComponent.textWrappingMode=TextWrappingModes.Normal;input.textComponent.alignment=TextAlignmentOptions.TopLeft;}
        input.characterLimit=height>40?300:40;
        CustomCardInputFeedback.Bind(input,change,height>40?null:v=>string.IsNullOrWhiteSpace(v)?TextCatalog.Text("请填写卡牌名称。"):null);
        CustomCardInputFeedback.SetRecoveryKey(input,height>40?"card.note":"card.name");
    }
    internal static Transform CommandRow(Transform parent,string name)
    {
        var row=CustomCardUi.CreateLayout(name,parent);CustomCardUi.SetFixedHeight(row,40);var layout=row.AddComponent<HorizontalLayoutGroup>();layout.spacing=8;layout.childControlHeight=true;layout.childControlWidth=true;layout.childForceExpandWidth=false;layout.childForceExpandHeight=true;return row.transform;
    }
    internal static void Spacer(Transform parent){var go=CustomCardUi.CreateLayout("Spacer",parent);var e=go.AddComponent<LayoutElement>();e.minWidth=0;e.flexibleWidth=1;}
    internal static Transform TwoColumns(Transform parent,string name)
    {
        var row=CustomCardUi.CreateLayout(name,parent);var layout=row.AddComponent<HorizontalLayoutGroup>();layout.spacing=16;layout.childControlWidth=layout.childControlHeight=true;layout.childForceExpandWidth=true;layout.childForceExpandHeight=false;return row.transform;
    }
    internal static Transform FlexibleColumn(Transform parent,string name)
    {var result=Column(parent,name);var e=result.gameObject.AddComponent<LayoutElement>();e.minWidth=0;e.preferredWidth=0;e.flexibleWidth=1;return result;}
    internal static void Confirm(Transform parent,string name,string title,string explanation,string confirm,Action action)
    {
        var window=Overlay(name,parent,title,maxWidth:560,preferredHeight:250);Hint(window.transform,explanation);var row=Row(window.transform,"ConfirmationActions");Button(row,TextCatalog.Text("取消"),()=>CustomCardUiLifetime.Destroy(window.transform.parent.gameObject),80);Destructive(Button(row,confirm,()=>{action();CustomCardUiLifetime.Destroy(window.transform.parent.gameObject);},160));
    }
    internal static void Hint(Transform parent,string text,Color? color=null)
    {
        var label=CustomCardUi.AddTmpText(parent,text,15,TextAnchor.MiddleLeft,color??CustomCardVisuals.Muted,36);
        var layout=label.GetComponent<LayoutElement>();layout.minHeight=24;layout.preferredHeight=-1;layout.flexibleHeight=0;label.textWrappingMode=TextWrappingModes.Normal;
    }
    internal static void Label(Transform parent,string text,float width=130)=>CustomCardUi.AddTmpText(parent,text,16,TextAnchor.MiddleLeft,CustomCardVisuals.Ink,40,0,width);
    internal static Button Select(Transform parent,IReadOnlyList<string> labels,int selected,Action<int> change,float width=230)=>CustomCardControls.Select(parent,labels,selected,change,width);
    internal static TMP_InputField NumberInput(Transform parent,double value,Action<double> change,float width=92)
    {
        var input=CustomCardUi.AddTmpInput(parent,value.ToString("R",CultureInfo.InvariantCulture),TextCatalog.Text("数字"),_=>{},width,40);
        CustomCardFormStyle.Input(input,false);
        CustomCardInputFeedback.BindNumber(input,CardNumber.Plain(value),change);
        return input;
    }
    private static void TextInput(Transform parent,string name,string value,Action<string> change,float width)
    {
        var row=Row(parent,name);Label(row,name,110);var input=CustomCardUi.AddTmpInput(row,value,name,_=>{},width,40);
        CustomCardInputFeedback.Bind(input,change);
    }
}
