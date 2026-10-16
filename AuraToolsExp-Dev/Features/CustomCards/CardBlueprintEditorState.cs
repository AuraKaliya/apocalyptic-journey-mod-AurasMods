using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Features.CustomCards;

public sealed class CardBlueprintPixelView
{
    public float Zoom {get;set;}=1;
    public float PanX {get;set;}
    public float PanY {get;set;}
    public int Tool {get;set;}
    public byte Color {get;set;}=2;
    public bool Grid {get;set;}=true;
}
public sealed class CardBlueprintGraphView
{
    public string Search {get;set;}="";
    public string Category {get;set;}=TextCatalog.Text("全部");
    public string[] CollapsedCategories {get;set;}=Array.Empty<string>();
    public bool PaletteCollapsed {get;set;}
    public bool InspectorCollapsed {get;set;}
}

/// <summary>The last editing workspace, never an entry in the saved-work library.</summary>
public sealed class CardBlueprintEditorState
{
    public int SchemaVersion {get;set;}=1;
    public string? Document {get;set;}
    public string History {get;set;}="";
    public int Page {get;set;}
    public int EditorPage {get;set;}
    public bool GameArtwork {get;set;}
    public string ArtworkSelection {get;set;}="";
    public string LibrarySearch {get;set;}="";
    public bool LibraryTemplates {get;set;}
    public string[] Selection {get;set;}=Array.Empty<string>();
    public Dictionary<string,string> Inputs {get;set;}=new(StringComparer.Ordinal);
    public Dictionary<int,float> ScrollPositions {get;set;}=new();
    public Dictionary<string,float> InnerScrollPositions {get;set;}=new();
    public CardBlueprintPixelView PixelView {get;set;}=new();
    public CardBlueprintGraphView? GraphView {get;set;}

    internal CustomCardDocument? Validate()
    {
        bool Text(string? value,int limit)=>value!=null&&value.Length<=limit;
        bool Coordinate(float value)=>!float.IsNaN(value)&&!float.IsInfinity(value)&&Math.Abs(value)<=1000000;
        if(SchemaVersion!=1||!new[]{0,1,2,5,6}.Contains(Page)||EditorPage<0||EditorPage>2||!Text(ArtworkSelection,500)||!Text(LibrarySearch,500)||
            History==null||History.Length>(CardBlueprintHistory.MaximumArchiveBytes+2)/3*4||Selection==null||Selection.Length>1024||Selection.Any(id=>!Text(id,100))||
            Inputs==null||Inputs.Count>4096||Inputs.Any(p=>!Text(p.Key,250)||!Text(p.Value,4096))||
            ScrollPositions==null||ScrollPositions.Count>8||ScrollPositions.Any(p=>!Coordinate(p.Value))||
            InnerScrollPositions==null||InnerScrollPositions.Count>32||InnerScrollPositions.Any(p=>!Text(p.Key,250)||!Coordinate(p.Value))||
            PixelView==null||!Coordinate(PixelView.Zoom)||PixelView.Zoom<.5f||PixelView.Zoom>8||!Coordinate(PixelView.PanX)||!Coordinate(PixelView.PanY)||PixelView.Tool<0||PixelView.Tool>3||PixelView.Color>31||
            GraphView!=null&&(!Text(GraphView.Search,500)||!Text(GraphView.Category,100)||GraphView.CollapsedCategories==null||GraphView.CollapsedCategories.Length>32||GraphView.CollapsedCategories.Any(c=>!Text(c,100))))
            throw new InvalidOperationException(TextCatalog.Text("编辑恢复记录的结构或版本无效，原文件保持不变。"));
        if(Document==null)
        {
            if(History.Length>0||Inputs.Count>0)throw new InvalidOperationException(TextCatalog.Text("空编辑会话包含不匹配的数据。"));return null;
        }
        var document=CardBlueprintMigration.Read(Document);
        var history=new CardBlueprintHistory();history.Import(document,History);
        return document;
    }
}
