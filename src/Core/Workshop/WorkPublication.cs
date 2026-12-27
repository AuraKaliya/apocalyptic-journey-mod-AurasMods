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
        internal const int Schema = 4;
        internal readonly PublishedResource Item;
        internal readonly byte[] Bytes;
        internal readonly WorkRelease Release;
        internal readonly WorkCompilation Program;
        private WorkPublication(PublishedResource item, byte[] bytes, WorkRelease release, WorkCompilation program)
        { Item = item; Bytes = bytes; Release = release; Program = program; }

        internal static Result<WorkPublication> Prepare(WorkDraft saved, Version version, Version providerVersion,
            Func<string, string, IReadOnlyList<WorkNode>?> lookup, Func<PublishedResourceRef, Result<PublishedResource>> resolve,
            Func<string, string?>? statusSource = null, Func<string, string?>? statusName = null, CardPublication? policy=null)
        {
            var schemes = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
            IReadOnlyList<WorkNode>? Freeze(string scheme, string revision)
            {
                var effects = lookup(scheme, revision);
                if (effects != null) schemes[scheme + "@" + revision] = new JArray(effects.Select(WorkFormat.Node));
                return effects;
            }
            var program = WorkCompiler.Compile(saved.Kind, saved.Content, Freeze, resolve, statusSource, statusName);
            if (program.Diagnostics.Count > 0) return Invalid(program.Diagnostics[0]);
            var envelope = new JObject
            {
                ["schema"] = Schema,
                ["provider"] = saved.Resource.Provider.Value, ["id"] = saved.Resource.LocalId,
                ["kind"] = saved.Kind.ToString(), ["version"] = version.ToString(), ["content"] = WorkFormat.WriteContent(saved.Content, true, true),
                ["schemes"] = new JObject(schemes.Select(p => new JProperty(p.Key, p.Value)))
            };
            if (policy!=null && saved.Kind==WorkKind.Card)
            {
                envelope["policy"]=WritePolicy(policy);
                envelope["title"]=saved.Content.WorkTitle;
            }
            if (program.Blueprint != null)
            {
                var live=program.Blueprint.ExecutedNodes;
                var payload=envelope["content"]!["blueprint"]!;
                foreach(var node in payload["nodes"]!.OfType<JObject>().ToArray())
                    if(!live.Contains((string)node["id"]!))node.Remove();
                foreach(var edge in payload["edges"]!.OfType<JObject>().ToArray())
                {
                    edge.Remove("waypoints");
                    if(!live.Contains((string)edge["from"]!)||!live.Contains((string)edge["to"]!))edge.Remove();
                }
                envelope["content"]!["description"] = program.Blueprint.Description;
                envelope["statusSources"] = new JObject(program.Blueprint.BuffReferences.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JProperty(p.Key, p.Value)));
            }
            byte[] bytes = WorkFormat.Encode(envelope);
            var reference = new PublishedResourceRef(saved.Resource, version, AtomicFileStore.Digest(bytes));
            var descriptor = new ResourceDescriptor(saved.Resource.LocalId, saved.Kind == WorkKind.Card ? ResourceKind.AuthoredCard : ResourceKind.PixelEmoji,
                version, WorkFormat.Prefix + saved.Resource.LocalId + ".json", reference.Sha256, ResourceSyncPolicy.SyncFromAllMembers,
                saved.Content.Dependencies.OrderBy(d => d.ToString(), StringComparer.Ordinal));
            var item = new PublishedResource(reference, descriptor, bytes.LongLength, providerVersion);
            return Result<WorkPublication>.Success(new WorkPublication(item, bytes,
                new WorkRelease(reference, saved.Kind, WorkFormat.ReadContent(envelope["content"]!,saved.Kind), saved.Kind == WorkKind.Card ? WorkFormat.NativeCardId(reference) : null,policy,program.GeneratedText), program));
        }

        internal static Result<WorkPublication> Read(PublishedResource item, byte[] bytes, Func<PublishedResourceRef, Result<PublishedResource>> resolve,
            Func<string, string?>? statusSource = null)
        {
            bool example = WorkFormat.Example(item) && item.Descriptor.Kind == ResourceKind.PixelEmoji;
            if ((!example && (!WorkFormat.IsWork(item) || item.Descriptor.Policy != ResourceSyncPolicy.SyncFromAllMembers)) ||
                item.ByteLength != bytes.LongLength || AtomicFileStore.Digest(bytes) != item.Identity.Sha256)
                throw new InvalidDataException("作品的发布身份、同步策略或内容摘要不一致。");
            var data = WorkFormat.Decode(bytes);
            int schema = WorkFormat.Integer(data, "schema");
            if (schema != Schema)
                return Result<WorkPublication>.Failure(CoreErrorCode.UnsupportedVersion, "无法解析该作品的结构 " + item.Identity);
            var kind = WorkFormat.EnumValue<WorkKind>(data, "kind");
            if (WorkFormat.RequiredText(data, "provider") != item.Identity.Id.Provider.Value ||
                WorkFormat.RequiredText(data, "id") != item.Identity.Id.LocalId || WorkFormat.ParseVersion(WorkFormat.RequiredText(data, "version")) != item.Identity.Version ||
                (kind == WorkKind.Card) != (item.Descriptor.Kind == ResourceKind.AuthoredCard))
                throw new InvalidDataException("原件身份与资源清单不一致 " + item.Identity);
            if (example && (data["copy"]?.Type != JTokenType.Boolean || data["policy"] != null))
                throw new InvalidDataException("提供者表情需要明确的复制权限。");
            var content = WorkFormat.ReadContent(data["content"]!, kind);
            if(data["title"]!=null)content.WorkTitle=WorkFormat.RequiredText(data,"title");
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
                new WorkRelease(item.Identity, kind, content, kind == WorkKind.Card ? WorkFormat.NativeCardId(item.Identity) : null,ReadPolicy(data),program.GeneratedText)
                { ProviderExample=example, CanCopy=example && (bool)data["copy"]! }, program));
        }

        internal static JObject WritePolicy(CardPublication policy)
        {
            if(policy.Signature==null||policy.Signature.Length>32||policy.Signature.Any(char.IsControl)||policy.Signature.IndexOfAny(new[]{'<','>'})>=0)
                throw new InvalidDataException("公开署名最多 32 字，不可包含控制字符和标记。");
            if(!Enum.IsDefined(typeof(CardPermission),policy.Permission)||policy.Notes==null||policy.Notes.Length>512)
                throw new InvalidDataException("发布权限无效或发布说明超过 512 字。");
            var data=new JObject{["permission"]=policy.Permission.ToString(),["pool"]=policy.InPool,["notes"]=policy.Notes};
            if(policy.Signature.Length>0)data["signature"]=policy.Signature;
            return data;
        }
        internal static CardPublication ReadPolicy(JToken envelope)
        {
            if(envelope["policy"]==null)return new CardPublication();
            if(envelope["policy"] is not JObject data||data["pool"]?.Type!=JTokenType.Boolean)
                throw new InvalidDataException("发布设置损坏。");
            var result=new CardPublication(WorkFormat.EnumValue<CardPermission>(data,"permission"),(bool)data["pool"]!,WorkFormat.RequiredText(data,"notes"),
                data["signature"]==null?"":WorkFormat.RequiredText(data,"signature"));
            WritePolicy(result);
            return result;
        }

        internal static void ValidateShape(int schema,WorkContent content,JObject data)
        {
            if (schema != Schema) throw new InvalidDataException("不支持此作品格式版本。");
            if (content.Blueprint != null && (data["statusSources"] is not JObject || string.IsNullOrWhiteSpace(content.Description)))
                throw new InvalidDataException("蓝图缺少当时发布的状态来源清单或卡面说明。");
            if(data["schemes"]!=null&&data["schemes"] is not JObject)throw new InvalidDataException("具名方案清单损坏。");
        }

        private static Result<WorkPublication> Invalid(WorkDiagnostic d) =>
            Result<WorkPublication>.Failure(new CoreError(CoreErrorCode.InvalidInput, d.Message, d.Path, null, null));
    }
}
