using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop
{
    /// <summary>A local editor reference. Sampling uses top-left coordinates and one source pixel per canvas cell at 100%.</summary>
    public interface IWorkshopReferenceImage : IDisposable
    {
        Result<byte[]> Sample(int width, int height, int scalePercent, int offsetX, int offsetY);
    }

    public sealed class LegacyEmojiDraft
    {
        public string Name { get; }
        public WorkDraft? Draft { get; }
        public string Issue { get; }
        internal LegacyEmojiDraft(string name, WorkDraft? draft, string issue) { Name = name; Draft = draft; Issue = issue; }
    }

    /// <summary>Optional facet of the bound workshop service. Files are chosen by the local author and stay private.</summary>
    public interface IWorkshopImageFiles
    {
        Result<IDisposable> ChooseReference(WorkDraft draft, Action<Result<IWorkshopReferenceImage>> completed);
        /// <summary>Writes the current draft's ordered frames and their durations into the author's export directory.</summary>
        Result<string> ExportFrames(WorkDraft draft);
        /// <summary>Reads a player-chosen original. Each valid entry is an unsaved private draft; existing drafts remain owned by their author.</summary>
        Result<IDisposable> ChooseLegacyEmojis(Action<Result<IReadOnlyList<LegacyEmojiDraft>>> completed);
    }
}
