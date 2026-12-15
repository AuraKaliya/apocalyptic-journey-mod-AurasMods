using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop
{
    public enum ArtworkFit { Contain, Cover, Stretch }

    /// <summary>Transparent followed by the 31 opaque RGBA swatches used by the workshop pixel editors.</summary>
    public static class WorkshopPalette
    {
        public static IReadOnlyList<uint> Colors { get; } = Array.AsReadOnly(new uint[] {
            0x00000000, 0x171820FF, 0xFFFFFFFF, 0xD9D6CFFF,
            0x9B9A94FF, 0x606168FF, 0xB82E35FF, 0xE85A44FF,
            0xF38B3BFF, 0xF2B544FF, 0xF6DD6AFF, 0x9B5A37FF,
            0x6A3C2AFF, 0xD6A06FFF, 0xECE0C5FF, 0x66762CFF,
            0x8FAA45FF, 0xBBD273FF, 0x2F6A50FF, 0x47A878FF,
            0x78CFB1FF, 0x28506FFF, 0x3579A8FF, 0x62A9D1FF,
            0x9DD7E8FF, 0x313C87FF, 0x4D57B7FF, 0x777DDAFF,
            0x59347CFF, 0x8652A1FF, 0xB879B4FF, 0xE7A9C5FF
        });
    }

    /// <summary>Use with the current unfiltered card table. The bound service rechecks eligibility on conversion.</summary>
    public static class WorkshopGameArtwork
    {
        public static bool IsCandidate(ContentSnapshot item) =>
            item != null && item.Id.Kind == ContentKind.Card && item.IsAvailable && !string.IsNullOrEmpty(item.NativeId) &&
            item.Effective.TryGetValue("Icon", out var icon) && IsGameIcon(icon);

        internal static bool IsGameIcon(string? icon) =>
            icon != null && icon.StartsWith("Icon/", StringComparison.Ordinal) && icon.Length <= 256 &&
            !icon.Any(char.IsControl) && !Path.HasExtension(icon) &&
            GameMedia.TryResolveAddress("game:sprite/" + icon, out _, out _);
    }

    /// <summary>Optional workshop facet. Only an explicit conversion creates a detached, editable pixel frame.</summary>
    public interface IWorkshopArtworkApi
    {
        Result<PixelArt> RecreateCardArt(string nativeCardId, string expectedIcon, int width, int height);
    }

    /// <summary>A local editor reference. Sampling uses top-left coordinates and one source pixel per canvas cell at 100%.</summary>
    public interface IWorkshopReferenceImage : IDisposable
    {
        Result<byte[]> Sample(int width, int height, int scalePercent, int offsetX, int offsetY);
        /// <summary>Convert to a 64 or 128 px square. Cover zoom is 100–800%. Offsets are in canvas pixels, right and down positive.</summary>
        Result<PixelArt> ConvertArt(int size, ArtworkFit fit, int zoomPercent, int offsetX, int offsetY);
    }

    /// <summary>Optional facet of the bound workshop service. Files are chosen by the local author and stay private.</summary>
    public interface IWorkshopImageFiles
    {
        Result<IDisposable> ChooseReference(WorkDraft draft, Action<Result<IWorkshopReferenceImage>> completed);
        /// <summary>Writes the current draft's ordered frames and their durations into the author's export directory.</summary>
        Result<string> ExportFrames(WorkDraft draft);
    }
}
