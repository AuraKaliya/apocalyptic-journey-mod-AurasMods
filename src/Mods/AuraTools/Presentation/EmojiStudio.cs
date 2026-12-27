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
    private string emojiDialog="",emojiNext="";
    private int emojiPage;
    private bool importingEmoji;
    private string importName="";
    private string emojiQuery="";
    private bool favoritesOnly;
    private bool emojiPlaying,onion,copyRegion,allFrames,gamePreview;
    private PixelArt? emojiPreview;
    private (int left,int top,int right,int bottom)? region;
    private IReadOnlyList<PublishedResourceRef> favoriteList=Array.Empty<PublishedResourceRef>();
    private IReadOnlyList<PublishedResourceRef> previousFavorites=Array.Empty<PublishedResourceRef>();
    private int replaceIndex=-1;
    private void ResetEmoji()
    {
        emojiDialog=emojiNext=emojiQuery="";importingEmoji=favoritesOnly=false;emojiPage=0;emojiPlaying=onion=copyRegion=allFrames=gamePreview=false;
        region=null;emojiPreview=null;replaceIndex=-1;previousFavorites=Array.Empty<PublishedResourceRef>();
    }
    private static V EH(string id,string style,int[] sizes,params V[] children)=>G.CollectionRegion(id,true,style,sizes,children);
    private static V EV(string id,string style,int[] sizes,params V[] children)=>G.CollectionRegion(id,false,style,sizes,children);
    private static V Equal(string id,params V[] cells)=>EH(id,"Line",cells.Select(_=>-1).ToArray(),cells);
    private static V EmojiImage(string key,PixelArt art,int selected,bool play=false,bool hover=false,int limit=0)
    {
        ViewBitmap Image(PixelFrame f)
        {
            byte[] pixels=new byte[f.Rgba.Length];
            int stride=art.Width*4;
            for(int i=0;i<art.Height;i++)Buffer.BlockCopy(f.Rgba,i*stride,pixels,(art.Height-1-i)*stride,stride);
            return new ViewBitmap(art.Width,art.Height,pixels);
        }
        var frames=play?art.Frames.ToArray():new[]{art.Frames[Math.Clamp(selected,0,art.Frames.Count-1)]};
        return new V(key,new ViewSequence(frames.Select(Image).ToArray(),frames.Select(x=>Math.Clamp(x.DurationMs,40,5000)).ToArray(),
            !art.PlayOnce,hover,limit),"表情预览");
    }
    private V EmojiWindow(ViewContext context)
    {
        if(emojiDialog!="")return EmojiPrompt();
        if(page is Page.Library or Page.Releases||draft==null)return EmojiLibrary(context);
        var art=draft.Content.Art;
        if(art==null||!Editable(art,WorkKind.PixelEmoji))
            return G.Workspace("EmojiRecovery",G.Toolbar("DocumentBar",G.Heading("Heading","像素表情工坊")),
                EV("Recover","Dialog",new[]{-1,56},Label("Message","当前像素数据不完整，请从原文件恢复或新建空白画布。"),Button("ResetCanvas","新建空白画布")),
                G.Toolbar("Commands",Button("Close","关闭")));
        frame=Math.Clamp(frame,0,art.Frames.Count-1);
        var head=G.Toolbar("DocumentBar",Label("WorkTitle","像素表情工坊"),Label("Title",draft.Content.Name+(dirty?"    ·    未保存":"    ·    已保存")),
            Command("UndoArt","撤销",history.CanUndo),Command("RedoArt","重做",history.CanRedo),Command("Library","作品库"),
            Command("ReferenceMenu","参考图"),Command("Save","保存草稿",dirty),G.Primary("SaveFavorite","保存并收藏"),Command("Close","关闭"));
        var tools=new[]{("Pencil","铅笔",ArtTool.Brush),("Erase","橡皮",ArtTool.Eraser),("Flood","填充",ArtTool.Fill),("Picker","吸色",ArtTool.Pick),
            ("SelectPixels","选区",ArtTool.Select),("PanPixels","平移",ArtTool.Pan)};
        var left=tools.Select(item=>Tab(item.Item1,item.Item2,item.Item3==tool)).ToList();
        left.Add(Button("Transform","翻转"));left.Add(Tab("Grid","网格",artViewport.ShowGrid));
        var rgba=art.Frames[frame].Rgba;
        if(onion&&frame>0)rgba=Composite(rgba,art.Frames[frame-1].Rgba,32);
        if(reference!=null)
        {
            var layer=reference.Sample(art.Width,art.Height,scale,offsetX,offsetY);
            if(layer.IsSuccess)rgba=Composite(rgba,layer.Value,opacity);
        }
        var gesture=tool switch
        {
            ArtTool.Move or ArtTool.Translate=>PixelCanvasGesture.Move,ArtTool.Select=>PixelCanvasGesture.Rectangle,
            ArtTool.Pan=>PixelCanvasGesture.Pan,ArtTool.Fill or ArtTool.Pick=>PixelCanvasGesture.Point,_=>PixelCanvasGesture.Brush
        };
        var drawingSurface=new PixelCanvas(art.Width,art.Height,rgba,Ink,gesture,artViewport);
        if(region is {} bounds&&(bounds.right>=art.Width||bounds.bottom>=art.Height)){region=null;tool=ArtTool.Brush;}
        if(region is {} box)drawingSurface=drawingSurface.WithSelection(box.left,box.top,box.right,box.bottom);
        V canvas=new V("Paint",drawingSurface,accessibleName:"像素画布");
        var marks=new List<V>{G.Section("CanvasTitle",art.Width+" × "+art.Height+"    ·    "+(advanced?"高级制作":"基础制作"))};
        if(region!=null)
        {
            marks.Add(Tab("MovePixels","移动",tool==ArtTool.Translate&&!copyRegion));marks.Add(Tab("CopyPixels","复制",tool==ArtTool.Translate&&copyRegion));
            marks.Add(Button("Deselect","取消选区"));
        }
        marks.Add(Button("CenterArt","居中"));
        var stage=EV("PixelStage","Stage",new[]{48,-1,48},G.Toolbar("CanvasTools",marks.ToArray()),canvas,
            G.Toolbar("ViewportBar",Button("ImageSize","画布尺寸"),Label("Status",status),Button("Smaller","−"),
                Label("Zoom",artViewport.Zoom.ToString("0.##")+" 倍"),Button("Larger","＋")));
        var colorOptions=advanced?G.Toolbar("PaletteControls",G.Section("PaletteName","调色板"),Button("ColorOptions","自定义颜色")):
            G.Section("PaletteName","调色板    ·    "+palette.Length+" 色");
        var inspector=EV("ColorInspector","Sheet",new[]{40,-1,42,46,-1},
            G.Section("LiveTitle",gamePreview?"游戏气泡    ·    最多两秒":"实时预览"),
            EH("InGame","Line",new[]{-85,-96},EmojiImage("EmojiList",art,frame,emojiPlaying),EmojiImage("Balloon",art,frame,emojiPlaying,false,gamePreview&&emojiPlaying?2000:0)),
            EH("PreviewLabels","Line",new[]{-85,-96},Label("ListSize","列表  ·  85"),Label("BubbleSize","气泡  ·  96")),
            colorOptions,
            new V("Swatches",PixelCanvas.Swatches(8,4,palette,brush),accessibleName:"调色板"));
        var drawing=EH("Drawing","Line",new[]{-8,-68,-24},EV("Tools","Info",left.Select(_=>-1).ToArray(),left.ToArray()),stage,inspector);
        int total=art.Frames.Sum(x=>x.DurationMs);
        var playback=G.Toolbar("TimelineActions",G.Primary("Play",emojiPlaying?"停止":"播放"),Tab("PlayOnce","单次",art.PlayOnce),Tab("Loop","循环",!art.PlayOnce),
            G.CheckBox("Onion","洋葱皮",onion),Label("FrameId","编辑第 "+(frame+1)+" / "+art.Frames.Count+" 帧"),
            Button("SetDuration",art.Frames[frame].DurationMs+" 毫秒"),Label("Length","总计 "+(total/1000d).ToString("0.##")+" 秒"),
            total>2000?Button("Fit","适配两秒"):Label("Buffer",""),Tab("Bubble","游戏效果",gamePreview));
        int start=Math.Clamp(frame-3,0,Math.Max(0,art.Frames.Count-8));
        var tiles=new List<V>();
        for(int i=start;i<Math.Min(start+8,art.Frames.Count);i++)
        {
            var item=art.Frames[i];
            tiles.Add(EV("FrameTile/"+i,i==frame?"Picked":"Tile",new[]{-1,40},EmojiImage("FrameImage/"+i,art,i),
                Tab("Frame/"+i,(i+1)+"  ·  "+item.DurationMs+" ms",i==frame).WithReorder("AnimationFrames")));
        }
        while(tiles.Count<8)tiles.Add(Label("Gap/"+tiles.Count,""));
        var steps=new List<V>{Command("CopyFrame","复制",art.Frames.Count<FrameLimit),
            Command("BlankFrame","空白",art.Frames.Count<FrameLimit)};
        if(art.Frames.Count>1)steps.Add(Command("RemoveFrame","删除"));
        var controls=EV("FrameActions","Tight",new[]{-1,-1},
            Equal("Step",steps.ToArray()),
            Equal("Size",Button("Advanced",advanced?"切到基础":"切到高级"),
                Button("MoreEmoji","作品信息")));
        var timeline=EV("Timeline","Info",new[]{54,-1},playback,EH("TimelineBody","Line",new[]{-4,-1},Equal("Frames",tiles.ToArray()),controls));
        string hint=art.Frames.Count>=FrameLimit?(advanced?"最多 24 帧。":"基础最多 8 帧，切到高级可增至 24 帧。"):"";
        if(total>2000)hint+="游戏气泡仅显示前两秒。";
        var foot=new List<V>{Label("Help",hint.Length>0?hint:"拖动帧可调整顺序    ·    B 铅笔    E 橡皮    G 填充    I 吸色    空格平移")};
        if(art.Frames.Count>1)
        {
            foot.Add(Command("EarlierFrame","前移一帧",frame>0));
            foot.Add(Command("LaterFrame","后移一帧",frame+1<art.Frames.Count));
        }
        if(art.Frames.Count>8)
        {
            foot.Add(Button("PreviousFrame","上一帧",frame>0));
            foot.Add(Button("NextFrame","下一帧",frame+1<art.Frames.Count));
        }
        return G.Workspace("EmojiStudio",head,EV("Painter","Line",new[]{-68,-32},drawing,timeline),G.Toolbar("Footer",foot.ToArray()));
    }
    private V EmojiLibrary(ViewContext context)
    {
        bool releases=page==Page.Releases;
        var head=G.Toolbar("DocumentBar",G.Heading("Title","像素表情工坊"),Tab("Library","创作首页",!releases),Tab("Releases","案例与收藏",releases),Button("Close","关闭"));
        var shelf=new List<V>();
        var actions=new List<V>();
        int count;
        var favorites=workshop.ListFavoriteEmojis();
        favoriteList=favorites.IsSuccess?favorites.Value:Array.Empty<PublishedResourceRef>();
        if(releases)
        {
            var available=workshop.ListAvailable(WorkKind.PixelEmoji);
            browser=favoriteList.Union(available.IsSuccess?available.Value:Array.Empty<PublishedResourceRef>()).ToList();
            var matches=Enumerable.Range(0,favoritesOnly?favoriteList.Count:browser.Count);
            var indices=emojiQuery.Trim().Length==0?matches.ToArray():GuiDirectory.Filter(matches,emojiQuery,i=>{
                var read=workshop.ReadRelease(browser[i]);return read.IsSuccess?read.Value.Content.Name:"来源不可用";
            });
            count=indices.Length;emojiPage=Math.Clamp(emojiPage,0,Math.Max(0,(count-1)/6));
            actions.Add(G.Section("NativeList","游戏表情面板"));
            actions.Add(Label("Originals","职业表情在前，收藏依次追加。"));
            actions.Add(Label("Favorites","已收藏 "+favoriteList.Count+" / 64"));
            actions.Add(Label("Privacy","房间内仅持有相同版本的玩家可见。"));
            actions.Add(G.CheckBox("OnlyFavorite","只看已收藏",favoritesOnly));
            foreach(int i in indices.Skip(emojiPage*6).Take(6))
            {
                var id=browser[i];var key=ReleaseKey(id);var item=workshop.ReadRelease(id);var exists=item.IsSuccess;
                var art=exists?item.Value.Content.Art:null;
                var label=exists?item.Value.Content.Name:"来源不可用";
                bool liked=i<favoriteList.Count;
                var buttons=new List<V>{Button((liked?"Unfavorite/":"Favorite/")+key,liked?"移除收藏":"收藏",liked||exists)};
                if(liked)
                {
                    buttons.Add(Command("Left/"+i,"‹",i>0));buttons.Add(Command("Right/"+i,"›",i+1<favoriteList.Count));
                }
                if(exists&&item.Value.CanCopy&&workshop is IWorkshopExamples)buttons.Add(Command("CopyExample/"+key,"复制编辑"));
                if(exists&&!item.Value.ProviderExample&&workshop is IWorkshopExchangeApi)buttons.Add(Command("ExportRelease/"+key,"导出"));
                shelf.Add(EV("Release/"+i,"Info",new[]{45,-1,44,48},G.Section("Name/"+i,(liked?(i+1)+"    ":"")+label),
                    art!=null&&Editable(art,WorkKind.PixelEmoji)?EmojiImage("Still/"+i,art,0,true,true):Label("Missing/"+i,"请重新导入原件"),
                    Label("Edition/"+i,(exists&&item.Value.ProviderExample?id.Id.Provider+" · 案例 ":"版本 ")+id.Version),EH("Manage/"+i,"Line",buttons.Select(b=>b.Key.StartsWith("Unfavorite/",StringComparison.Ordinal)?148:b.Key.StartsWith("ExportRelease/",StringComparison.Ordinal)?96:-1).ToArray(),buttons.ToArray())));
            }
        }
        else
        {
            var reads=workshop.ListDrafts(WorkKind.PixelEmoji);
            var items=reads.IsSuccess?GuiDirectory.Filter(reads.Value.OrderByDescending(i=>i.SavedUtc),emojiQuery,i=>i.Name):Array.Empty<DraftSummary>();
            count=items.Length;emojiPage=Math.Clamp(emojiPage,0,Math.Max(0,(count-1)/6));
            if(!reads.IsSuccess)actions.Add(Label("ReadIssue",reads.Error.Message));
            else if(reads.Value.Count>0&&emojiQuery.Length==0)actions.Add(Button("ResumeEmoji","继续上次编辑"));
            actions.Add(Equal("Source",Tab("CreateEmoji","新建表情",!importingEmoji),Tab("ReceiveEmoji","导入文件",importingEmoji)));
            if(!importingEmoji)
            {
                actions.Add(Label("WorkName","作品名称"));
                actions.Add(new V("WorkId",ComponentKind.Input,newId,accessibleName:"表情名称"));
                actions.Add(G.Primary("New","创建 24 × 24 画布",true));
            }
            else
            {
                if(workshop is IEmojiLibrary)actions.Add(Button("ImportFrames","PNG 图片或序列"));
                DrawExchange(actions);
                if(workshop is not IEmojiLibrary and not IWorkshopExchangeApi)actions.Add(Label("Unavailable","此环境暂不支持文件导入。"));
            }
            var share=settings.GetEffectiveSetting("Core/Emoji.Share",context.Scope);
            sharing=share.IsSuccess?share.Value:null;
            if(sharing!=null)
            {
                actions.Add(G.Section("RoomHeading","联机显示"));
                actions.Add(G.Switch("ShareEmoji","在房间中同步表情",sharing.EffectiveJson=="true",sharing.CanWrite));
                if(sharing.PlayerJson!=null)actions.Add(Button("ResetEmojiShare","恢复默认同步",sharing.CanWrite));
            }
            foreach(var item in items.Skip(emojiPage*6).Take(6))
            {
                var opened=workshop.OpenDraft(WorkKind.PixelEmoji,item.LocalId);
                var art=opened.IsSuccess?opened.Value.Content.Art:null;
                bool valid=art!=null&&Editable(art,WorkKind.PixelEmoji);
                var previous=opened.IsSuccess?favoriteList.Where(f=>f.Id.Equals(opened.Value.Resource)).ToArray():Array.Empty<PublishedResourceRef>();
                string state=previous.Length==0?"草稿":previous.Any(r=>r.Version.Build==item.Revision)?"已收藏":"收藏待更新";
                string info=valid?art!.Width+" × "+art.Height+"    ·    "+art.Frames.Count+" 帧    ·    "+state:"请检查画布";
                string timing=valid?(art!.Frames.Sum(f=>f.DurationMs)/1000d).ToString("0.##")+" 秒    ·    "+(art.PlayOnce?"单次":"循环"):"";
                shelf.Add(EV("Item/"+item.LocalId,"Tile",new[]{-1,38,36,50},
                    valid?EmojiImage("Icon/"+item.LocalId,art!,0,true,true):Label("Blank/"+item.LocalId,"暂无画布"),
                    Label("Info/"+item.LocalId,info),Label("Timing/"+item.LocalId,timing),Button("Open/"+item.LocalId,item.Name.Length>0?item.Name:"未命名表情",opened.IsSuccess)));
            }
        }
        if(shelf.Count==0)shelf.Add(Label("Empty",emojiQuery.Trim().Length>0?"没有匹配的表情":releases?"尚无可用的表情":importingEmoji?"可从图片或作品文件开始。":"输入名称，绘制第一枚表情。"));
        while(shelf.Count<6)shelf.Add(Label("Empty/"+shelf.Count,""));
        var grid=EV("EmojiGrid","Sheet",new[]{56,-1,-1},
            EH("FindEmoji","Line",new[]{-1,-1},G.Section("Saved",(releases?"案例与收藏":"最近作品")+"    ·    "+count+" 枚"),G.Search("EmojiQuery",emojiQuery,"搜索表情名称",releases?2:1)),
            Equal("RowA",shelf.Take(3).ToArray()),Equal("RowB",shelf.Skip(3).ToArray()));
        var footer=new List<V>{Label("Status",status)};
        if(count>6)footer.AddRange(new[]{Button("PrevEmoji","上一页",emojiPage>0),
            Label("Page",(emojiPage+1)+" / "+((count+5)/6)),Button("NextEmoji","下一页",emojiPage*6+6<count)});
        return G.Workspace("EmojiLibrary",head,EH("Shelf","Line",new[]{-3,-1},grid,EV("CreatePanel","Info",new[]{-1},G.List("Creation",actions))),
            G.Toolbar("Commands",footer.ToArray()));
    }
}
