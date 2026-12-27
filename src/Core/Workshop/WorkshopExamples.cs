#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private PublishedResourceRef[] templateRefs = Array.Empty<PublishedResourceRef>();

    internal static (CardTemplate Info, WorkBlueprint Blueprint) ParseTemplate(PublishedResource item, byte[] bytes)
    {
        var data = WorkFormat.Decode(bytes);
        var reference = item.Identity;
        if (!WorkFormat.Example(item) || item.Descriptor.Kind != ResourceKind.CardTemplate ||
            item.Descriptor.Dependencies.Count != 0 || AtomicFileStore.Digest(bytes) != reference.Sha256 ||
            WorkFormat.Integer(data,"schema") != 1 || WorkFormat.RequiredText(data,"id") != reference.Id.LocalId ||
            WorkFormat.RequiredText(data,"provider") != reference.Id.Provider.Value ||
            WorkFormat.ParseVersion(WorkFormat.RequiredText(data,"version")) != reference.Version ||
            data["copy"]?.Type != JTokenType.Boolean || !(bool)data["copy"]! || data["blueprint"] is not JObject recipe)
            throw new InvalidDataException("卡牌模板的格式、身份或复制权限无效。");
        var info = new CardTemplate(reference, WorkFormat.RequiredText(data,"name"),
            WorkFormat.EnumValue<TemplateCategory>(data,"category"), WorkFormat.Integer(data,"order"),
            WorkFormat.RequiredText(data,"previewCard"), WorkFormat.RequiredText(data,"caption"), data["combination"]?.Type==JTokenType.Boolean && (bool)data["combination"]!);
        if (string.IsNullOrWhiteSpace(info.Name) || info.Name.Length>128 || info.Caption.Length>512 ||
            info.PreviewCardId.Length>256 || info.Order<0)
            throw new InvalidDataException("模板名称、预览或排序无效。");
        var graph = BlueprintFormat.Read(recipe);
        if (graph.Nodes.Count==0) throw new InvalidDataException("模板缺少蓝图节点。");
        // Recipes omit unmodified port defaults. Resolve them against the declared node version.
        var nodes = WorkFormat.Array(recipe,"nodes");
        for (int i=0;i<graph.Nodes.Count;i++)
        {
            var node = graph.Nodes[i];
            var defaults = BlueprintPalette.Create(node.TypeId,node.Id);
            if (node.Version!=defaults.Version) throw new InvalidDataException("模板节点版本不可用。");
            if (nodes[i]!["actor"]==null) node.Actor=defaults.Actor;
            foreach (var pair in defaults.Numbers) node.Numbers.TryAdd(pair.Key,pair.Value);
        }
        return (info,graph);
    }

    private sealed partial class Api : IWorkshopExamples
    {
        public Result<IReadOnlyList<CardTemplate>> ListCardTemplates() => Run(false, () =>
        {
            var list = new List<CardTemplate>();
            foreach (var item in owner.catalog.ResourceStore.Templates())
            {
                var bytes = owner.resources.ReadPublished(item.Identity,access.Runtime);
                if (!bytes.IsSuccess) continue;
                list.Add(ParseTemplate(item,bytes.Value).Info);
            }
            return Result<IReadOnlyList<CardTemplate>>.Success(list.OrderBy(t=>t.Order)
                .ThenBy(t=>t.Reference.Id.ToString(),StringComparer.Ordinal).ToArray());
        });

        public Result<WorkDraft> CopyExample(PublishedResourceRef reference) => Run(false, () =>
        {
            var store=owner.catalog.ResourceStore;
            if (!access.HasLocalPlayer || !store.OwnExample(reference))
                return Result<WorkDraft>.Failure(CoreErrorCode.SourceUnavailable,"需要本机玩家及当前提供者的原件。");
            var item=store.Active(reference.Id);
            if (!item.IsSuccess) return Result<WorkDraft>.Failure(item.Error);
            WorkContent content;
            WorkKind kind;
            if (item.Value.Descriptor.Kind==ResourceKind.CardTemplate)
            {
                var bytes=owner.resources.ReadPublished(reference,access.Runtime);
                if (!bytes.IsSuccess) return Result<WorkDraft>.Failure(bytes.Error);
                var template=ParseTemplate(item.Value,bytes.Value);
                kind=WorkKind.Card;
                content=new WorkContent {Name=template.Info.Name,Blueprint=template.Blueprint,
                    Origin="模板 · "+template.Info.Name};
            }
            else
            {
                var read=owner.Read(reference);
                if (!read.IsSuccess) return Result<WorkDraft>.Failure(read.Error);
                if (!read.Value.Release.CanCopy)
                    return Result<WorkDraft>.Failure(CoreErrorCode.NotAuthorized,"该提供者未开放复制。");
                kind=WorkKind.PixelEmoji;
                content=read.Value.Release.Content;
            }
            string local="w"+Guid.NewGuid().ToString("N");
            return Result<WorkDraft>.Success(new WorkDraft(kind,local,WorkFormat.Id(access.Provider,access.LocalPlayer,kind,local),
                default,content));
        });
    }
}
