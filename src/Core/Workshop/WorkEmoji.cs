#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        private NetworkActionService? emojiNetwork;
        private ISettingsApi? emojiSettings;
        private string preference = "",sharePreference="";
        private readonly Dictionary<string, long> lastSequence = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> lastRendered = new Dictionary<string, double>(StringComparer.Ordinal);
        private WorkEmojiPresenter? presenter;
        private Action? detachEmoji,resetEmojiRoom,invalidateEmojiTiles;
        private long emojiSequence;
        private double nextSend;

        internal void AttachEmoji(NetworkActionService network, ISettingsApi settings)
        {
            var registered = settings.RegisterSetting(new SettingSpec("ShowWorkshopEmoji", "启用像素表情", SettingValueKind.Boolean, "false"));
            if (!registered.IsSuccess) { Diag.For(log, "work.emoji-unavailable")?.Write(("reason", registered.Error.Message)); return; }
            preference = registered.Value;
            var share=settings.RegisterSetting(new SettingSpec("Emoji.Share","在房间中同步像素表情",SettingValueKind.Boolean,"true"));
            if(!share.IsSuccess)throw new InvalidOperationException(share.Error.Message);
            sharePreference=share.Value;
            emojiNetwork = network; emojiSettings = settings;
            detachEmoji = CloseEmoji;
            network.PresentationReceived += ReceiveEmoji;
            network.MembershipChanged += EmojiRoomChanged;
            network.Ticked += ReleaseFinishedAnimations;
        }

        // The player content boundary is attached after construction of the settings and network services.
        internal void AttachNativeEmoji()
        {
            if (!catalog.NativeGame || presenter!=null || emojiNetwork is not {} network) return;
            presenter = new WorkEmojiPresenter(EmojiAllowed, () => network.CurrentMembership, exact =>
            {
                var original = Read(exact);
                if (original.IsSuccess) return original.Value.Release.Content.Art;
                Diag.For(log, "work.emoji-skipped")?.Write(("release", exact), ("reason", original.Error.Message));
                return null;
            });
            resetEmojiRoom=presenter.RoomChanged;
            invalidateEmojiTiles=presenter.InvalidateTiles;
            presenter.Favorites=()=>{
                var items=Favorites(storage);
                return items.IsSuccess?items.Value.Where(EmojiVersion):Array.Empty<PublishedResourceRef>();
            };
            presenter.Send=reference=>{
                var result=SendEmoji(storage,reference);
                if(!result.IsSuccess)Witch.UI.UIManager.Instance?.ShowTip(result.Error.Message);
            };
        }

        private void EmojiRoomChanged(NetworkMembership room)
        { lastSequence.Clear(); lastRendered.Clear(); emojiSequence = 0; nextSend = 0; presenter?.RoomChanged(); }

        private Result<IReadOnlyList<PublishedResourceRef>> Favorites(SessionAccess access)
        {
            if (!access.HasLocalPlayer) return Result<IReadOnlyList<PublishedResourceRef>>.Failure(CoreErrorCode.NotAuthorized, "需要本机玩家档案。");
            var opened = files.Open(WorkshopFiles.Index, "library");
            if (!opened.IsSuccess) return WorkshopFiles.Missing(opened.Error) ?
                Result<IReadOnlyList<PublishedResourceRef>>.Success(Array.Empty<PublishedResourceRef>()) :
                Result<IReadOnlyList<PublishedResourceRef>>.Failure(opened.Error);
            using var index = opened.Value;
            var values = index.Data["favorites"] as JObject;
            return Result<IReadOnlyList<PublishedResourceRef>>.Success(values?.Properties().Select(p => WorkFormat.Reference(p.Value))
                .ToArray() ?? Array.Empty<PublishedResourceRef>());
        }

        private Result<Unit> SetFavorite(SessionAccess access, PublishedResourceRef reference, bool favorite)
        {
            if (!access.HasLocalPlayer) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "需要本机玩家档案。");
            if (favorite)
            {
                var release = Read(reference);
                if (!release.IsSuccess) return Result<Unit>.Failure(release.Error);
                if (release.Value.Release.Kind != WorkKind.PixelEmoji) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "请选择像素表情。");
            }
            var opened = files.Open(WorkshopFiles.Index, "library", true, WorkshopFiles.EmptyIndex());
            if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
            using var index = opened.Value;
            var values = index.Data["favorites"] as JObject;
            if (values == null) index.Data["favorites"] = values = new JObject();
            string key = reference.ToString();
            if ((values.Property(key) != null) == favorite) return Result<Unit>.Success(Unit.Value);
            if(favorite&&values.Count>=64)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"最多收藏 64 个表情，请先移除一个。");
            if (favorite) values[key] = WorkFormat.Reference(reference);
            else values.Remove(key);
            var result=files.Commit("FavoriteEmoji", index);
            if(result.IsSuccess)presenter?.InvalidateTiles();
            return result;
        }

        private bool CurrentEmoji(PublishedResourceRef reference) =>
            catalog.ResourceStore.Active(reference.Id) is { IsSuccess:true } active && active.Value.Identity.Equals(reference);

        private bool EmojiVersion(PublishedResourceRef reference)
        {
            if(available.TryGetValue(reference,out var kind))return kind==WorkKind.PixelEmoji && Read(reference).IsSuccess;
            var store=catalog.ResourceStore;
            return (!store.HasWorkRoom||store.IsVerifiedRoomRoot(reference))&&store.Dependency(reference).IsSuccess&&
                Read(reference) is {IsSuccess:true,Value.Release.Kind:WorkKind.PixelEmoji};
        }

        private Result<EmojiDelivery> SendEmoji(SessionAccess access, PublishedResourceRef reference)
        {
            if (emojiNetwork == null || !access.HasLocalPlayer) return Result<EmojiDelivery>.Failure(CoreErrorCode.CapabilityUnavailable, "表情传递或玩家档案尚未就绪。");
            if(!EmojiAllowed())return Result<EmojiDelivery>.Failure(CoreErrorCode.NotAuthorized,"开启像素表情后即可发送。");
            if (!EmojiVersion(reference))
                return Result<EmojiDelivery>.Failure(CoreErrorCode.SourceUnavailable, "当前房间还没有核实这份表情原件。");
            var room = emojiNetwork.CurrentMembership;
            double now = room.Connected ? Mirror.NetworkTime.time : Time.realtimeSinceStartup;
            if (now < nextSend) return Result<EmojiDelivery>.Failure(CoreErrorCode.Conflict, "请间隔一秒再发送表情。");
            if (!room.Connected && (!catalog.NativeGame || Singleton<DialogueManager>.Instance?.Identity?.ContainsKey(access.LocalPlayer.Id)!=true))
                return Result<EmojiDelivery>.Failure(CoreErrorCode.ScopeClosed, "当前场景没有玩家的表情挂载位置。");
            nextSend = now + 1;
            var sent = new List<string>(); var failed = new List<string>();
            var message = new JObject { ["type"] = "work.emoji.v1", ["sequence"] = ++emojiSequence,
                ["time"] = now, ["release"] = WorkFormat.Reference(reference) }.ToString(Formatting.None);
            if (room.Connected&&ShareEmoji())
            {
                foreach (string target in room.Members)
                {
                    var delivered = emojiNetwork.SendPresentation(target, message);
                    if (delivered.IsSuccess) sent.Add(target); else failed.Add(target);
                }
            }
            else { Display(access.LocalPlayer.Id, reference); sent.Add(access.LocalPlayer.Id); }
            return Result<EmojiDelivery>.Success(new EmojiDelivery(sent, failed));
        }

        private bool ShareEmoji()
        {
            var setting=emojiSettings!.GetEffectiveSetting(sharePreference,storage.Runtime);
            return setting.IsSuccess&&setting.Value.EffectiveJson=="true";
        }

        private void ReceiveEmoji(NetworkPeerMessage message)
        {
            if(!EmojiAllowed()||!ShareEmoji())return;
            try{DecodeEmoji(message);}
            catch(Exception e) when(e is JsonException or FormatException or InvalidCastException or OverflowException
                or ArgumentException or System.IO.InvalidDataException or InvalidOperationException)
            {Diag.For(log,"work.emoji-skipped")?.Write(("sender",message.PlayerId),("reason",e.Message));}
        }

        private void DecodeEmoji(NetworkPeerMessage message)
        {
            var json = JObject.Parse(message.Payload);
            if ((string?)json["type"] != "work.emoji.v1" || json["sequence"]?.Type != JTokenType.Integer ||
                (json["time"]?.Type != JTokenType.Float && json["time"]?.Type != JTokenType.Integer) || json["release"] is not JObject data) return;
            long sequence = (long)json["sequence"]!;
            if (sequence <= 0 || lastSequence.TryGetValue(message.PlayerId, out long old) && old >= sequence) return;
            var reference = WorkFormat.Reference(data);
            double age = Mirror.NetworkTime.time - (double)json["time"]!;
            if (double.IsNaN(age) || age < -1 || age > 4) return;
            lastSequence[message.PlayerId] = sequence;
            double now = Mirror.NetworkTime.time;
            if (lastRendered.TryGetValue(message.PlayerId, out var earlier) && now - earlier < .85) return;
            lastRendered[message.PlayerId] = now;
            if (!EmojiVersion(reference))
            { Diag.For(log, "work.emoji-skipped")?.Write(("sender", message.PlayerId), ("release", reference), ("reason", "Unavailable")); return; }
            Display(message.PlayerId, reference);
        }

        private bool EmojiAllowed()
        {
            var setting = emojiSettings!.GetEffectiveSetting(preference, storage.Runtime);
            return setting.IsSuccess && setting.Value.EffectiveJson == "true";
        }
        private void Display(string player, PublishedResourceRef reference)
        {
            if (!catalog.NativeGame || !EmojiAllowed()) return;
            presenter?.Request(player, reference, emojiNetwork!.CurrentMembership);
        }
        private void ReleaseFinishedAnimations() => presenter?.Tick(emojiNetwork!.CurrentMembership);
        private void CloseEmoji()
        {
            if (emojiNetwork != null)
            {
                emojiNetwork.PresentationReceived -= ReceiveEmoji;
                emojiNetwork.MembershipChanged -= EmojiRoomChanged;
                emojiNetwork.Ticked -= ReleaseFinishedAnimations;
            }
            resetEmojiRoom=invalidateEmojiTiles=null;
            presenter?.Dispose(); presenter = null;
            emojiNetwork = null;
        }
    }
}
