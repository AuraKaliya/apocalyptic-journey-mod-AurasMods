using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal static class LegacyEditorImportView
{
    internal static WorkEditorView From(LegacyCardEditorSession session)
    {
        var old=session.Viewport;
        int editorPage=old.Page<=2?old.Page:old.EditorPage;
        var view=new WorkEditorView{ Page=editorPage switch {0=>"Graph",2=>"Art",_=>"Card"}, Selected=old.Selection.ToList() };
        var fields=view.Fields;
        static string N(double value)=>value.ToString("R",CultureInfo.InvariantCulture);
        fields["legacy.source.sha256"]=session.SourceSha256;
        fields["legacy.source.revision"]=session.SourceRevision.ToString(CultureInfo.InvariantCulture);
        fields["legacy.work.id"]=session.OriginalId;
        fields["legacy.work.revision"]=session.OriginalRevision.ToString(CultureInfo.InvariantCulture);
        fields["legacy.page"]=N(old.Page);fields["legacy.editorPage"]=N(old.EditorPage);
        fields["legacy.graph.hasView"]=old.HasGraphView.ToString();
        fields["legacy.graph.panX"]=N(old.GraphPanX);fields["legacy.graph.panY"]=N(old.GraphPanY);fields["legacy.graph.zoom"]=N(old.GraphZoom);
        if(old.CanApplyGraphView)
        {
            fields["diagram.x"]=N(old.OriginX);fields["diagram.y"]=N(old.OriginY);fields["diagram.scale"]=N(old.AppliedGraphZoom);
        }
        fields["graph.filter"]=old.GraphSearch;
        if(old.Selection.Count>0)fields["graph.selected"]=old.Selection[0];
        for(int start=0;start<old.Selection.Count;start+=32)
            fields["legacy.selection."+start]=string.Concat(old.Selection.Skip(start).Take(32).Select(s=>s.Length.ToString(CultureInfo.InvariantCulture)+":"+s));
        fields["legacy.graph.category"]=old.GraphCategory;
        fields["legacy.graph.paletteCollapsed"]=old.PaletteCollapsed.ToString();
        fields["legacy.graph.inspectorCollapsed"]=old.InspectorCollapsed.ToString();
        for(int i=0;i<old.CollapsedCategories.Count;i++)fields["legacy.graph.category."+i]=old.CollapsedCategories[i];
        fields["legacy.art.game"]=old.GameArtwork.ToString();fields["legacy.art.selection"]=old.ArtworkSelection;
        fields["legacy.library.search"]=old.LibrarySearch;fields["legacy.library.templates"]=old.LibraryTemplates.ToString();
        fields["legacy.pixel.zoom"]=N(old.PixelZoom);fields["legacy.pixel.panX"]=N(old.PixelPanX);fields["legacy.pixel.panY"]=N(old.PixelPanY);
        fields["legacy.pixel.tool"]=N(old.PixelTool);fields["legacy.pixel.color"]=N(old.PixelColor);fields["legacy.pixel.grid"]=old.PixelGrid.ToString();
        fields["art.brush"]=(old.PixelTool==1?0u:old.PixelRgba).ToString("X8",CultureInfo.InvariantCulture);
        if(old.PixelTool!=3)fields["art.tool"]=old.PixelTool==2?"Fill":"Brush";
        foreach(var p in old.PendingInputs)fields["legacy.input."+p.Key]=p.Value;
        foreach(var p in old.ScrollPositions)fields["legacy.scroll."+p.Key]=N(p.Value);
        foreach(var p in old.InnerScrollPositions)fields["legacy.innerScroll."+p.Key]=N(p.Value);
        return view;
    }
}
