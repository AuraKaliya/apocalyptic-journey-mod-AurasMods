using System;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation
{
    public enum ViewSurface { Menu, Settings, BattleHud, Codex, Overlay, Lobby, BattleRewards, RewardChoice, Shop, Vault, Rest, Map, MapTopBar, SettingsPage, SettingsDetail, FloatingDetail }
    public enum ComponentKind { Column, Row, Text, Button, Input, Progress, Image, Scroll, Audio, Hidden, PixelCanvas, Slider, Bitmap, Diagram, Prefab, SettingsColumns, Search, ConfirmedInput, SplitColumns, NativePortrait, CardPreview }

    /// <summary>Unity-style normalized anchors and pixel offsets in the requested native or custom container.</summary>
    public readonly struct ViewRect
    {
        public float Left { get; }
        public float Bottom { get; }
        public float Right { get; }
        public float Top { get; }
        public float OffsetLeft { get; }
        public float OffsetBottom { get; }
        public float OffsetRight { get; }
        public float OffsetTop { get; }
        public ViewRect(float left,float bottom,float right,float top,float offsetLeft=0,float offsetBottom=0,float offsetRight=0,float offsetTop=0)
        {
            Left=left; Bottom=bottom; Right=right; Top=top;
            OffsetLeft=offsetLeft; OffsetBottom=offsetBottom; OffsetRight=offsetRight; OffsetTop=offsetTop;
        }
        public static ViewRect Fill => new ViewRect(0,0,1,1);
    }

    public sealed class MountSpec
    {
        public ViewSurface Surface { get; }
        public string Container { get; }
        public ViewRect Rect { get; }
        public MountSpec(ViewSurface surface, ViewRect rect,string container="")
        { Surface=surface; Rect=rect; Container=container; }
    }

    public sealed class ViewTheme
    {
        public string Foreground { get; }
        public string Background { get; }
        public string Accent { get; }
        public int FontSize { get; }
        public ViewTheme(string foreground="#FBF7EF",string background="#242129",string accent="#715A46",int fontSize=23)
        { Foreground=foreground; Background=background; Accent=accent; FontSize=fontSize; }
    }

    public readonly struct ViewId
    {
        public ProviderId Provider { get; }
        public string LocalId { get; }
        public ViewId(ProviderId provider,string localId) { Provider=provider; LocalId=localId; }
    }

    public sealed class ViewDefinition
    {
        public string Id { get; }
        public string Version { get; }
        public ScopeKind Lifetime { get; }
        public MountSpec Mount { get; }
        public ViewTheme Theme { get; }
        public ViewId? Replaces { get; }
        public int Priority { get; }
        public GuiTheme? Style { get; }
        public GuiWindowKind WindowKind { get; }
        public string? BackKey { get; }
        public ViewDefinition(string id,string version,ScopeKind lifetime,MountSpec mount,GuiTheme style,GuiWindowKind window,string? backKey=null)
            : this(id,version,lifetime,mount,style.Palette,capturesInput:window is GuiWindowKind.Modal or GuiWindowKind.Page or GuiWindowKind.Inspector or GuiWindowKind.MapWindow)
        { Style=style;WindowKind=window;BackKey=backKey; }
        public bool CapturesInput { get; }
        public ViewDefinition(string id,string version,ScopeKind lifetime,MountSpec mount,ViewTheme? theme=null,ViewId? replaces=null,int priority=0,bool capturesInput=false)
        { Id=id; Version=version; Lifetime=lifetime; Mount=mount; Theme=theme??new ViewTheme(); Replaces=replaces; Priority=priority; CapturesInput=capturesInput;WindowKind=capturesInput?GuiWindowKind.Modal:GuiWindowKind.Native; }
    }

    /// <summary>Stable keys identify controls through a redraw. A button dispatches its own key with its binding generation.</summary>
    public sealed class ViewComponent
    {
        public PanelSheet? Panel {get;private set;}
        public IReadOnlyDictionary<string,CharacterAppearance>? PanelPortraits {get;private set;}
        internal IReadOnlyDictionary<string,SelectionArtwork>? PanelArtwork {get;private set;}
        public ViewComponent WithPanelArtwork(IReadOnlyDictionary<string,SelectionArtwork> artwork)
        {
            if(Panel==null)throw new InvalidOperationException("Expected a panel.");
            PanelArtwork=new System.Collections.ObjectModel.ReadOnlyDictionary<string,SelectionArtwork>(
                artwork.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal));
            return this;
        }
        internal Records.PlaybackSession? PanelPlayback {get;private set;}
        internal string PlaybackSlot {get;private set;}="";
        /// <summary>Display the caller's local replay inside a non-interactive panel slot. The host owns the rendering target.</summary>
        public ViewComponent WithPlayback(string path,Records.PlaybackSession session)
        {
            if(Panel==null||string.IsNullOrWhiteSpace(path)||path.Contains("..")||path.StartsWith("/",StringComparison.Ordinal))
                throw new ArgumentException("Expected a panel slot.",nameof(path));
            PanelPlayback=session??throw new ArgumentNullException(nameof(session));
            PlaybackSlot=path;
            return this;
        }
        internal Action? PanelDismissed {get;private set;}
        internal Action? PanelUnavailable {get;set;}
        internal bool ReplacesMapTitle {get;set;}
        public static ViewComponent PanelWindow(PanelSheet sheet,IReadOnlyDictionary<string,CharacterAppearance> portraits,Action? dismissed=null)
        {
            var poses=portraits.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
            if(poses.Values.Any(p=>p==null||p.Motion is not (AppearanceMotion.Still or AppearanceMotion.Frames)||
                (p.Use==Content.ResourceUse.FamiliarPortrait
                    ? p.Motion!=AppearanceMotion.Still
                    : p.Published!=null||p.Use is not (Content.ResourceUse.SpiritAvatar or Content.ResourceUse.SpiritPortrait or
                        Content.ResourceUse.Avatar or Content.ResourceUse.CareerPortrait or Content.ResourceUse.DialoguePortrait)))||
                sheet.Parts.Any(p=>p.Type==PanelSheet.Kind.Portrait&&!poses.ContainsKey(p.Key)))
                throw new ArgumentException("Unsupported panel portrait source or motion.",nameof(portraits));
            sheet.Seal();
            var buttons=sheet.Parts.Where(p=>p.Type is PanelSheet.Kind.Button or PanelSheet.Kind.Alternate or PanelSheet.Kind.Preview or PanelSheet.Kind.Shortcut or PanelSheet.Kind.Slider or PanelSheet.Kind.Field)
                .Select(p=>{
                    var kind=p.Type switch{PanelSheet.Kind.Slider=>ComponentKind.Slider,PanelSheet.Kind.Field=>ComponentKind.Input,_=>ComponentKind.Button};
                    var control=new ViewComponent(p.Key,kind,p.Value,enabled:p.Enabled);
                    return p.Type==PanelSheet.Kind.Button&&p.ReturnPath.Length!=0?control.WithReorder(p.ReturnPath):control;
                });
            return new ViewComponent("PanelWindow",ComponentKind.Column,children:buttons)
                {Panel=sheet,PanelPortraits=new System.Collections.ObjectModel.ReadOnlyDictionary<string,CharacterAppearance>(poses),
                    PanelDismissed=dismissed};
        }
        public ConversationSheet? Conversation {get;private set;}
        public static ViewComponent ConversationWindow(ConversationSheet sheet)
        {
            var controls=new List<ViewComponent>{new("Consult",ComponentKind.Button,sheet.Open?"收起":"展开")};
            if(sheet.Open)
            {
                if(sheet.Editable)
                {
                    controls.Add(new("Draft",ComponentKind.Input,sheet.Draft));
                    controls.Add(new("Send",ComponentKind.Input,sheet.Submit));
                }
                controls.AddRange(sheet.Lines.Concat(sheet.Actions).Where(i=>i.Key.Length!=0)
                    .Select(i=>new ViewComponent(i.Key,ComponentKind.Button,i.Text)));
                controls.AddRange(sheet.Lines.Where(i=>i.ObjectKey.Length!=0).Select(i=>new ViewComponent(i.ObjectKey,ComponentKind.Button,i.ObjectName)));
            }
            return new ViewComponent("Conversation",ComponentKind.Column,children:controls){Conversation=sheet};
        }
        public SceneSheet? Scene {get;private set;}
        public static ViewComponent SceneWindow(SceneSheet sheet)
        {
            sheet.Seal();
            return new ViewComponent("SceneWindow",ComponentKind.Column,children:sheet.Parts.Where(p=>p.Key.Length!=0)
                .Select(p=>new ViewComponent(p.Key,ComponentKind.Button,p.Text,enabled:p.Enabled))){Scene=sheet};
        }
        public InventoryCell? Placement { get; private set; }
        /// <summary>Speculative artwork for the adjacent page. The host limits and revalidates every load.</summary>
        public IReadOnlyList<SelectionArtwork> AdjacentArtwork {get;private set;}=Array.Empty<SelectionArtwork>();
        public ViewComponent WithAdjacentArtwork(IEnumerable<SelectionArtwork> artwork)
        {
            if(Kind!=ComponentKind.Column||Resource!="gui.inventory")throw new InvalidOperationException("Collection sheet required.");
            var hints=artwork?.ToArray()??throw new ArgumentNullException(nameof(artwork));
            if(hints.Any(a=>a==null||a.Kind!=Content.ContentKind.Card))
                throw new ArgumentException("Adjacent artwork requires card definitions.");
            var copy=(ViewComponent)MemberwiseClone();
            copy.AdjacentArtwork=Array.AsReadOnly(hints);
            return copy;
        }
        public ViewComponent OnSheet(InventoryCell placement)
        {
            if(placement==null||placement.Key!=Key||placement.W<1||placement.H<1||Children.Count!=0&&!(Resource=="detail.select"&&placement.Kind=="Column"&&placement.DragGroup==""&&!placement.AllowInspect))
                throw new ArgumentException("Invalid collection cell.");
            var copy=(ViewComponent)MemberwiseClone();
            copy.Placement=placement;
            return copy;
        }
        /// <summary>Optional read-only detail. The anchor keeps its normal action and focus.</summary>
        public HoverTable? Hover { get; private set; }
        /// <summary>Returns a new declaration. Refresh with the same key to replace the table under a stationary pointer.</summary>
        public ViewComponent WithHoverTable(HoverTable table)
        {
            if(Kind is not (ComponentKind.Button or ComponentKind.Text or ComponentKind.Image)||PickupDeadline.HasValue)
                throw new InvalidOperationException("Use an ordinary button, text or image as the hover anchor.");
            var copy=(ViewComponent)MemberwiseClone();
            copy.Hover=table??throw new ArgumentNullException(nameof(table));
            return copy;
        }

        /// <summary>Absolute display deadline. The gameplay authority always validates the claim independently.</summary>
        public long? PickupDeadline { get; private set; }
        public static ViewComponent TimedPickup(string key,string resource,long dueUnixMilliseconds,string label)
        {
            if(dueUnixMilliseconds<=0||string.IsNullOrWhiteSpace(label))throw new ArgumentException("Invalid pickup.");
            return new ViewComponent(key,ComponentKind.Button,label,resource:resource){PickupDeadline=dueUnixMilliseconds};
        }
        internal bool StyledAction { get; private set; }
        internal enum Slot { Default, Close, Decrease, Increase, Unlimited, Back }
        internal Slot ControlSlot {get; private set;}
        internal ViewComponent InSlot(Slot slot)
        {
            var copy=(ViewComponent)MemberwiseClone();
            copy.ControlSlot=slot;
            return copy;
        }
        public GuiActionRole ActionRole { get; private set; }
        public GuiControlSize ControlSize { get; private set; }
        public bool Selected { get; private set; }
        public bool Waiting { get; private set; }
        /// <summary>A new presentation of this action. A waiting control never acquires a second submit right.</summary>
        public ViewComponent WithAction(GuiActionRole role,bool selected=false,bool waiting=false,
            GuiControlSize size=GuiControlSize.Standard)
        {
            if(Kind!=ComponentKind.Button || PickupDeadline.HasValue ||
                !Enum.IsDefined(typeof(GuiActionRole),role) || !Enum.IsDefined(typeof(GuiControlSize),size))
                throw new ArgumentException("An ordinary action and a defined style are required.");
            var copy=(ViewComponent)MemberwiseClone();
            copy.StyledAction=true;copy.ActionRole=role;copy.Selected=selected;copy.Waiting=waiting;copy.ControlSize=size;
            return copy;
        }
        public string? ReorderGroup {get;private set;}
        public ViewComponent WithReorder(string group)
        {
            if(Kind!=ComponentKind.Button||Placement!=null||PickupDeadline.HasValue||string.IsNullOrWhiteSpace(group))
                throw new ArgumentException("An ordinary button and its list identifier are required.");
            var copy=(ViewComponent)MemberwiseClone();copy.ReorderGroup=group;return copy;
        }
        public SelectionArtwork? Artwork {get;private set;}
        public ViewComponent WithArtwork(SelectionArtwork artwork)
        {
            if((Kind!=ComponentKind.Button&&!(Kind==ComponentKind.Text&&Placement!=null))||PickupDeadline.HasValue)throw new ArgumentException("An ordinary selection is required.");
            var copy=(ViewComponent)MemberwiseClone();
            copy.Artwork=artwork??throw new ArgumentNullException(nameof(artwork));return copy;
        }
        public GuiTemplate? Template { get; }
        public IReadOnlyList<string> Values { get; }=Array.Empty<string>();
        internal ViewComponent(string key,GuiTemplate template,string fallback,string[] values)
            : this(key,ComponentKind.Prefab,fallback,enabled:false)
        { Template=template;Values=Array.AsReadOnly(values.ToArray()); }
        public string Key { get; }
        public ComponentKind Kind { get; }
        public string Text { get; }
        public string AccessibleName { get; }
        /// <summary>Only a root page can request a detail surface. Its owner still supplies the action keys.</summary>
        public GuiDetailLayout? DetailLayout { get; internal set; }
        public string? DetailBackKey { get; internal set; }
        public string? DetailBackText { get; internal set; }
        public int GridColumns { get; internal set; }
        public int GridMinimum { get; internal set; }
        public CharacterAppearance? Appearance { get; private set; }
        /// <summary>A still native pose. The host loads the preferred or fallback frame at its normal work budget.</summary>
        public static ViewComponent NativePortrait(string key,CharacterAppearance request,string fallback,string accessibleName)
        {
            if(request==null || request.Motion!=AppearanceMotion.Still || request.Published!=null ||
                request.Use is not (Content.ResourceUse.SpiritPortrait or Content.ResourceUse.SpiritAvatar))
                throw new ArgumentException("A native pose requires a static spirit appearance.",nameof(request));
            return new ViewComponent(key,ComponentKind.NativePortrait,fallback,accessibleName:accessibleName){Appearance=request};
        }
        internal Action<bool>? PreviewEnded { get; private set; }
        internal long PreviewSession { get; private set; }
        /// <summary>One local audition. End/failure is a read-only notification. A retired view gets no callback.</summary>
        public static ViewComponent AudioPreview(string key,string resource,string accessibleName,long session,Action<bool> ended)=>
            new ViewComponent(key,ComponentKind.Audio,resource:resource,accessibleName:accessibleName)
                {PreviewSession=session,PreviewEnded=ended??throw new ArgumentNullException(nameof(ended))};
        public bool Enabled { get; }
        public double Fraction { get; }
        public string Resource { get; }
        public IReadOnlyList<ViewComponent> Children { get; }
        public PixelCanvas? Pixels { get; }
        public ViewSequence? Sequence {get;}
        public ViewComponent(string key,ViewSequence sequence,string title):this(key,sequence.Frames[0],title){Sequence=sequence;}
        public ViewBitmap? Bitmap { get; }
        public VisualPose? Pose {get;}
        public ViewComponent(string key,VisualPose pose,string caption)
            :this(key,ComponentKind.Image,caption,resource:pose.Option,accessibleName:caption){Pose=pose;}
        public CardProof? Card { get; }
        public ViewComponent(string key,CardProof card)
            : this(key,ComponentKind.CardPreview,card.Name,enabled:false) => Card = card;
        public ViewDiagram? Diagram { get; }
        public ViewComponent(string key,ComponentKind kind,string text="",IEnumerable<ViewComponent>? children=null,
            bool enabled=true,double fraction=0,string resource="",string? accessibleName=null)
        {
            Key=key; Kind=kind; Text=text; Enabled=enabled; Fraction=fraction; Resource=resource;
            AccessibleName=accessibleName??text;
            Children=Array.AsReadOnly((children??Array.Empty<ViewComponent>()).ToArray());
        }
        public ViewComponent(string key, PixelCanvas pixels, bool enabled = true, string? accessibleName = null)
            : this(key, ComponentKind.PixelCanvas, enabled: enabled, accessibleName: accessibleName) => Pixels = pixels;
        public ViewComponent(string key, ViewDiagram diagram, bool enabled = true, string? accessibleName = null)
            : this(key, ComponentKind.Diagram, enabled: enabled, accessibleName: accessibleName) => Diagram = diagram;
        public ViewComponent(string key, ViewBitmap bitmap, string? accessibleName = null)
            : this(key, ComponentKind.Bitmap, enabled: false, accessibleName: accessibleName) => Bitmap = bitmap;
    }

    public enum PixelCanvasGesture { Brush, Point, Move, Pan, Palette, Rectangle }

    /// <summary>Visible square in a source scaled to cover a square destination. Coordinates use a top-left origin.</summary>
    public sealed class PixelCrop
    {
        public double Left { get; }
        public double Top { get; }
        public double Width { get; }
        public double Height { get; }
        public int Size { get; }
        public PixelCrop(int width,int height,int size,int zoomPercent,int offsetX,int offsetY)
        {
            if(width<=0 || height<=0 || size<=0 || zoomPercent<100)throw new ArgumentOutOfRangeException();
            Size=size;
            double scale=(double)size/Math.Min(width,height)*zoomPercent/100;
            Width=Math.Min(1,size/(width*scale));Height=Math.Min(1,size/(height*scale));
            Left=Math.Clamp((1-Width)/2-offsetX/(width*scale),0,1-Width);
            Top=Math.Clamp((1-Height)/2-offsetY/(height*scale),0,1-Height);
        }
    }

    /// <summary>
    /// A visual camera owned by one editor. Reuse it across redraws, never across authors.
    /// Pan is measured in fitted image widths/heights from the center, positive to the right and up.
    /// Changes to the camera do not edit pixels or create undo steps.
    /// </summary>
    public sealed class PixelCanvasViewport
    {
        public bool ShowGrid { get; set; } = true;
        public double Zoom { get; private set; } = 1;
        public double PanX { get; private set; }
        public double PanY { get; private set; }

        public void Reset() => Restore(1,0,0);
        public void Restore(double zoom,double panX,double panY)
        {
            Zoom = double.IsFinite(zoom) ? Math.Clamp(zoom,.5,8) : 1;
            // Always leave part of the image within reach, even in a narrow, resized viewport.
            double extent = Zoom*.5;
            PanX = double.IsFinite(panX) ? Math.Clamp(panX,-extent,extent) : 0;
            PanY = double.IsFinite(panY) ? Math.Clamp(panY,-extent,extent) : 0;
        }
        public void ZoomBy(int steps) => ZoomAt(steps,0,0);
        internal void ZoomAt(double steps,double x,double y)
        {
            if (!double.IsFinite(steps)) return;
            double zoom = Math.Clamp(Zoom*Math.Pow(1.2,steps),.5,8);
            double ratio = zoom/Zoom;
            Restore(zoom,x-(x-PanX)*ratio,y-(y-PanY)*ratio);
        }
    }

    /// <summary>Top-left row-major RGBA. A completed brush stroke sends comma-separated pixel indices, Point sends the first touched index, and Move sends a signed column,row delta.</summary>
    public sealed class PixelCanvas
    {
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<byte> Rgba { get; }
        public uint BrushRgba { get; }
        public PixelCanvasGesture Gesture { get; }
        /// <summary>Opt in to the checkerboard, grid and navigable drawing surface.</summary>
        public PixelCanvasViewport? Viewport { get; }
        public PixelCrop? Crop { get; }
        public IReadOnlyList<int>? Selection {get;private set;}
        public PixelCanvas WithSelection(int left,int top,int right,int bottom)
        {
            if(left<0||top<0||right>=Width||bottom>=Height||left>right||top>bottom)
                throw new ArgumentException("The selection must fit the canvas.");
            var copy=(PixelCanvas)MemberwiseClone();
            copy.Selection=Array.AsReadOnly(new[]{left,top,right,bottom});return copy;
        }
        public int SwatchCount { get; private set; }
        public static PixelCanvas Swatches(int columns,int rows,IReadOnlyList<uint> colors,uint selected)
        {
            if(columns is <1 or >32||rows is <1 or >32||colors.Count>columns*rows)throw new ArgumentOutOfRangeException();
            var rgba=new byte[columns*rows*4];
            for(int i=0;i<colors.Count;i++)
                for(int n=0;n<4;n++)rgba[4*i+n]=(byte)(colors[i]>>(24-8*n));
            return new PixelCanvas(columns,rows,rgba,selected,PixelCanvasGesture.Palette){SwatchCount=colors.Count};
        }
        public PixelCanvas(int width, int height, byte[] rgba, uint brushRgba)
            : this(width, height, rgba, brushRgba, PixelCanvasGesture.Brush) { }
        public PixelCanvas(int width, int height, byte[] rgba, uint brushRgba, PixelCanvasGesture gesture)
            : this(width, height, rgba, brushRgba, gesture, null) { }
        public PixelCanvas(int width, int height, byte[] rgba, uint brushRgba, PixelCanvasGesture gesture, PixelCanvasViewport? viewport)
            : this(width,height,rgba,brushRgba,gesture,viewport,null) { }
        public PixelCanvas(int width, int height, byte[] rgba, uint brushRgba, PixelCanvasGesture gesture, PixelCanvasViewport? viewport, PixelCrop? crop)
        {
            Gesture = gesture;
            Viewport = viewport;
            Crop=crop;
            SwatchCount=width*height;
            if (width < 1 || width > 256 || height < 1 || height > 256 || rgba == null || rgba.Length != width * height * 4)
                throw new ArgumentException("A 1–256 pixel RGBA canvas is required.");
            Width = width; Height = height; Rgba = Array.AsReadOnly((byte[])rgba.Clone()); BrushRgba = brushRgba;
        }
    }

    public sealed class ViewContext
    {
        public ScopeRef Scope { get; }
        public ViewId View { get; }
        public long Generation { get; }
        /// <summary>Language snapshot for this binding. Display text is never used as an object key.</summary>
        public string Language { get; }
        private readonly int objects,resources;
        public bool CompactCards { get; }
        /// <summary>Full rows in the current overlay. Call again when rendering a new binding.</summary>
        public int DetailPageSize(GuiDetailLayout layout)=>layout switch
        {
            GuiDetailLayout.Objects=>objects,
            GuiDetailLayout.Resources=>resources,
            _=>throw new ArgumentOutOfRangeException(nameof(layout))
        };
        internal ViewContext(ScopeRef scope,ViewId view,long generation,string language="zh-CN",int objectCount=3,int resourceCount=12,bool compactCards=false)
        { Scope=scope; View=view; Generation=generation; Language=language; objects=objectCount; resources=resourceCount; CompactCards=compactCards; }
    }
    public sealed class ViewRegistration
    {
        public ViewId Id { get; }
        public Revision Revision { get; }
        internal ViewRegistration(ViewId id,long revision) { Id=id; Revision=new Revision(revision); }
    }

    public readonly struct ViewAction
    {
        public string Key { get; }
        public string? Value { get; }
        public DiagramGesture? Diagram { get; }
        internal ViewAction(string key,string? value = null) { Key=key; Value=value; Diagram=null; }
        internal ViewAction(string key,DiagramGesture gesture) { Key=key; Value=null; Diagram=gesture; }
    }

    public interface IViewApi
    {
        Result<ViewRegistration> RegisterView(ViewDefinition definition,Func<ViewContext,ViewComponent> render,
            Func<ViewContext,ViewAction,Result<Unit>>? activate=null);
        Result<ViewRegistration> UpdateView(ViewRegistration handle,ViewDefinition definition,Func<ViewContext,ViewComponent> render,
            Func<ViewContext,ViewAction,Result<Unit>>? activate=null);
        Result<Unit> Refresh(ViewRegistration handle);
        Result<Unit> Unregister(ViewRegistration handle);
    }
}
