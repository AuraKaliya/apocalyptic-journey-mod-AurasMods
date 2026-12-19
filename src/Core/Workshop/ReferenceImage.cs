using System;
using System.IO;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using UnityEngine;

namespace Aura.Core.Workshop
{
    internal sealed class ReferenceImage : IWorkshopCropSource
    {
        private readonly SessionAccess access;
        private readonly OwnerRef player;
        private Texture2D? texture;
        private WorkshopRaster? raster;
        private readonly IDisposable authorLease;
        private readonly SynchronizationContext dispatch;

        private ReferenceImage(WorkshopService owner, SessionAccess access, Texture2D texture)
        {
            this.access = access; dispatch = SynchronizationContext.Current!; player = access.LocalPlayer; this.texture = texture;
            authorLease = owner.WatchAuthor(Dispose);
            access.OnClose(Dispose);
        }

        internal static Result<IWorkshopReferenceImage> Load(WorkshopService owner, SessionAccess access, WorkKind kind, string path)
        {
            using var input = File.OpenRead(path);
            int limit = kind == WorkKind.Card ? 8 : 32;
            int dimension = kind == WorkKind.Card ? WorkshopRaster.SourceLimit : 8192;
            if (input.Length < 24 || input.Length > limit * 1024 * 1024)
                return Result<IWorkshopReferenceImage>.Failure(CoreErrorCode.InvalidInput, $"请选择不超过 {limit} MB 的 PNG 或 JPEG。");
            using var reader = new BinaryReader(input);
            var data = reader.ReadBytes((int)input.Length);
            var (width, height) = Dimensions(data);
            if (width <= 0 || height <= 0 || width > dimension || height > dimension)
                return Result<IWorkshopReferenceImage>.Failure(CoreErrorCode.InvalidInput, $"参考图损坏或尺寸超过 {dimension} 像素。");
            var loaded = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                if (!ImageConversion.LoadImage(loaded, data) || loaded.width != width || loaded.height != height)
                    return Result<IWorkshopReferenceImage>.Failure(CoreErrorCode.InvalidInput, "参考图无法解码。");
                loaded.wrapMode = TextureWrapMode.Clamp;
                var image = new ReferenceImage(owner, access, loaded);
                loaded = null!;
                return Result<IWorkshopReferenceImage>.Success(image);
            }
            catch (UnityException)
            {
                return Result<IWorkshopReferenceImage>.Failure(CoreErrorCode.InvalidInput, "参考图无法解码。");
            }
            finally { if (loaded != null) UnityEngine.Object.Destroy(loaded); }
        }

        // Read dimensions before asking Unity to allocate the decoded image.
        internal static (int Width, int Height) Dimensions(byte[] data)
        {
            int Word(int i) => data[i] << 8 | data[i + 1];
            int Integer(int i) => Word(i) << 16 | Word(i + 2);
            if (data.Length < 24) return (0, 0);
            if (Integer(0) == unchecked((int)0x89504E47) && Integer(4) == 0x0D0A1A0A &&
                Integer(8) == 13 && Integer(12) == 0x49484452) return (Integer(16), Integer(20));
            if (Word(0) != 0xFFD8) return (0, 0);
            int pos = 2;
            while (pos < data.Length && data[pos] == 0xFF)
            {
                while (pos < data.Length && data[pos] == 0xFF) pos++;
                if (pos >= data.Length) break;
                int marker = data[pos++];
                if (marker == 1 || marker >= 0xD0 && marker <= 0xD7) continue;
                if (marker == 0xDA || marker == 0xD9 || pos + 2 > data.Length) break;
                int length = Word(pos);
                if (length < 2 || length > data.Length - pos) break;
                if (marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC)
                    return length >= 8 ? (Word(pos + 5), Word(pos + 3)) : (0, 0);
                pos += length;
            }
            return (0, 0);
        }

