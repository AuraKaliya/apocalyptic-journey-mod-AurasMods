using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Resources;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Presentation.Media;

internal sealed class PortraitLayout
{
    public float ReferenceWidth { get; set; } = 1920;
    public float ReferenceHeight { get; set; } = 1080;
    public float OffsetX { get; set; }
    public float OffsetY { get; set; }
    public float Scale { get; set; } = 1;
    public bool CropToPage { get; set; }
    public PortraitArea? GazeArea { get; set; }

    internal static PortraitLayout Parse(string json)
    {
        var layout = JsonConvert.DeserializeObject<PortraitLayout>(json);
        if (layout == null || !(layout.ReferenceWidth > 0 && layout.ReferenceWidth <= 16384) ||
            !(layout.ReferenceHeight > 0 && layout.ReferenceHeight <= 16384) ||
            !(layout.Scale > 0 && layout.Scale <= 16) ||
            !(Math.Abs(layout.OffsetX) <= layout.ReferenceWidth && Math.Abs(layout.OffsetY) <= layout.ReferenceHeight) ||
            layout.GazeArea is {} area && !(area.X >= 0 && area.Y >= 0 && area.Width > 0 && area.Height > 0 &&
                area.X + area.Width <= 16384 && area.Y + area.Height <= 16384))
            throw new InvalidDataException("备战立绘布局尺寸、偏移或缩放无效。");
        return layout;
    }
}

internal sealed class PortraitArea
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
}

// The static UV crop, orthographic camera and pointer mapping use one frame in source pixels.
internal readonly struct PortraitFrame
{
    internal readonly int CanvasWidth, CanvasHeight, Width, Height;
    internal readonly float Left, Bottom, OffsetX, OffsetY;
    private readonly float gazeLeft, gazeBottom, gazeWidth, gazeHeight;

    internal PortraitFrame(PortraitLayout layout, int width, int height)
    {
        CanvasWidth = Width = width;
        CanvasHeight = Height = height;
        OffsetX = layout.OffsetX;
        OffsetY = layout.OffsetY;
        Left = Bottom = 0;
        int cropWidth = (int)Math.Round(layout.ReferenceWidth / layout.Scale);
        int cropHeight = (int)Math.Round(layout.ReferenceHeight / layout.Scale);
        if (layout.CropToPage && cropWidth > 0 && cropHeight > 0 &&
            cropWidth + 2 * Math.Abs(OffsetX) / layout.Scale <= width &&
            cropHeight + 2 * Math.Abs(OffsetY) / layout.Scale <= height)
        {
            Width = cropWidth;
            Height = cropHeight;
            Left = (width - Width) * .5f - OffsetX / layout.Scale;
            Bottom = (height - Height) * .5f - OffsetY / layout.Scale;
            OffsetX = OffsetY = 0;
        }
        var area = layout.GazeArea;
        gazeLeft = area?.X ?? 0;
        gazeWidth = area?.Width ?? width;
        gazeHeight = area?.Height ?? height;
        gazeBottom = height - (area?.Y ?? 0) - gazeHeight;
    }

    internal (bool Inside, float X, float Y) Gaze(float u, float v, float eyeX, float eyeY)
    {
        float x = Left + u * Width - gazeLeft;
        float y = Bottom + v * Height - gazeBottom;
        return (x >= 0 && x <= gazeWidth && y >= 0 && y <= gazeHeight,
            (u - eyeX) * Width / gazeWidth, (v - eyeY) * Height / gazeHeight);
    }
}

internal sealed partial class MediaService
{
    internal sealed class PortraitFiles
    {
        private readonly Dictionary<string, Func<byte[]>> files = new(StringComparer.Ordinal);
        private readonly Exception? unavailable;
        internal readonly PortraitLayout Layout;
        internal readonly byte[] Poster;
        internal readonly MediaResourcePool Resources;
        internal readonly Dictionary<string,string> Digests = new(StringComparer.Ordinal);
        internal bool Animated { get; }
        internal const string ModelPath = "Portrait/Model.model3.json";

        internal PortraitFiles(ResourceCatalog catalog, MediaResourcePool resources, CareerPortraitDefinition spec, Action<Exception> warn,
            Aura.Core.Api.Content.ResourceUse posterUse=Aura.Core.Api.Content.ResourceUse.CareerPortrait)
        {
            Resources=resources;
            var source = SourceFor(catalog, spec,posterUse);
            if (source == PortraitSource.Missing) throw new InvalidDataException("此职业的备战海报不可用。");
            Layout = new PortraitLayout();
            if (spec.Layout is {} layout)
            {
                try { Layout = PortraitLayout.Parse(AtomicFileStore.ReadUtf8(catalog.CapturePresentation(layout).Read())); }
                catch (Exception e) { warn(e); }
            }
            Poster = catalog.CapturePresentation(spec.Poster).Read();
            if (source == PortraitSource.Poster) return;
            Animated = true;
            try { CaptureModel(catalog, spec); }
            catch (Exception error) { unavailable = error; }
        }

        private void CaptureModel(ResourceCatalog catalog, CareerPortraitDefinition spec)
        {
            var root = catalog.CapturePresentation(spec.Model);
            files.Add(ModelPath, root.Read);
            string path = root.Item.Descriptor.PackagePath;
            string prefix = path.Substring(0, path.LastIndexOf('/') + 1);
            foreach (var reference in root.Item.Descriptor.Dependencies)
            {
                var file = catalog.CapturePresentation(reference, dependency: true);
                var name = file.Item.Descriptor.PackagePath;
                if (!reference.Id.Provider.Equals(spec.Model.Id.Provider) || !name.StartsWith(prefix, StringComparison.Ordinal)
                    || name.Contains("..") || name.Contains('\\') || file.Item.Descriptor.Dependencies.Count != 0)
                    throw new InvalidDataException("立绘依赖应在模型目录内并直接登记。");
                string key="Portrait/" + name.Substring(prefix.Length);
                files.Add(key, file.Read);
                Digests.Add(key,reference.Sha256);
            }
        }

        internal Task<Dictionary<string, byte[]>> ReadModel(CancellationToken cancel)
        {
            if (!Animated) return Task.FromException<Dictionary<string,byte[]>>(new InvalidDataException("当前仅有静态海报。"));
            if (unavailable != null) return Task.FromException<Dictionary<string, byte[]>>(unavailable);
            // Do not open paths supplied by a model. Resolve only captured, pinned sidecars.
            return Aura.Core.Hosting.FrameWork.Read(token =>
            {
                var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (var file in files)
                {
                    token.ThrowIfCancellationRequested();
                    result.Add(file.Key, file.Value());
                }
                return result;
            }, cancel);
        }
    }

    internal PortraitFiles LoadPortrait(CareerPortraitDefinition spec, Action<Exception> warn)
        => new PortraitFiles(content.ResourceStore, Resources, spec, warn);
}
