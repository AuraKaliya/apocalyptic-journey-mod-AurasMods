using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using UnityEngine;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopArtworkApi
    {
        public Result<PixelArt> RecreateCardArt(string nativeCardId, string expectedIcon, int width, int height) =>
            Run(false, () =>
            {
                if (!access.HasLocalPlayer)
                    return Result<PixelArt>.Failure(CoreErrorCode.NotAuthorized, "请先进入本人的存档。");
                if (width is < 1 or > 128 || height is < 1 or > 128 || string.IsNullOrWhiteSpace(nativeCardId) ||
                    !WorkshopGameArtwork.IsGameIcon(expectedIcon))
                    return Result<PixelArt>.Failure(CoreErrorCode.InvalidInput, "请选择游戏卡图和有效的画布尺寸。");

                // A lookup by native ID alone also returns frozen, private historical cards.
                // Only an entry still in the public catalog can authorize this explicit conversion.
                var table = owner.content.GetCardTable(new ContentQuery(access.Runtime, ContentKind.Card));
                if (!table.IsSuccess) return Result<PixelArt>.Failure(table.Error);
                var card = table.Value.Rows.FirstOrDefault(item => item.NativeId == nativeCardId);
                if (card == null || !WorkshopGameArtwork.IsCandidate(card) || card.Effective["Icon"] != expectedIcon)
                    return Result<PixelArt>.Failure(CoreErrorCode.StaleRevision, "这张卡图已更换或移除，请刷新后重新选择。");
                if (!owner.catalog.NativeGame)
                    return Result<PixelArt>.Failure(CoreErrorCode.SourceUnavailable, "当前无法读取游戏卡图。");
                return owner.ReadGameIcon(expectedIcon, sprite => WorkshopSprite.Read(sprite).Convert(width, height));
            });
    }

    private Result<T> ReadGameIcon<T>(string icon, Func<Sprite, T> read)
    {
        try
        {
            using var lease = catalog.MediaResources.TableSprite(icon);
            return Result<T>.Success(read(lease.Value));
        }
        catch (Exception ex) when (Recoverable(ex) || ex is UnityException)
        {
            Diag.For(log, "work.game-icon-unavailable")?.Write(("icon", icon), ("reason", ex.GetBaseException()));
            return Result<T>.Failure(CoreErrorCode.SourceUnavailable, "暂时无法读取这张游戏卡图，请刷新后重试。");
        }
    }
}