        public int SourceWidth=>texture!=null?texture.width:0;
        public int SourceHeight=>texture!=null?texture.height:0;
        public Result<byte[]> Preview(int width,int height)
        {
            var permission=access.CheckRead(access.Runtime);
            if(!permission.IsSuccess)return Result<byte[]>.Failure(permission.Error);
            var source=texture;
            if(source==null || !access.HasLocalPlayer || !player.Equals(access.LocalPlayer))
                return Result<byte[]>.Failure(CoreErrorCode.ScopeClosed,"参考图所属的编辑会话已结束。");
            if (width is <1 or >256 || height is <1 or >256)
                return Result<byte[]>.Failure(CoreErrorCode.InvalidInput,"原图预览尺寸超出范围。");
            try
            {
                raster??=WorkshopSprite.ReadableCopy(source);
                return Result<byte[]>.Success(raster.Preview(width,height));
            }
            catch(Exception ex) when(ex is UnityException or InvalidOperationException or ArgumentException)
            {
                return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable,"无法读取参考图，请重新选择。");
            }
        }

        public Result<PixelArt> ConvertArt(int size, ArtworkFit fit, int zoomPercent, int offsetX, int offsetY)
        {
            var permission = access.CheckRead(access.Runtime);
            if (!permission.IsSuccess) return Result<PixelArt>.Failure(permission.Error);
            var source = texture;
            if (source == null || !access.HasLocalPlayer || !player.Equals(access.LocalPlayer))
                return Result<PixelArt>.Failure(CoreErrorCode.ScopeClosed, "参考图所属的编辑会话已结束。");
            if (size is not (64 or 128) || !Enum.IsDefined(typeof(ArtworkFit), fit) || zoomPercent is < 100 or > 800)
                return Result<PixelArt>.Failure(CoreErrorCode.InvalidInput, "卡面尺寸、布局或缩放超出范围。");
            if (source.width > WorkshopRaster.SourceLimit || source.height > WorkshopRaster.SourceLimit)
                return Result<PixelArt>.Failure(CoreErrorCode.InvalidInput, "请选择不超过 4096 × 4096 的卡面。");
            try
            {
                raster ??= WorkshopSprite.ReadableCopy(source);
                return Result<PixelArt>.Success(raster.Convert(size, size, fit, zoomPercent, offsetX, offsetY));
            }
            catch (Exception ex) when (ex is UnityException or InvalidOperationException or ArgumentException)
            {
                return Result<PixelArt>.Failure(CoreErrorCode.SourceUnavailable, "无法读取参考图，请重新选择。");
            }
        }

        public Result<byte[]> Sample(int width, int height, int scalePercent, int offsetX, int offsetY)
        {
            var permission = access.CheckRead(access.Runtime);
            if (!permission.IsSuccess) return Result<byte[]>.Failure(permission.Error);
            var source = texture;
            if (source == null || !access.HasLocalPlayer || !player.Equals(access.LocalPlayer))
                return Result<byte[]>.Failure(CoreErrorCode.ScopeClosed, "参考图所属的编辑会话已结束。");
            if (width < 1 || height < 1 || width > 128 || height > 128 || scalePercent < 1 || scalePercent > 100)
                return Result<byte[]>.Failure(CoreErrorCode.InvalidInput, "画布或参考图缩放超出范围。");
            var output = new byte[width * height * 4];
            float scale = scalePercent / 100f;
            bool point = source.width <= 192 && source.height <= 192;
            for (int y = 0; y < height; y++)
            {
                float sy = (y + .5f - height / 2f - offsetY) / scale + source.height / 2f;
                if (sy < 0 || sy >= source.height) continue;
                for (int x = 0; x < width; x++)
                {
                    float sx = (x + .5f - width / 2f - offsetX) / scale + source.width / 2f;
                    if (sx < 0 || sx >= source.width) continue;
                    Color32 color = point ? source.GetPixel((int)sx, source.height - 1 - (int)sy)
                        : source.GetPixelBilinear(sx / source.width, 1 - sy / source.height);
                    int p = (y * width + x) * 4;
                    output[p] = color.r; output[p + 1] = color.g; output[p + 2] = color.b; output[p + 3] = color.a;
                }
            }
            return Result<byte[]>.Success(output);
        }

        public void Dispose()
        {
            var prior = Interlocked.Exchange(ref texture, null);
            if (ReferenceEquals(prior, null)) return;
            void Release()
            {
                authorLease.Dispose();
                access.RemoveCleanup(Dispose);
                raster = null;
                UnityEngine.Object.Destroy(prior);
            }
            if (ReferenceEquals(SynchronizationContext.Current, dispatch)) Release();
            else dispatch.Post(_ => Release(), null);
        }
    }
}
