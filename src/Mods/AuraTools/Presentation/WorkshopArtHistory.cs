using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed class WorkshopArtHistory
    {
        private sealed class State
        {
            internal readonly PixelArt? Art;
            internal readonly int Frame;
            internal readonly int Size;
            internal State(PixelArt? art, int frame)
            {
                Frame = frame;
                if (art == null) return;
                Art = new PixelArt { Width = art.Width, Height = art.Height, PlayOnce = art.PlayOnce, Source=art.Source,
                    Frames = art.Frames.Select(f => new PixelFrame { DurationMs = f.DurationMs, Rgba = (byte[])f.Rgba.Clone() }).ToList() };
                Size = Art.Frames.Sum(f => f.Rgba.Length);
            }
        }
        private readonly LinkedList<State> undo = new LinkedList<State>();
        private readonly LinkedList<State> redo = new LinkedList<State>();
        internal bool CanUndo => undo.Count > 0;
        internal bool CanRedo => redo.Count > 0;
        internal void Clear() { undo.Clear(); redo.Clear(); }
        internal void Save(PixelArt? art, int frame)
        {
            redo.Clear(); undo.AddLast(new State(art, frame));
            int bytes = undo.Sum(s => s.Size);
            while (undo.Count > 32 || bytes > 8 * 1024 * 1024 && undo.Count > 1)
            { bytes -= undo.First!.Value.Size; undo.RemoveFirst(); }
        }
        internal bool Restore(WorkContent content, ref int frame, bool forward)
        {
            var source = forward ? redo : undo; var target = forward ? undo : redo;
            if (source.Last == null) return false;
            target.AddLast(new State(content.Art, frame));
            var entry = source.Last.Value; source.RemoveLast();
            content.Art = entry.Art; frame = entry.Frame;
            return true;
        }
    }
}
