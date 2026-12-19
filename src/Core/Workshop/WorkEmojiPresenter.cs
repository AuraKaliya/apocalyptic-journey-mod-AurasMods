using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Workshop;
using Aura.Core.Networking.Commands;
using UnityEngine;
using Witch.Core;
using HarmonyLib;
using System.Runtime.CompilerServices;
using Witch.UI;
using Witch.UI.Window;
using UnityEngine.UI;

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
            internal float Due,Started;
            internal UIAnimation? Playback;
            internal int LastFrame=-1;
            internal bool Shown;
            internal GifAsset? Native;
        }
        private readonly Dictionary<string, Display> boxes = new Dictionary<string, Display>(StringComparer.Ordinal);
        private readonly Dictionary<PublishedResourceRef, (GifAsset Asset, bool Loop, float Until)> animations =
            new Dictionary<PublishedResourceRef, (GifAsset, bool, float)>();
        private readonly Func<bool> allowed;
        private readonly Func<PublishedResourceRef, PixelArt?> load;
        private static WorkEmojiPresenter? current;
        internal Func<IEnumerable<PublishedResourceRef>>? Favorites;
        internal Action<PublishedResourceRef>? Send;
        private readonly List<(Transform Node,GifAsset Image)> added=new();

        private EmojiPanelUI? panel;
        private bool tilesShown;
        private void ReleaseTiles(bool all)
        {
            for(int i=added.Count-1;i>=0;i--)
            {
                var (node,image)=added[i];
                if(!all&&node!=null)continue;
                if(node!=null){node.gameObject.SetActive(false);UnityEngine.Object.Destroy(node.gameObject);}
                Release(image);added.RemoveAt(i);
            }
        }

        private static void AppendFavorites(EmojiPanelUI __instance)
        {
            var owner=current;
            if(owner==null||__instance.EmojiPrefab==null)return;
            owner.panel=__instance;
            owner.ReleaseTiles(true);
            owner.tilesShown=__instance.isActiveAndEnabled&&__instance.EmojiPrefab.parent.gameObject.activeInHierarchy&&owner.allowed();
            if(!owner.tilesShown||owner.Favorites==null)return;
            var prefab=__instance.EmojiPrefab;
            foreach(var id in owner.Favorites().Take(64))
            {
                var art=owner.load(id);
                if(art==null)continue;
                var clone=UnityEngine.Object.Instantiate(prefab,prefab.parent,false);
                var animation=clone.Find("Icon")?.GetComponent<UIAnimation>();
                if(animation==null){UnityEngine.Object.Destroy(clone.gameObject);continue;}
                var image=Build(art);
                owner.added.Add((clone,image));
                // Preserve the host prefab's navigation, but never invoke its built-in GIF RPC for personal works.
                foreach(var native in clone.GetComponentsInChildren<Button>(true))native.enabled=false;
                foreach(var handler in clone.GetComponents<MonoBehaviour>())
                    if(handler&&handler.GetType().FullName=="Michsky.MUIP.ButtonManager")handler.enabled=false;
                var button=clone.GetComponent<Button>()??clone.gameObject.AddComponent<Button>();
                button.onClick=new Button.ButtonClickedEvent();
                button.onClick.AddListener(()=>{if(current==owner&&owner.allowed())owner.Send?.Invoke(id);});
                button.enabled=true;
                clone.gameObject.SetActive(true);
                animation.SetGif(image);animation.Loop=!art.PlayOnce;animation.AutoPlay=true;animation.Play();
            }
        }

        private const string PatchId = "Aura.Core.Workshop.OriginalEmojiSlot";
        private readonly Harmony harmony = new Harmony(PatchId);
        private readonly Func<NetworkMembership> membership;
        private readonly ConditionalWeakTable<DialogueBox, object> retiredNative = new ConditionalWeakTable<DialogueBox, object>();
        private static readonly System.Reflection.FieldInfo nativeCache = AccessTools.Field(typeof(DialogueManager), "dialogueBoxCache");

        internal WorkEmojiPresenter(Func<bool> allowed, Func<NetworkMembership> membership, Func<PublishedResourceRef, PixelArt?> load)
        {
            this.allowed = allowed; this.membership = membership; this.load = load;
            try
            {
                harmony.Patch(AccessTools.Method(typeof(DialogueManager), "$Rougamo_ShowEmoji"),
                    prefix: new HarmonyMethod(typeof(WorkEmojiPresenter), nameof(BeginNative)));
                harmony.Patch(AccessTools.Method(typeof(DialogueBox), "$Rougamo_ShowEmoji"),
                    prefix: new HarmonyMethod(typeof(WorkEmojiPresenter), nameof(OldBoxMayShow)));
                harmony.Patch(AccessTools.Method(typeof(EmojiPanelUI),"$Rougamo_GenerateEmojiButtons"),
                    postfix:new HarmonyMethod(typeof(WorkEmojiPresenter),nameof(AppendFavorites)));
                current = this;
            }
            catch { harmony.UnpatchAll(PatchId); throw; }
        }
        // The native delayed callback looks up the slot again. Bind the request to its own box before waiting.
        private static bool BeginNative(DialogueManager __instance, string __0, GifAsset __1)
        {
            var owner = current;
            return owner == null || !owner.allowed() || __1 == null || string.IsNullOrEmpty(__0) ||
                !owner.Begin(__instance, __0, default, __1, owner.membership());
        }
        private static bool OldBoxMayShow(DialogueBox __instance)
        {
            if (current?.retiredNative.TryGetValue(__instance, out _) != true) return true;
            __instance.gameObject.SetActive(false); UnityEngine.Object.Destroy(__instance.gameObject);
            return false;
        }

        internal void Request(string player, PublishedResourceRef release, NetworkMembership room)
        {
            if (allowed()) Begin(Singleton<DialogueManager>.Instance, player, release, null, room);
        }
        private bool Begin(DialogueManager? dialogue, string player, PublishedResourceRef release, GifAsset? native, NetworkMembership room)
        {
            if (dialogue == null || !dialogue.Identity.TryGetValue(player, out var anchor) || anchor == null || UIManager.Instance == null) return false;
            if (nativeCache.GetValue(dialogue) is Dictionary<string, DialogueBox> cache &&
                cache.TryGetValue(player, out var prior) && prior != null && !retiredNative.TryGetValue(prior, out _))
            {
                retiredNative.Add(prior, new object());
                if (prior.gameObject.activeSelf) prior.Close();
            }
            Remove(player);
            var box = UIManager.Instance.CreateDialogueBox();
            if (box == null) return false;
            box.gameObject.SetActive(false);
            boxes[player] = new Display { Player = player, Anchor = anchor, Box = box, Room = room.RoomId, Generation = room.Generation,
                Release = release, Native = native, Due = Time.time + .3f };
            return true;
        }
        internal void Tick(NetworkMembership room)
        {
            if(panel!=null&&panel.EmojiPrefab!=null&&panel.isActiveAndEnabled&&panel.EmojiPrefab.parent.gameObject.activeInHierarchy&&allowed())
            {
                if(!tilesShown)AppendFavorites(panel);
                else if(added.Count!=0)ReleaseTiles(false);
            }
            else if(tilesShown){ReleaseTiles(true);tilesShown=false;}
            if (boxes.Count == 0 && animations.Count == 0) return;
            float now = Time.time;
            var dialogue = Singleton<DialogueManager>.Instance;
            foreach (var slot in boxes.Values.ToArray())
            {
                if (slot.Box == null || slot.Room != room.RoomId || slot.Generation != room.Generation || dialogue == null ||
                    !dialogue.Identity.TryGetValue(slot.Player, out var anchor) || anchor == null || anchor != slot.Anchor)
                { Remove(slot.Player); continue; }
                if(slot.Shown&&(!slot.Box.gameObject.activeInHierarchy||slot.Native==null&&!allowed()))
                {Remove(slot.Player);continue;}
                if(slot.Shown)
                {
                    if(slot.Native==null&&slot.Playback&&animations.TryGetValue(slot.Release,out var playing)&&slot.Playback!.GifAsset==playing.Asset)
                    {
                        // Host closes the bubble after two seconds. Compute the frame from elapsed time,
                        // including overshoot, so short frames never extend that window on a slow client.
                        int next=FrameAt(playing.Asset.frameDelays,now-slot.Started,playing.Loop);
                        if(next!=slot.LastFrame){slot.Playback.SetSprite(next);slot.LastFrame=next;}
                    }
                    continue;
                }
                if(now<slot.Due)continue;
                if (slot.Native != null)
                {
                    slot.Shown = true;
                    slot.Box.gameObject.SetActive(true);
                    slot.Box.ShowEmoji(slot.Player, slot.Native);
                    continue;
                }
                if (!allowed()) { Remove(slot.Player); continue; }
                if (!animations.TryGetValue(slot.Release, out var cached))
                {
                    var art = load(slot.Release);
                    if (art == null) { Remove(slot.Player); continue; }
                    cached = (Build(art), !art.PlayOnce, 0);
                }
                animations[slot.Release] = (cached.Asset, cached.Loop, now + 5);
                slot.Shown = true;
                slot.Box.gameObject.SetActive(true);
                var animation = slot.Box.transform.Find("Emoji/Icon")?.GetComponent<UIAnimation>();
                if (animation != null){animation.AutoPlay=false;animation.Loop=cached.Loop;}
                slot.Box.ShowEmoji(slot.Player, cached.Asset);
                if(animation!=null&&animation.GifAsset==cached.Asset)
                {
                    animation.Pause();animation.SetSprite(0);
                    slot.Playback=animation;slot.Started=now;slot.LastFrame=0;
                }
            }
            foreach (var asset in animations.Where(p => p.Value.Until < now&&!boxes.Values.Any(slot=>slot.Native==null&&slot.Shown&&slot.Release.Equals(p.Key))).ToArray())
            { Release(asset.Value.Asset); animations.Remove(asset.Key); }
        }
        internal static int FrameAt(IReadOnlyList<float> delays,float elapsed,bool loop)
        {
            float length=0;
            for(int i=0;i<delays.Count;i++)length+=delays[i];
            if(length<=0||elapsed<=0)return 0;
            if(loop)elapsed%=length;
            for(int i=0;i<delays.Count-1;i++)
            {
                elapsed-=delays[i];
                if(elapsed<0)return i;
            }
            return Math.Max(0,delays.Count-1);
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
                    try { gif.frames.Add(Sprite.Create(texture, new Rect(0, 0, art.Width, art.Height), new Vector2(.5f, .5f),
                        100f * Math.Max(art.Width, art.Height) / 192f)); }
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
        internal void InvalidateTiles() { tilesShown=false;ReleaseTiles(true); }
        internal void RoomChanged() { InvalidateTiles();foreach (var player in boxes.Keys.ToArray()) Remove(player); }
        public void Dispose()
        {
            if (ReferenceEquals(current, this)) current = null;
            harmony.UnpatchAll(PatchId);
            panel=null;
            RoomChanged();
            foreach (var value in animations.Values) Release(value.Asset);
            animations.Clear();
        }
    }
}
