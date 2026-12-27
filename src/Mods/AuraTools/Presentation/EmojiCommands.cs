using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using V=Aura.Core.Api.Presentation.ViewComponent;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private V EmojiPrompt()
    {
        var items=new List<V>();var commands=new List<V>{Button("Close","取消")};
        PixelArt? art=draft?.Content.Art;
        string title=emojiDialog;
        void Add(params V[] cells)=>items.AddRange(cells);
        switch(emojiDialog)
        {
            case "离开":
                Add(G.Heading("Question","要保存「"+draft!.Content.Name+"」的修改吗？"),Label("Note","保存草稿不会更新已收藏版本。"));
                commands.Add(G.Danger("DiscardLeave","放弃修改"));commands.Add(G.Primary("SaveLeave","保存草稿"));break;
            case "更新收藏":
                var old=workshop.ReadRelease(previousFavorites[replaceIndex]);
                V Edition(string key,string caption,PixelArt? pixels)
                {
                    if(pixels==null||!Editable(pixels,WorkKind.PixelEmoji))return Label(key,"来源不可用");
                    return EV(key,"Info",new[]{60,-1,48},G.Section(key+"Name",caption),EmojiImage(key+"Play",pixels,0,true),
                        Label(key+"Time",pixels.Frames.Count+" 帧    ·    "+pixels.Frames.Sum(x=>x.DurationMs)+" 毫秒"));
                }
                Add(G.Heading("Question","「"+draft!.Content.Name+"」  ·  更新第 "+(replaceIndex+1)+" 个收藏位"),
                    Equal("VersionProof",Edition("Old","原收藏",old.IsSuccess?old.Value.Content.Art:null),Edition("New","本次作品",art)),
                    Label("Keep","更新保留收藏顺序，保留两个版本会多占一个位置。"));
                commands.Add(Button("KeepBoth","保留两个版本",previousFavorites.Count<64));
                commands.Add(G.Primary("ReplaceFavorite","更新原收藏"));break;
            case "适配两秒":
                var fitted=new PixelArt{Width=art!.Width,Height=art.Height,PlayOnce=art.PlayOnce,
                    Frames=art.Frames.Select(f=>new PixelFrame{Rgba=f.Rgba,DurationMs=f.DurationMs}).ToList()};
                FitDurations(fitted);
                Add(G.Heading("DurationCompare","完整作品  "+art.Frames.Sum(x=>x.DurationMs)+" 毫秒    →    2000 毫秒"),
                    Equal("TimeProof",EV("FullTime","Info",new[]{54,-1},G.Section("FullName","原始速度"),EmojiImage("OriginalTime",art,0,true)),
                        EV("FittedTime","Info",new[]{54,-1},G.Section("FittedName","两秒内播放全部帧"),EmojiImage("AdjustedTime",fitted,0,true))),
                    Label("Note","等比例缩短各帧，最短 40 毫秒。可撤销，原收藏不受影响。"));
                commands.Add(G.Primary("ConfirmFit","适配两秒"));break;
            case "导入预览":
                var candidate=emojiPreview!;
                Add(G.Heading("FileInfo",candidate.Width+" × "+candidate.Height+"    ·    "+candidate.Frames.Count+" 帧    ·    "+candidate.Frames.Sum(x=>x.DurationMs)+" 毫秒"),
                    EmojiImage("Imported",candidate,0,true),Input("ImportName",importName,"副本名称"),Label("Mode",candidate.PlayOnce?"单次播放":"循环播放"));
                commands.Add(G.Primary("AcceptFrames","导入为副本"));break;
            case "参考图":
                Add(Label("Info","参考图只在编辑画布中显示，不写入作品和导出的 PNG。"),Button("ChooseReference",reference==null?"选择 PNG 或 JPEG":"更换参考图"));
                if(reference!=null)Add(Equal("Adjust",Button("MoveReference","拖动参考图"),Button("CenterReference","居中"),Button("RemoveReference","移除")),
                    Input("ReferenceScale",scale.ToString(),"缩放 %"),Input("ReferenceOpacity",opacity.ToString(),"不透明度 %"));
                break;
            case "自定义颜色":
                Add(G.Section("ColorCode","红、绿、蓝、透明度    ·    每项两位十六进制"),
                    Input("Brush",brush.ToString("X8",CultureInfo.InvariantCulture),"例如 FF8040FF"),
                    Label("AlphaHint","最后两位 00 为全透明，FF 为不透明。"),
                    new V("BrushColor",PixelCanvas.Swatches(1,1,new[]{brush},brush),false,"当前画笔颜色"),
                    G.Section("UsedColors","最近使用"),
                    recentColors.Count>0?new V("RecentColors",PixelCanvas.Swatches(8,1,recentColors,brush),true,"最近使用的颜色"):
                        Label("NoColors","使用调色板或吸色工具后，最近的颜色会保留在这里。"));
                commands.Add(G.Primary("ColorDone","返回画板"));break;
            case "作品信息":
                Add(Input("Name",draft!.Content.Name,"作品名称"),Button("ExportPng","导出 PNG 序列"),Button("ExportWork","导出作品文件"));
                if(draft.HasImportOriginal)Add(Button("ExportDraftOriginal","导出导入时的原件"));
                break;
            case "像素操作":
                Add(G.CheckBox("EveryFrame","应用到全部帧",allFrames),Label("Scope",region==null?"操作整个画面":"仅操作已选区域"),
                    Equal("Transform",Button("FlipX","水平翻转"),Button("FlipY","垂直翻转")),G.Danger("ClearInk","清空所选区域"));
                break;
            case "画布尺寸":
                Add(Label("Help","保留各帧左上角，超出画布的部分将被裁切。此操作可撤销。"),
                    Input("Width",width.ToString(),"宽度"),Input("Height",height.ToString(),"高度"));
                commands.Add(G.Primary("Resize","调整所有帧"));break;
            case "帧时长":
                Add(G.CheckBox("EveryFrame","应用到全部帧",allFrames),Input("Duration",art!.Frames[frame].DurationMs.ToString(),"每帧 40 至 5000 毫秒"));
                if(art.Frames.Sum(x=>x.DurationMs)>2000)Add(Button("Fit","按比例适配两秒"));break;
        }
        var body=emojiDialog switch
        {
            "导入预览"=>EV("Prompt","Tight",new[]{82,-1,60,66},items.ToArray()),
            "更新收藏" or "适配两秒"=>EV("Prompt","Tight",new[]{82,-1,88},items.ToArray()),
            "自定义颜色"=>EV("Prompt","Tight",new[]{64,68,68,-1,64,120},items.ToArray()),
            _=>G.List("Prompt",items)
        };
        return G.Workspace("EmojiReview",G.Toolbar("DocumentBar",G.Heading("Heading","像素表情工坊    /    "+title)),
            EH("Inset","Line",new[]{-1,-3,-1},Label("Before",""),EV("QuestionCard","Dialog",new[]{-1,64},body,
                Equal("Actions",commands.ToArray())),Label("After","")),G.Toolbar("Footer",Label("Status",status)));
    }
    private Result<Unit> LeaveEmoji(string action)
    {
        ResetEmoji();ResetArtEditor();draft=null;dirty=false;page=Page.Library;
        if(action=="Close")return CloseWorkspace(false);
        return Message("");
    }
    private Result<Unit> PromptEmoji(string caption){emojiDialog=caption;allFrames=false;emojiPlaying=false;return Message("");}
    private Result<Unit>? EmojiAction(string key,string value)
    {
        if(key=="Close"&&emojiDialog!=""){allFrames=false;emojiDialog="";emojiPreview=null;return Message("");}
        if(key=="Close"||key=="Library"&&page==Page.Art)
        {
            if(draft!=null&&dirty){emojiNext=key;return PromptEmoji("离开");}
            return LeaveEmoji(key);
        }
        if(key=="SaveLeave"||key=="DiscardLeave")
        {
            string next=emojiNext;
            if(key=="SaveLeave"){var stored=SaveStudioDocument();if(!stored.IsSuccess||dirty)return stored;}
            return LeaveEmoji(next);
        }
        if(key is "CreateEmoji" or "ReceiveEmoji"){importingEmoji=key=="ReceiveEmoji";return Refresh();}
        if(key=="EmojiQuery"){emojiQuery=value;emojiPage=0;return Refresh();}
        if(key=="OnlyFavorite"){favoritesOnly=!favoritesOnly;emojiPage=0;return Refresh();}
        if(key=="Library"||key=="Releases"){emojiPage=0;emojiQuery="";page=key=="Library"?Page.Library:Page.Releases;return Message("");}
        if(key=="PrevEmoji"||key=="NextEmoji"){emojiPage+=key=="NextEmoji"?1:-1;return Refresh();}
        if(key=="ResumeEmoji")
        {
            var items=workshop.ListDrafts(WorkKind.PixelEmoji);
            if(!items.IsSuccess||items.Value.Count==0)return Message("没有可恢复的草稿。");
            var work=workshop.OpenDraft(WorkKind.PixelEmoji,items.Value.OrderByDescending(x=>x.SavedUtc).First().LocalId);
            return work.IsSuccess?ActivateDraft(work.Value):Fault(work.Error);
        }
        if(workshop is IEmojiLibrary library)
        {
            if(Index(key,"Left/",favoriteList.Count,out int index)||Index(key,"Right/",favoriteList.Count,out index))
            {
                var arranged=library.ArrangeFavorites(favoriteList,index,index+(key.StartsWith("Left/",StringComparison.Ordinal)?-1:1));
                return arranged.IsSuccess?Message("已更新游戏表情排序。"):Fault(arranged.Error);
            }
            if(key=="ImportFrames")
            {
                if(choosing!=null)return Message("请先完成文件选择。");
                var picker=library.ChooseEmoji(read=>{
                    choosing=null;
                    if(!visible||kind!=WorkKind.PixelEmoji||page!=Page.Library)return;
                    if(!read.IsSuccess){Fault(read.Error);return;}
                    importName="导入的表情";emojiPreview=read.Value;PromptEmoji("导入预览");
                });
                if(!picker.IsSuccess)return Fault(picker.Error);
                choosing=picker.Value;return Refresh();
            }
            if(key=="ImportName"&&emojiPreview!=null){importName=value;return Result<Unit>.Success(Unit.Value);}
            if(key=="AcceptFrames"&&emojiPreview!=null)
            {
                var copy=workshop.OpenDraft(WorkKind.PixelEmoji,"w"+Guid.NewGuid().ToString("N"),true);
                if(!copy.IsSuccess)return Fault(copy.Error);
                copy.Value.Content.Name=importName.Trim().Length==0?"导入的表情":importName.Trim();copy.Value.Content.Art=emojiPreview;
                return ActivateDraft(copy.Value,"副本尚未保存。");
            }
        }
        if(draft==null)return null;
        if(key is "SaveFavorite" or "KeepBoth" or "ReplaceFavorite")return PublishEmoji(key);
        if(draft.Content.Art is not {} art||!Editable(art,WorkKind.PixelEmoji))return null;
        if(key=="Paint"&&value.StartsWith("@",StringComparison.Ordinal))return EmojiAction(value.Substring(1),"")??EditArt(value.Substring(1),"");
        if(key is "WorkUndo" or "WorkRedo" or "UndoArt" or "RedoArt")
        {
            region=null;copyRegion=emojiPlaying=false;
            if(tool==ArtTool.Translate)tool=ArtTool.Brush;
            return EditArt(key is "WorkUndo" or "UndoArt"?"UndoArt":"RedoArt","");
        }
        if(Index(key,"Frame/",art.Frames.Count,out int nextFrame))
        {
            emojiPlaying=false;
            if(value!=null&&Index(value,"Frame/",art.Frames.Count,out int from)&&from>=0&&from<art.Frames.Count&&from!=nextFrame)
            {
                RememberArt(art);var move=art.Frames[from];art.Frames.RemoveAt(from);art.Frames.Insert(nextFrame,move);
                frame=nextFrame;return Edited();
            }
            frame=nextFrame;return Refresh();
        }
        switch(key)
        {
            case "Play":emojiPlaying=!emojiPlaying;return Refresh();
            case "Bubble":gamePreview=!gamePreview;emojiPlaying=gamePreview;return Refresh();
            case "PlayOnce":case "Loop":return art.PlayOnce==(key=="PlayOnce")?Refresh():EditArt("Playback","");
            case "Onion":onion=!onion;return Refresh();
            case "Advanced":if(advanced&&(art.Width!=24||art.Height!=24||art.Frames.Count>8))return Message("基础制作使用 24 × 24、最多八帧。");return EditArt(key,value);
            case "ImageSize":return PromptEmoji("画布尺寸");
            case "Resize":advanced=true;region=null;tool=ArtTool.Brush;emojiDialog="";return EditArt(key,value);
            case "SetDuration":return PromptEmoji("帧时长");
            case "EveryFrame":allFrames=!allFrames;return Refresh();
            case "Duration":
                if(!int.TryParse(value,out int ms)||ms<40||ms>5000)return Message("帧时长为 40 至 5000 毫秒。");
                RememberArt(art);if(allFrames)foreach(var item in art.Frames)item.DurationMs=ms;else art.Frames[frame].DurationMs=ms;
                emojiDialog="";allFrames=false;return Edited();
            case "Fit":return PromptEmoji("适配两秒");
            case "ConfirmFit":
                if(art.Frames.Sum(x=>x.DurationMs)<=2000)return Message("作品已在两秒以内。");
                RememberArt(art);FitDurations(art);emojiDialog="";return Edited();
            case "Grid":artViewport.ShowGrid=!artViewport.ShowGrid;return Refresh();
            case "Larger":case "Smaller":artViewport.ZoomBy(key=="Larger"?1:-1);return Refresh();
            case "CenterArt":artViewport.Reset();return Refresh();
            case "ReferenceMenu":return PromptEmoji("参考图");
            case "ColorOptions":return PromptEmoji("自定义颜色");
            case "ColorDone":emojiDialog="";return Refresh();
            case "RecentColors":
                if(!int.TryParse(value,out int recent)||recent<0||recent>=recentColors.Count)return Message("请从已有颜色中选择。");
                SelectColor(recentColors[recent],tool==ArtTool.Fill?ArtTool.Fill:ArtTool.Brush);return Refresh();
            case "MoreEmoji":return PromptEmoji("作品信息");
            case "ChooseReference":case "MoveReference":case "RemoveReference":case "CenterReference":emojiDialog="";return EditArt(key,value);
            case "PanPixels":tool=ArtTool.Pan;return Refresh();
            case "Transform":return PromptEmoji("像素操作");
            case "SelectPixels":tool=ArtTool.Select;return Refresh();
            case "CopyPixels":case "MovePixels":tool=ArtTool.Translate;copyRegion=key=="CopyPixels";return Refresh();
            case "Deselect":region=null;tool=ArtTool.Brush;return Refresh();
            case "Paint" when tool==ArtTool.Select||tool==ArtTool.Translate:
                var coords=value.Split(',');
                if(coords.Length!=2||!int.TryParse(coords[0],out int a)||!int.TryParse(coords[1],out int b))return Message("请在画布中选择区域。");
                if(tool==ArtTool.Translate)return TransformPixels(art,"Translate",a,b);
                if(a<0||b<0||a>=art.Width*art.Height||b>=art.Width*art.Height)return Message("请在画布内框选。");
                region=(Math.Min(a%art.Width,b%art.Width),Math.Min(a/art.Width,b/art.Width),Math.Max(a%art.Width,b%art.Width),Math.Max(a/art.Width,b/art.Width));
                return Refresh();
            case "ClearInk":case "FlipX":case "FlipY":return TransformPixels(art,key,0,0);
        }
        return null;
    }
    private Result<Unit> TransformPixels(PixelArt art,string action,int dx,int dy)
    {
        var (l,t,r,b)=region??(0,0,art.Width-1,art.Height-1);
        if(l<0||t<0||r>=art.Width||b>=art.Height)return Message("请重新框选像素。");
        dx=Math.Clamp(dx,-l,art.Width-1-r);dy=Math.Clamp(dy,-t,art.Height-1-b);
        RememberArt(art);
        foreach(var frameData in allFrames&&action!="Translate"?art.Frames.AsEnumerable():new[]{art.Frames[frame]})
        {
            var target=frameData.Rgba;var initial=(byte[])target.Clone();
            if(action!="Translate"||!copyRegion)
                for(int y=t;y<=b;y++)Array.Clear(target,(y*art.Width+l)*4,(r-l+1)*4);
            if(action=="ClearInk")continue;
            for(int y=t;y<=b;y++)for(int x=l;x<=r;x++)
            {
                int ox=action=="FlipX"?l+r-x:x,oy=action=="FlipY"?t+b-y:y;
                Buffer.BlockCopy(initial,(oy*art.Width+ox)*4,target,((y+dy)*art.Width+x+dx)*4,4);
            }
        }
        if(region!=null)region=(l+dx,t+dy,r+dx,b+dy);
        emojiDialog="";allFrames=false;return Edited();
    }
    // Keep the shortest frames visible. Round cumulative time so the total remains exactly two seconds.
    private static void FitDurations(PixelArt art)
    {
        int remaining=2000;
        var active=art.Frames.ToList();
        while(active.Count>0)
        {
            int weight=active.Sum(item=>item.DurationMs);
            var shortFrames=active.Where(item=>(long)item.DurationMs*remaining<40L*weight).ToArray();
            if(shortFrames.Length==0)
            {
                int cumulative=0,allocated=0;
                foreach(var item in active)
                {
                    cumulative+=item.DurationMs;
                    int end=(int)Math.Round((double)cumulative*remaining/weight);
                    item.DurationMs=end-allocated;allocated=end;
                }
                return;
            }
            foreach(var item in shortFrames){item.DurationMs=40;remaining-=40;active.Remove(item);}
        }
    }
    private Result<Unit> PublishEmoji(string command)
    {
        if(draft==null||draft.Kind!=WorkKind.PixelEmoji)return Message("请先选择表情。");
        if(command=="SaveFavorite")
        {
            var prior=workshop.ListFavoriteEmojis();if(!prior.IsSuccess)return Fault(prior.Error);
            previousFavorites=prior.Value;
            if(!dirty&&previousFavorites.Any(x=>x.Id.Equals(draft.Resource)&&x.Version.Equals(new Version(1,0,checked((int)draft.Revision.Value)))))return Message("当前版本已收藏。");
            replaceIndex=previousFavorites.ToList().FindLastIndex(x=>x.Id.Equals(draft.Resource));
            if(replaceIndex>=0&&(dirty||previousFavorites[replaceIndex].Version.Build!=draft.Revision.Value))return PromptEmoji("更新收藏");
            if(replaceIndex<0&&prior.Value.Count>=64)return Message("请先腾出一个收藏位置。");
        }
        if(dirty||draft.Revision.Value==0)
        {
            var stored=workshop.SaveDraft(draft);if(!stored.IsSuccess)return Fault(stored.Error);
            draft=stored.Value;dirty=false;
        }
        var release=workshop.PublishDraft(draft,new Version(1,0,checked((int)draft.Revision.Value)));
        if(!release.IsSuccess)return Fault(release.Error);
        var updated=command=="ReplaceFavorite"&&workshop is IEmojiLibrary api?
            api.ArrangeFavorites(previousFavorites,replaceIndex,replaceIndex,release.Value.Reference):
            workshop.SetFavoriteEmoji(release.Value.Reference,true);
        emojiDialog="";
        return Message(updated.IsSuccess?"已保存并收藏「"+draft.Content.Name+"」。":"作品已发布，收藏未修改。"+updated.Error.Message);
    }
}
