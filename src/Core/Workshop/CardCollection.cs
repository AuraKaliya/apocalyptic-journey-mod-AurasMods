using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private Result<Unit> Sharing(WorkDraft draft,bool withoutArt)
    {
        if(draft.Kind!=WorkKind.Card)return Result<Unit>.Success(Unit.Value);
        if(draft.Content.PersonalOnly)
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"原作者只允许个人再创作，无法导出或发布这份副本。");
        if(withoutArt)return Result<Unit>.Success(Unit.Value);
        var art=draft.Content.Art;
        if(art==null)
        {
            // Game references carry an address, never extracted pixels.
            if(string.IsNullOrEmpty(draft.Content.GameIcon)||WorkshopGameArtwork.IsGameIcon(draft.Content.GameIcon))
                return Result<Unit>.Success(Unit.Value);
        }
        else if(art.Source=="original"||art.Source=="shared")return Result<Unit>.Success(Unit.Value);
        else
        {
            var source=art.Source?.Split('|');
            if(source?.Length==2 && catalog.ResourceStore.RecreationRoots().Any(item=>
                item.Identity.ToString()==source[0]&&item.Descriptor.AllowsSharing(source[1])))
                return Result<Unit>.Success(Unit.Value);
        }
        return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"卡面素材未开放分享。可更换卡面，或导出不含卡面的设计稿。");
    }

    private sealed partial class Api:ICardCollection
    {
        public Result<Unit> CheckSharing(WorkDraft draft,bool withoutArt=false)=>Run(false,()=>
        {
            var guard=owner.CheckDraft(access,draft);
            return guard.IsSuccess?owner.Sharing(draft,withoutArt):guard;
        });

        public Result<Unit> SetFavorite(WorkDraft draft,bool favorite)=>Run(true,()=>
        {
            var guard=owner.CheckDraft(access,draft);
            if(!guard.IsSuccess)return guard;
            var opened=owner.files.Open(WorkshopFiles.Index,"library",true);
            if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using var index=opened.Value;
            if(Entries(index,"drafts")[draft.Resource.ToString()] is not JObject row||
               (long?)row["revision"]!=draft.Revision.Value||draft.Kind!=WorkKind.Card)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"这份作品已变化，请刷新作品库。");
            if((bool?)row["favorite"]==favorite)return Result<Unit>.Success(Unit.Value);
            row["favorite"]=favorite;
            return owner.files.Commit("FavoriteCard",index);
        });

        private List<CardEdition> Authored(WorkshopFiles.Document index)
        {
            var items=new List<CardEdition>();
            foreach(var row in Entries(index,"releases").Properties())
            {
                var item=IndexedRelease(row.Value);
                var id=item.Identity;
                if(item.Descriptor.Kind!=ResourceKind.AuthoredCard||!id.Id.Provider.Equals(access.Provider))continue;
                var local=(string?)row.Value["local"]??"";
                if(row.Name!=id.Id+"@"+id.Version||!WorkFormat.Id(access.Provider,access.LocalPlayer,WorkKind.Card,local).Equals(id.Id))continue;
                items.Add(new CardEdition(id,local,(string?)row.Value["name"]??"未命名卡牌",
                    (long?)row.Value["draftRevision"]??0,(long?)row.Value["utc"]??0,
                    (bool?)row.Value["stopped"]==true,owner.available.ContainsKey(id),
                    owner.catalog.ResourceStore.HasWorkRoom,WorkPublication.ReadPolicy(row.Value)));
            }
            return items.OrderByDescending(e=>e.Reference.Version).ToList();
        }
        public Result<IReadOnlyList<CardEdition>> Editions()=>Run(false,()=>
        {
            if(!access.HasLocalPlayer)return Result<IReadOnlyList<CardEdition>>.Failure(CoreErrorCode.NotAuthorized,"请先选择本机作者。");
            var opened=owner.files.Open(WorkshopFiles.Index,"library");
            if(!opened.IsSuccess)return WorkshopFiles.Missing(opened.Error)?
                Result<IReadOnlyList<CardEdition>>.Success(Array.Empty<CardEdition>()):Result<IReadOnlyList<CardEdition>>.Failure(opened.Error);
            using var index=opened.Value;
            return Result<IReadOnlyList<CardEdition>>.Success(Authored(index).AsReadOnly());
        });

        public Result<WorkRelease> PublishCard(WorkDraft saved,Version version,CardPublication policy)=>Run(true,()=>
        {
            if(saved==null||saved.Kind!=WorkKind.Card||policy==null)return Result<WorkRelease>.Failure(CoreErrorCode.InvalidInput,"请选择已保存的卡牌及发布用途。");
            if(ReadText(saved).NeedsReview(saved.Content))return Result<WorkRelease>.Failure(CoreErrorCode.Conflict,"请先在卡牌属性中核对手写说明。");
            return owner.Publish(access,saved,version,policy);
        });

        public Result<Unit> SetPublishing(PublishedResourceRef latest,bool enabled)=>Run(true,()=>
        {
            if(!access.HasLocalPlayer)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请先选择本机作者。");
            var opened=owner.files.Open(WorkshopFiles.Index,"library",true);
            if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using(var index=opened.Value)
            {
                var versions=Authored(index).Where(e=>e.Reference.Id.Equals(latest.Id)).ToList();
                if(versions.Count==0||!versions[0].Reference.Equals(latest))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"发布版本已变化，请重新确认本人的最新版本。");
                if(versions[0].Stopped==!enabled)return Result<Unit>.Success(Unit.Value);
                if(enabled)
                {
                    var read=owner.Read(latest);
                    if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
                    var art=owner.ValidateGameIcon(read.Value);
                    if(!art.IsSuccess)return art;
                    foreach(var dependency in read.Value.Item.Descriptor.Dependencies)
                    {
                        var check=owner.catalog.ResourceStore.Dependency(dependency);
                        if(!check.IsSuccess)return Result<Unit>.Failure(check.Error);
                    }
                }
                foreach(var edition in versions)
                    Entries(index,"releases")[latest.Id+"@"+edition.Reference.Version]!["stopped"]=!enabled;
                var stored=owner.files.Commit(enabled?"RestartPublication":"StopPublication",index);
                if(!stored.IsSuccess)return stored;
            }
            owner.RecoverProfile();
            if(enabled&&owner.localFailures.TryGetValue(latest,out var error))return Result<Unit>.Failure(error);
            return Result<Unit>.Success(Unit.Value);
        });

        private bool Mine(PublishedResourceRef reference)
        {
            var editions=Editions();
            return editions.IsSuccess&&editions.Value.Any(item=>item.Reference.Equals(reference));
        }

        private Result<WorkContent> EditableRelease(PublishedResourceRef reference,bool restoring)
        {
            bool mine=Mine(reference);
            if(!mine&&(restoring||!owner.available.ContainsKey(reference)))
                return Result<WorkContent>.Failure(CoreErrorCode.NotAuthorized,"该版本已不可用。");
            var release=owner.Read(reference);
            if(!release.IsSuccess)return Result<WorkContent>.Failure(release.Error);
            var item=release.Value.Release;
            if(item.Kind!=WorkKind.Card||!mine&&item.Policy.Permission==CardPermission.GameOnly)
                return Result<WorkContent>.Failure(CoreErrorCode.NotAuthorized,"仅供游戏使用，未开放再创作。");
            var body=item.Content;
            RestoreReleaseSources(body,WorkFormat.Decode(release.Value.Bytes));
            body.Origin="发布原件 · "+item.Content.Name+" "+reference.Version;
            body.PersonalOnly=!mine&&item.Policy.Permission!=CardPermission.Share;
            if(body.Art!=null)body.Art.Source="shared";
            return Result<WorkContent>.Success(body);
        }

        public Result<WorkEditSession> CopyRelease(PublishedResourceRef reference)=>Run(true,()=>
        {
            var source=EditableRelease(reference,false);
            if(!source.IsSuccess)return Result<WorkEditSession>.Failure(source.Error);
            return NewCopy(source.Value);
        });
        private Result<WorkEditSession> NewCopy(WorkContent content,JObject? proof=null)
        {
            string local="w"+Guid.NewGuid().ToString("N");
            var id=WorkFormat.Id(access.Provider,access.LocalPlayer,WorkKind.Card,local);
            return Start(new WorkDraft(WorkKind.Card,local,id,new Revision(0),content),proof);
        }

        public Result<WorkEditSession> RestoreRelease(WorkEditSession editor,PublishedResourceRef reference)=>Run(true,()=>
        {
            if(editor==null||!editor.Draft.Resource.Equals(reference.Id)||editor.Dirty||editor.SavedChanged)
                return Result<WorkEditSession>.Failure(CoreErrorCode.Conflict,"请先处理这份作品尚未保存的修改。");
            var source=EditableRelease(reference,true);
            if(!source.IsSuccess)return Result<WorkEditSession>.Failure(source.Error);
            source.Value.WorkTitle=editor.Draft.Content.WorkTitle;
            source.Value.PersonalNote=editor.Draft.Content.PersonalNote;
            return RecordEdit(editor,source.Value,new WorkEditorView{Page="Graph"});
        });
    }
}
