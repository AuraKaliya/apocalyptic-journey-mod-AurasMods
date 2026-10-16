using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraTools.DetailUi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static AuraToolsExp.Dll.Features.CustomCards.CustomCardWorkshopController;

namespace AuraToolsExp.Dll.Features.CustomCards;

/// <summary>A page-owned read snapshot; search never rereads storage or compiles offscreen cards.</summary>
internal sealed class CustomCardLibraryBrowser : MonoBehaviour
{
    private CustomCardLibraryEntry[] records=Array.Empty<CustomCardLibraryEntry>(),filtered=Array.Empty<CustomCardLibraryEntry>();
    private readonly Dictionary<CustomCardDocument,CustomCardCompilation> compilations=new();
    private ToolboxVirtualGrid grid=null!;
    private TMP_Text message=null!;
    private Action<CustomCardDocument> open=null!,deleted=null!;
    private Action<CustomCardDocument> preview=null!;
    private Action<Action> run=null!;
    private Action<string> report=null!;
    private bool templates;
    private string query="";
    private volatile bool refreshPending;
    private IDisposable? libraryWatch,resourceWatch;

    internal void Build(bool builtIn,string search,Action<CustomCardDocument> edit,Action<CustomCardDocument> onDeleted,Action<Action> execute,Action<string> notify,Action<CustomCardDocument> magnify)
    {
        templates=builtIn;query=search;open=edit;deleted=onDeleted;run=execute;report=notify;preview=magnify;
        var layout=gameObject.AddComponent<VerticalLayoutGroup>();layout.spacing=8;layout.childControlWidth=layout.childControlHeight=true;layout.childForceExpandHeight=false;
        message=CustomCardUi.AddTmpText(transform,"",14,TextAnchor.MiddleLeft,CustomCardVisuals.Muted,28);
        var content=CustomCardUi.CreateScroll(transform,"LibraryResults");
        grid=content.gameObject.AddComponent<ToolboxVirtualGrid>();grid.MaximumColumns=1;grid.TileHeight=228;
        grid.Configure(content.GetComponentInParent<ScrollRect>(),CreateRow,BindRow);
        libraryWatch=CustomCardLibrary.Watch(()=>refreshPending=true);
        resourceWatch=CustomCardArtworkCatalog.Watch(()=>refreshPending=true);
        Reload();
    }
    internal void Search(string value){query=value;Filter(true);}
    private void Reload()
    {
        try
        {
            records=templates?Enumerable.Range(0,CardBlueprintTemplates.Names.Length).Select(i=>CardBlueprintTemplates.Create(i)).Select(d=>new CustomCardLibraryEntry{Document=d,Name=d.Name}).ToArray():CustomCardLibrary.ReadEntries().ToArray();
            compilations.Clear();Filter(false);
        }
        catch(Exception error){records=filtered=Array.Empty<CustomCardLibraryEntry>();compilations.Clear();message.text=error.Message;grid.SetCount(0);}
    }
    private void Filter(bool reset)
    {
        filtered=records.Where(r=>r.Name.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).OrderBy(r=>r.Document!=null).ToArray();
        message.text=filtered.Length>0?TextCatalog.Text("{0} 项作品", filtered.Length):query.Length>0?TextCatalog.Text("没有匹配的作品。"):TextCatalog.Text("还没有作品，从新建卡牌或内置模板开始。");
        grid.SetCount(filtered.Length,reset);
    }
    private GameObject CreateRow(Transform parent)
    {
        var root=CustomCardUi.CreateLayout("LibraryItem",parent);CustomCardUi.AddImage(root,CustomCardVisuals.Node);
        var layout=root.AddComponent<HorizontalLayoutGroup>();layout.spacing=16;layout.padding=new(16,16,12,12);
        layout.childControlWidth=layout.childControlHeight=true;layout.childForceExpandWidth=layout.childForceExpandHeight=false;
        var row=root.AddComponent<CustomCardLibraryRow>();
        row.Preview=CustomCardPreview.Create(root.transform,190,()=>{if(row.Entry?.Document!=null)row.Open?.Invoke(row.Entry.Document);});
        var size=row.Preview.GetComponent<LayoutElement>();size.minWidth=size.preferredWidth=140;size.flexibleWidth=0;
        var details=Column(root.transform,"Details");details.gameObject.AddComponent<LayoutElement>().flexibleWidth=1;
        row.Title=CustomCardUi.AddTmpText(details,"",18,TextAnchor.MiddleLeft,CustomCardVisuals.Ink,32);
        row.Summary=CustomCardUi.AddTmpText(details,"",14,TextAnchor.UpperLeft,CustomCardVisuals.Muted,106);row.Summary.overflowMode=TextOverflowModes.Ellipsis;
        var actions=Row(details,"LibraryActions");
        row.Edit=Button(actions,templates?TextCatalog.Text("从模板新建"):TextCatalog.Text("编辑"),()=>{if(row.Entry?.Document!=null)open(row.Entry.Document.Copy());},templates?132:72);
        row.Copy=Secondary(Button(actions,TextCatalog.Text("复制"),()=>{if(row.Entry?.Document!=null)open(row.Entry.Document.Duplicate());},64));
        row.Export=Secondary(Button(actions,TextCatalog.Text("导出原始数据"),()=>{if(row.Entry!=null)run(()=>{GUIUtility.systemCopyBuffer=CustomCardLibrary.ExportRaw(row.Entry);report(TextCatalog.Text("原始作品已导出，路径已复制。"));});},140));
        row.Delete=Destructive(Button(actions,TextCatalog.Text("删除"),()=>
        {
            var entry=row.Entry;if(entry==null)return;
            Confirm(transform,"CustomCards.Delete",TextCatalog.Text("删除设计稿"),entry.Document==null?TextCatalog.Text("建议先导出原始数据；删除不会影响已制作的卡牌。"):TextCatalog.Text("已制作的卡牌会保留。"),TextCatalog.Text("删除"),()=>run(()=>
            {
                if(entry.Document==null)CustomCardLibrary.DeleteUnreadable(entry);
                else{CustomCardLibrary.Delete(entry.Document);deleted(entry.Document);}
                refreshPending=true;
            }));
        },64));
        return root;
    }
    private void BindRow(GameObject root,int index)
    {
        var row=root.GetComponent<CustomCardLibraryRow>();var entry=filtered[index];row.Entry=entry;row.Open=preview;
        row.Title.text=entry.Name;bool valid=entry.Document!=null;
        row.Edit.gameObject.SetActive(valid);row.Copy.gameObject.SetActive(valid&&!templates);row.Export.gameObject.SetActive(!valid);row.Delete.gameObject.SetActive(!templates);
        row.Delete.GetComponentInChildren<TMP_Text>().text=valid?TextCatalog.Text("删除"):TextCatalog.Text("删除异常作品");
        CustomCardUi.SetFixedSize(row.Delete.gameObject,valid?64:140,36);
        if(!valid){row.Preview.gameObject.SetActive(false);row.Summary.text=TextCatalog.Text("无法读取：{0}", entry.Error);return;}
        var document=entry.Document!;
        if(!compilations.TryGetValue(document,out var result)){result=CustomCardCompiler.Compile(document,CustomCardNative.BuffName);compilations.Add(document,result);}
        row.Preview.Bind(document,result);row.Preview.gameObject.SetActive(true);
        row.Summary.text=TextCatalog.Text("{0} 能量 · {1}\n{2}", document.Cost, (document.Targeted?TextCatalog.Text("攻击牌"):TextCatalog.Text("技能牌")), (result.Success?result.Description:result.Issues.FirstOrDefault()?.Message??"效果尚未完成"));
    }
    private void Update(){if(refreshPending){refreshPending=false;Reload();}}
    private void OnApplicationFocus(bool focused){if(focused)refreshPending=true;}
    private void OnDestroy(){libraryWatch?.Dispose();resourceWatch?.Dispose();compilations.Clear();}
}

internal sealed class CustomCardLibraryRow : MonoBehaviour
{
    internal CustomCardLibraryEntry? Entry;
    internal Action<CustomCardDocument>? Open;
    internal CustomCardPreview Preview=null!;
    internal TMP_Text Title=null!,Summary=null!;
    internal Button Edit=null!,Copy=null!,Delete=null!,Export=null!;
}
