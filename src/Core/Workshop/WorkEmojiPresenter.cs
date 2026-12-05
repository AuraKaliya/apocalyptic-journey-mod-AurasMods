using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Networking.Commands;
using UnityEngine;
using Witch.Core;
using Witch.Mod;
using Witch.UI;

namespace Aura.Core.Workshop
{
    internal sealed class WorkEmojiPresenter : IDisposable
    {
        private sealed class Display
        {
            internal string Player = "", Room = "";
            internal long Generation;
            internal GameObject Anchor = null!;
            internal DialogueBox Box = null!;
            internal PublishedResourceRef Release;
            internal float Due;
            internal bool Shown;
        }
        private readonly Dictionary<string, Display> boxes = new Dictionary<string, Display>(StringComparer.Ordinal);
        private readonly Dictionary<PublishedResourceRef, (GifAsset Asset, float Until)> animations =
            new Dictionary<PublishedResourceRef, (GifAsset, float)>();
        private readonly Func<bool> allowed;
        private readonly Func<PublishedResourceRef, PixelArt?> load;
        private static WorkEmojiPresenter? current;

        internal WorkEmojiPresenter(Func<bool> allowed, Func<PublishedResourceRef, PixelArt?> load)
        {
            this.allowed = allowed; this.load = load; current = this;
            ModHookRegistry.AddBefore("DialogueManager.ShowEmoji", NativeTakingSlot);
        }
        private static void NativeTakingSlot(ModHookContext context)
        {
            if (context.Arguments.Length > 0 && context.Arguments[0] is string player) current?.Remove(player);
        }
        internal void Request(string player, PublishedResourceRef release, NetworkMembership room)
        {
            var dialogue = Singleton<DialogueManager>.Instance;
            if (!allowed() || dialogue == null || !dialogue.Identity.TryGetValue(player, out var anchor) || anchor == null || UIManager.Instance == null) return;
            Remove(player);
            var box = UIManager.Instance.CreateDialogueBox();
            if (box == null) return;
            box.gameObject.SetActive(false);
            boxes[player] = new Display { Player = player, Anchor = anchor, Box = box, Room = room.RoomId, Generation = room.Generation,
                Release = release, Due = Time.time + .3f };
        }
        internal void Tick(NetworkMembership room)
        {
            if (boxes.Count == 0 && animations.Count == 0) return;
            float now = Time.time;
            var dialogue = Singleton<DialogueManager>.Instance;
            foreach (var slot in boxes.Values.ToArray())
            {
                if (slot.Box == null || slot.Room != room.RoomId || slot.Generation != room.Generation || dialogue == null ||
                    !dialogue.Identity.TryGetValue(slot.Player, out var anchor) || anchor == null || anchor != slot.Anchor)
                { Remove(slot.Player); continue; }
                if (slot.Shown || now < slot.Due) continue;
                if (!allowed()) { Remove(slot.Player); continue; }
                if (!animations.TryGetValue(slot.Release, out var cached))
                {
                    var art = load(slot.Release);
                    if (art == null) { Remove(slot.Player); continue; }
                    cached = (Build(art), 0);
                }
                animations[slot.Release] = (cached.Asset, now + 5);
                slot.Shown = true;
                slot.Box.gameObject.SetActive(true);
                slot.Box.ShowEmoji(slot.Player, cached.Asset);
            }
            foreach (var asset in animations.Where(p => p.Value.Until < now).ToArray())
            { Release(asset.Value.Asset); animations.Remove(asset.Key); }
        }
        private static GifAsset Build(PixelArt art)
        {
            var gif = ScriptableObject.CreateInstance<GifAsset>();
            gif.frames = new List<Sprite>(); gif.frameDelays = new List<float>();
            try
            {
                for (int i = 0; i < art.Frames.Count; i++)
                {
                    var texture = WorkPixels.Texture(art, i);
                    try { gif.frames.Add(Sprite.Create(texture, new Rect(0, 0, art.Width, art.Height), new Vector2(.5f, .5f))); }
                    catch { UnityEngine.Object.Destroy(texture); throw; }
                    gif.frameDelays.Add(art.Frames[i].DurationMs / 1000f);
                }
                return gif;
            }
            catch { Release(gif); throw; }
        }
        private static void Release(GifAsset asset)
        {
            foreach (var sprite in asset.frames) { UnityEngine.Object.Destroy(sprite.texture); UnityEngine.Object.Destroy(sprite); }
            UnityEngine.Object.Destroy(asset);
        }
        private void Remove(string player)
        {
            if (!boxes.TryGetValue(player, out var slot)) return;
            boxes.Remove(player);
            if (slot.Box == null) return;
            if (slot.Shown) slot.Box.Close();
            slot.Box.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(slot.Box.gameObject);
        }
        internal void RoomChanged() { foreach (var player in boxes.Keys.ToArray()) Remove(player); }
        public void Dispose()
        {
            if (ReferenceEquals(current, this)) current = null;
            RoomChanged();
            foreach (var value in animations.Values) Release(value.Asset);
            animations.Clear();
        }
    }
}
