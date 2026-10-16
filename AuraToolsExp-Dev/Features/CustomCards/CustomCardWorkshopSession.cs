using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal sealed partial class CustomCardWorkshopController
{
    private bool hasDocument;
    private long editorRevision;
    private bool recoveryWritten,recoverySaving,sessionReady;
    private string recoveryError="";
    private Dictionary<string,string> inputBuffers=new(StringComparer.Ordinal);
    private CardBlueprintPixelView pixelView=new();
    private CardPixelEditorController? pixelEditor;
    private CardBlueprintGraphView? graphView;
    private string pixelDocumentId="";
    private Button saveButton=null!;

    internal bool TryRestoreInput(string key,out string value)=>inputBuffers.TryGetValue(key,out value!);
    internal void TrackInput(string key,string value,bool pending)
    {
        if(!hasDocument||key.Length==0)return;
        if(pending)inputBuffers[key]=value;else inputBuffers.Remove(key);
        recoveryWritten=false;dirty=doc.Revision==0||history.HasChanges||inputBuffers.Count>0;
        if(saveState!=null)saveState.text=dirty?TextCatalog.Text("未保存"):TextCatalog.Text("已保存");
    }
    private void LoadEditorSession()
    {
        try
        {
            var state=CustomCardEditorStore.Read(out editorRevision);ApplyEditorState(state);recoveryWritten=true;
            if(hasDocument)
            {
                try
                {
                    var saved=CustomCardLibrary.List().FirstOrDefault(d=>d.Id==doc.Id);
                    if(saved!=null&&saved.Revision!=doc.Revision&&history.MatchesContent(saved)){doc.Revision=saved.Revision;history.MarkSaved(doc);recoveryWritten=false;}
                    else if(saved==null&&doc.Revision>0){doc.Revision=0;recoveryWritten=false;}
                    dirty=doc.Revision==0||history.HasChanges||inputBuffers.Count>0;
                }
                catch(Exception error){AuraToolsExp.Dll.Infrastructure.AuraToolsLog.Warn("[CustomCard] library reconciliation: "+error.Message);}
            }
        }
        catch(Exception error){hasDocument=false;recoveryError=error.Message;}
        sessionReady=true;
    }
    private void ApplyEditorState(CardBlueprintEditorState state)
    {
        var restored=state.Validate();hasDocument=restored!=null;doc=restored??new();
        history.Clear();if(hasDocument)history.Import(doc,state.History);
        tab=state.Page;editorTab=state.EditorPage;showGameArtwork=state.GameArtwork;artworkSelection=state.ArtworkSelection;
        librarySearch=state.LibrarySearch;libraryTemplates=state.LibraryTemplates;
        graphSelection=state.Selection.ToArray();graphDocumentId=hasDocument?doc.Id:"";
        inputBuffers=new(state.Inputs,StringComparer.Ordinal);pixelView=state.PixelView;graphView=state.GraphView;
        scrollPositions.Clear();foreach(var item in state.ScrollPositions)scrollPositions[item.Key]=item.Value;
        innerScrollPositions.Clear();foreach(var item in state.InnerScrollPositions)innerScrollPositions[item.Key]=item.Value;
        pendingSemanticEdit=false;dirty=hasDocument&&(doc.Revision==0||history.HasChanges||inputBuffers.Count>0);
        InvalidateCompilation();
    }
    private void CaptureEditorViews()
    {
        if(root==null||content==null)return;
        if(hasDocument&&graphEditor!=null&&graphDocumentId==doc.Id){graphSelection=graphEditor.Selection.ToArray();graphView=graphEditor.CaptureView();}
        if(hasDocument&&pixelEditor!=null&&pixelDocumentId==doc.Id)pixelView=pixelEditor.CaptureView();
        var scroll=content.GetComponentInParent<ScrollRect>();
        if(renderedTab>=0&&scroll!=null)scrollPositions[renderedTab]=scroll.content.rect.height>scroll.viewport.rect.height?scroll.verticalNormalizedPosition:1;
        foreach(var inner in content.GetComponentsInChildren<ScrollRect>())innerScrollPositions[renderedTab+"/"+inner.name]=inner.verticalNormalizedPosition;
    }
    private CardBlueprintEditorState CaptureEditorState()
    {
        if(hasDocument){CustomCardInputFeedback.CommitForRecovery(root);FinishEdit();}
        CaptureEditorViews();
        return new()
        {
            Document=hasDocument?CardBlueprintStoragePolicy.Serialize(doc):null,
            History=hasDocument?history.Export(doc):"",Page=tab,EditorPage=editorTab,GameArtwork=showGameArtwork,ArtworkSelection=artworkSelection,
            LibrarySearch=librarySearch,LibraryTemplates=libraryTemplates,Selection=hasDocument?graphSelection:Array.Empty<string>(),
            Inputs=hasDocument?new(inputBuffers,StringComparer.Ordinal):new(),ScrollPositions=new(scrollPositions),InnerScrollPositions=new(innerScrollPositions),
            PixelView=pixelView,GraphView=graphView
        };
    }
    private bool SaveEditorSession()
    {
        if(!sessionReady||recoverySaving)return true;
        if(recoveryError.Length>0){if(status!=null)Report(recoveryError,true);return false;}
        recoverySaving=true;
        try{editorRevision=CustomCardEditorStore.Write(CaptureEditorState(),editorRevision);recoveryWritten=true;return true;}
        catch(Exception error){if(status!=null)Report(TextCatalog.Text("编辑状态保留失败，窗口保持打开：{0}", error.Message),true);return false;}
        finally{recoverySaving=false;}
    }
    private void Welcome()
    {
        var intro=Section(content,TextCatalog.Text("继续你的卡牌设计"),recoveryError.Length>0?recoveryError:TextCatalog.Text("还没有上次编辑记录。新建蓝图，或从作品库打开一份作品。"));
        var actions=Row(intro,"WelcomeActions");
        var create=Button(actions,TextCatalog.Text("新建蓝图"),NewDocument,130);create.interactable=recoveryError.Length==0;
        Secondary(Button(actions,TextCatalog.Text("打开作品"),Library,110));
        var import=Secondary(Button(actions,TextCatalog.Text("导入蓝图"),Import,110));import.interactable=recoveryError.Length==0;
    }
    private void ClearActiveDocument()
    {
        hasDocument=false;doc=new();history.Clear();inputBuffers.Clear();graphSelection=Array.Empty<string>();graphView=null;pixelView=new();
        graphDocumentId=pixelDocumentId="";pendingSemanticEdit=false;dirty=false;recoveryWritten=false;InvalidateCompilation();
    }
    private void OnDisable()
    {
        if(sessionReady&&recoveryError.Length==0)SaveEditorSession();
    }
}
