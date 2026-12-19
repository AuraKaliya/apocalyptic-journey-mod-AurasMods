using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Presentation.Media;
using UnityEngine;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopArtworkApi
    {
        private readonly ConditionalWeakTable<WorkshopArtworkPreview,SourceFile> illustrations = new();
        public Result<IReadOnlyList<WorkshopArtworkItem>> ListCardArt(string locale) =>
            Run(false, () => access.HasLocalPlayer ? owner.Illustrations(locale) :
                Result<IReadOnlyList<WorkshopArtworkItem>>.Failure(CoreErrorCode.NotAuthorized,"请先进入本人的存档。"));

        // Resolve from the public set again, never from a caller-supplied path or a historical card.
        private Result<WorkshopArtworkItem> CurrentArt(WorkshopArtworkItem item)
        {
            if(!access.HasLocalPlayer)return Result<WorkshopArtworkItem>.Failure(CoreErrorCode.NotAuthorized,"请先进入本人的存档。");
            var check=owner.Illustrations(null);
            if(!check.IsSuccess)return Result<WorkshopArtworkItem>.Failure(check.Error);
            var current=check.Value.FirstOrDefault(c=>c.NativeId==item.NativeId&&c.Icon==item.Icon&&
                c.Origin==item.Origin&&c.Version==item.Version&&Nullable.Equals(c.CreatorResource,item.CreatorResource));
            return current!=null ? Result<WorkshopArtworkItem>.Success(current) :
                Result<WorkshopArtworkItem>.Failure(CoreErrorCode.StaleRevision,"这张卡图已更换或移除，请刷新后重新选择。");
        }
        public Result<WorkshopArtworkPreview> PreviewCardArt(WorkshopArtworkItem item,int size)=>Run(false,()=>
        {
            if(item==null||size is not (64 or 128))
                return Result<WorkshopArtworkPreview>.Failure(CoreErrorCode.InvalidInput,"请选择素材及有效的画布尺寸。");
            var current=CurrentArt(item);
            if(!current.IsSuccess)return Result<WorkshopArtworkPreview>.Failure(current.Error);
            if(!owner.catalog.NativeGame)
                return Result<WorkshopArtworkPreview>.Failure(CoreErrorCode.SourceUnavailable,"当前无法读取游戏卡图。");
            var rendered=owner.ReadGameIcon(current.Value.Icon,sprite=>
            {
                var data=WorkshopSprite.Read(sprite).Convert(size,size);
                return new WorkshopArtworkPreview(item,Mathf.CeilToInt(sprite.rect.width),Mathf.CeilToInt(sprite.rect.height),data);
            },current.Value);
            if(rendered.IsSuccess)illustrations.Add(rendered.Value,new SourceFile(this,access.LocalPlayer,owner.exchangeGeneration,item.Version));
            return rendered;
        });

        public Result<PixelArt> AcceptCardArt(WorkshopArtworkPreview preview)=>Run(false,()=>
        {
            if(preview==null||!access.HasLocalPlayer||!illustrations.TryGetValue(preview,out var author)||
                !author.Player.Equals(access.LocalPlayer)||author.Generation!=owner.exchangeGeneration)
                return Result<PixelArt>.Failure(CoreErrorCode.StaleRevision,"请先为当前作品重新预览素材。");
            var current=CurrentArt(preview.Item);
            if(!current.IsSuccess)return Result<PixelArt>.Failure(current.Error);
            illustrations.Remove(preview);
            var item=current.Value;
            preview.Sample.Source=item.CreatorResource is {} reference
                ? reference+"|"+item.NativeId : item.Origin.ToString();
            return Result<PixelArt>.Success(preview.Sample);
        });
    }

    private Result<T> ReadGameIcon<T>(string icon, Func<Sprite, T> read, WorkshopArtworkItem? item=null)
    {
        try
        {
            using var lease = item?.CreatorResource is {} source
                ? catalog.MediaResources.RecreationSprite(source,item.NativeId)
                : catalog.MediaResources.TableSprite(icon);
            if(lease==null)return Result<T>.Failure(CoreErrorCode.StaleRevision,"素材已更新，请重新选择。");
            return Result<T>.Success(read(lease.Value));
        }
        catch (Exception ex) when (Recoverable(ex) || ex is UnityException)
        {
            Diag.For(log, "work.game-icon-unavailable")?.Write(("icon", icon), ("reason", ex.GetBaseException()));
            return Result<T>.Failure(CoreErrorCode.SourceUnavailable, "暂时无法读取这张游戏卡图，请刷新后重试。");
        }
    }
}
