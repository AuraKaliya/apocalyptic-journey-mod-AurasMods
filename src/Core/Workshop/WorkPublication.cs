#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    internal sealed class WorkPublication
    {
        internal readonly PublishedResource Item;
        internal readonly byte[] Bytes;
        internal readonly WorkRelease Release;
        internal readonly WorkCompilation Program;
        private WorkPublication(PublishedResource item, byte[] bytes, WorkRelease release, WorkCompilation program)
        { Item = item; Bytes = bytes; Release = release; Program = program; }

        internal static Result<WorkPublication> Prepare(WorkDraft saved, Version version, Version providerVersion,
            Func<string, string, IReadOnlyList<WorkNode>?> lookup, Func<PublishedResourceRef, Result<PublishedResource>> resolve,
            Func<string, string?>? statusSource = null)
        {
            var schemes = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
            IReadOnlyList<WorkNode>? Freeze(string scheme, string revision)
            {
                var effects = lookup(scheme, revision);
                if (effects != null) schemes[scheme + "@" + revision] = new JArray(effects.Select(WorkFormat.Node));
                return effects;
            }
            var program = WorkCompiler.Compile(saved.Kind, saved.Content, Freeze, resolve, statusSource);
            if (program.Diagnostics.Count > 0) return Invalid(program.Diagnostics[0]);
            var envelope = new JObject
            {
                ["schema"] = saved.Content.Burnout||saved.Content.Retain||saved.Content.Note.Length>0 ? 4 : saved.Content.Blueprint != null ? 3 : saved.Content.Nodes.Any(n => n.Trigger != WorkTrigger.Use) ? 2 : 1,
                ["provider"] = saved.Resource.Provider.Value, ["id"] = saved.Resource.LocalId,
                ["kind"] = saved.Kind.ToString(), ["version"] = version.ToString(), ["content"] = WorkFormat.WriteContent(saved.Content, true, true),
                ["schemes"] = new JObject(schemes.Select(p => new JProperty(p.Key, p.Value)))
            };
            if (program.Blueprint != null)
                envelope["statusSources"] = new JObject(program.Blueprint.BuffReferences.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JProperty(p.Key, p.Value)));
            byte[] bytes = WorkFormat.Encode(envelope);
            var reference = new PublishedResourceRef(saved.Resource, version, AtomicFileStore.Digest(bytes));
            var descriptor = new ResourceDescriptor(saved.Resource.LocalId, saved.Kind == WorkKind.Card ? ResourceKind.AuthoredCard : ResourceKind.PixelEmoji,
                version, WorkFormat.Prefix + saved.Resource.LocalId + ".json", reference.Sha256, ResourceSyncPolicy.SyncFromAllMembers,
                saved.Content.Dependencies.OrderBy(d => d.ToString(), StringComparer.Ordinal));
            var item = new PublishedResource(reference, descriptor, bytes.LongLength, providerVersion);
            return Result<WorkPublication>.Success(new WorkPublication(item, bytes,
                new WorkRelease(reference, saved.Kind, WorkFormat.ReadContent(envelope["content"]!,saved.Kind), saved.Kind == WorkKind.Card ? WorkFormat.NativeCardId(reference) : null), program));
        }

        internal static Result<WorkPublication> Read(PublishedResource item, byte[] bytes, Func<PublishedResourceRef, Result<PublishedResource>> resolve,
            Func<string, string?>? statusSource = null)
        {
            if (!WorkFormat.IsWork(item) || item.ByteLength != bytes.LongLength || AtomicFileStore.Digest(bytes) != item.Identity.Sha256 ||
                item.Descriptor.Policy != ResourceSyncPolicy.SyncFromAllMembers)
                throw new InvalidDataException("作品的发布身份、同步策略或内容摘要不一致。");
            var data = WorkFormat.Decode(bytes);
            int schema = WorkFormat.Integer(data, "schema");
            if (schema is not (1 or 2 or 3 or 4))
                return Result<WorkPublication>.Failure(CoreErrorCode.UnsupportedVersion, "无法解析该作品的结构 " + item.Identity);
            var kind = WorkFormat.EnumValue<WorkKind>(data, "kind");
            if (WorkFormat.RequiredText(data, "provider") != item.Identity.Id.Provider.Value ||
                WorkFormat.RequiredText(data, "id") != item.Identity.Id.LocalId || WorkFormat.ParseVersion(WorkFormat.RequiredText(data, "version")) != item.Identity.Version ||
                (kind == WorkKind.Card) != (item.Descriptor.Kind == ResourceKind.AuthoredCard))
                throw new InvalidDataException("原件身份与资源清单不一致 " + item.Identity);
            var content = WorkFormat.ReadContent(data["content"]!, kind);
            ValidateShape(schema,content,data);
            if (!content.Dependencies.SequenceEqual(item.Descriptor.Dependencies)) throw new InvalidDataException("作品依赖与同步清单不一致。");
            var frozen = data["schemes"] as JObject;
            if (data["schemes"] != null && frozen == null) throw new InvalidDataException("具名方案清单损坏。");
            IReadOnlyList<WorkNode>? Each(string key, string version)
            {
                if (frozen?[key + "@" + version] is not JArray nodes || nodes.Count > WorkCompiler.EffectBudget) return null;
                var effects = nodes.Select(WorkFormat.Node).ToArray();
                return effects.Length > 0 && effects.All(WorkCompiler.BuiltIn) ? effects : null;
            }
            JObject? originalStatuses = data["statusSources"] as JObject;
            string? OriginalStatus(string id)
            {
                var signed = originalStatuses?[id];
                string? current = statusSource?.Invoke(id);
                return signed?.Type == JTokenType.String && current != null && current == (string?)signed ? current : null;
            }
            var program = WorkCompiler.Compile(kind, content, Each, resolve, OriginalStatus);
            if (program.Diagnostics.Count > 0)
                return Result<WorkPublication>.Failure(new CoreError(CoreErrorCode.SourceUnavailable, program.Diagnostics[0].Message,
                    program.Diagnostics[0].Path, null, new[] { item.Identity.ToString() }));
            if (program.Blueprint != null && originalStatuses!.Count != program.Blueprint.BuffReferences.Count)
                throw new InvalidDataException("蓝图状态清单和实际引用不一致。");
            return Result<WorkPublication>.Success(new WorkPublication(item, bytes,
                new WorkRelease(item.Identity, kind, content, kind == WorkKind.Card ? WorkFormat.NativeCardId(item.Identity) : null), program));
        }

        internal static void ValidateShape(int schema,WorkContent content,JObject data)
        {
            if (schema<4 && ((schema==3)!=(content.Blueprint!=null)||content.Burnout||content.Retain||content.Note.Length!=0||content.ImportReview.Count>0))
                throw new InvalidDataException("发行格式与节点图或原卡元数据不一致。");
            if (schema==1&&content.Nodes.Any(n=>n.Trigger!=WorkTrigger.Use))throw new InvalidDataException("作品的触发入口超出该格式版本。");
            if(content.Blueprint!=null&&data["statusSources"] is not JObject)throw new InvalidDataException("蓝图缺少当时发布的状态来源清单。");
            if(data["schemes"]!=null&&data["schemes"] is not JObject)throw new InvalidDataException("具名方案清单损坏。");
        }

        private static Result<WorkPublication> Invalid(WorkDiagnostic d) =>
            Result<WorkPublication>.Failure(new CoreError(CoreErrorCode.InvalidInput, d.Message, d.Path, null, null));
    }
}
