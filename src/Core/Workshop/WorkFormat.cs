#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    internal static class WorkFormat
    {
        internal const int MaxBytes = 2 * 1024 * 1024;
        internal const string Prefix = "Works/";
        internal const string HistoryPack = "AuraWorkshop_History";

        internal static bool Example(PublishedResource item) =>
            item.Descriptor.Kind is ResourceKind.PixelEmoji or ResourceKind.CardTemplate &&
            item.Descriptor.PackagePath == "Resources/Workshop/" + item.Identity.Id.LocalId + ".json" &&
            item.Descriptor.Policy == ResourceSyncPolicy.SyncFromHost &&
            !item.Identity.Id.LocalId.StartsWith("work.", StringComparison.Ordinal);

        internal static bool IsWork(PublishedResource item) =>
            (item.Descriptor.Kind == ResourceKind.AuthoredCard || item.Descriptor.Kind == ResourceKind.PixelEmoji) &&
            item.Descriptor.PackagePath == Prefix + item.Identity.Id.LocalId + ".json" &&
            item.Identity.Id.LocalId.StartsWith("work.", StringComparison.Ordinal) && item.Identity.Id.LocalId.Length == 69 &&
            item.Identity.Id.LocalId.Skip(5).All(Uri.IsHexDigit);

        internal static ResourceId Id(ProviderId provider, OwnerRef owner, WorkKind kind, string localId) =>
            new ResourceId(provider, "work." + AtomicFileStore.Key(new JArray(owner.Id, kind.ToString(), localId).ToString(Formatting.None)));

        internal static string NativeCardId(PublishedResourceRef reference) =>
            reference.Id.Provider + "_Workshop_" + AtomicFileStore.Key(reference.ToString());

        internal static string CardIcon(WorkRelease release) => release.Content.Art == null
            ? release.Content.GameIcon : "AuraWorkshop/" + release.Reference.Sha256 + ".png";

        internal static JObject Reference(PublishedResourceRef value) => new JObject
        {
            ["provider"] = value.Id.Provider.Value, ["id"] = value.Id.LocalId,
            ["version"] = value.Version.ToString(), ["sha256"] = value.Sha256
        };

        internal static PublishedResourceRef Reference(JToken value)
        {
            var provider = RequiredText(value, "provider");
            var local = RequiredText(value, "id");
            var version = ParseVersion(RequiredText(value, "version"));
            var digest = RequiredText(value, "sha256");
            if (!CatalogRules.Identifier(provider) || !CatalogRules.Identifier(local) || digest.Length != 64 || !digest.All(Uri.IsHexDigit))
                throw new InvalidDataException("资源身份或摘要损坏。");
            return new PublishedResourceRef(new ResourceId(new ProviderId(provider), local), version, digest);
        }

        internal static Version ParseVersion(string text) =>
            Version.TryParse(text, out var value) && value.Build >= 0 && value.ToString() == text ? value :
                throw new InvalidDataException("作品版本须为完整版本号。");

        internal static JObject WriteContent(WorkContent content, bool canonical = false,bool publication=false,bool localEdit=true)
        {
            if (content.Nodes == null || content.Edges == null || content.Dependencies == null ||
                content.Nodes.Any(n => n == null) || content.Edges.Any(e => e == null) ||
                content.Dependencies.Any(d => d.Version == null))
                throw new InvalidDataException("草稿的节点、边或依赖清单损坏。");
            IEnumerable<WorkNode> nodes = content.Nodes;
            IEnumerable<WorkEdge> edges = content.Edges;
            IEnumerable<PublishedResourceRef> deps = content.Dependencies;
            if (canonical)
            {
                nodes = nodes.OrderBy(n => n.Id, StringComparer.Ordinal);
                edges = edges.OrderBy(e => e.From, StringComparer.Ordinal);
                deps = deps.OrderBy(d => d.ToString(), StringComparer.Ordinal);
            }
            var result = new JObject
            {
                ["name"] = content.Name, ["description"] = content.Description, ["gameIcon"] = content.GameIcon,
                ["cost"] = content.Cost, ["rarity"] = content.Rarity,
                ["nodes"] = new JArray(nodes.Select(Node)),
                ["edges"] = new JArray(edges.Select(e => new JObject { ["from"] = e.From, ["output"] = e.Output, ["to"] = e.To, ["input"] = e.Input })),
                ["dependencies"] = new JArray(deps.Select(Reference))
            };
            if (content.Art != null)
            {
                var image=WriteArt(content.Art);
                if(!publication)image["source"]=content.Art.Source;
                result["art"]=image;
            }
            if (content.Blueprint != null) result["blueprint"] = Graph.BlueprintFormat.Write(content.Blueprint, canonical);
            if(content.Burnout)result["burnout"]=true;
            if(content.Retain)result["retain"]=true;
            if(!string.IsNullOrEmpty(content.Note))result["note"]=content.Note;
            if(publication)
            {
                if(result["blueprint"] is JObject graph)
                {
                    graph.Remove("groups");
                    var releaseNodes=(JArray)graph["nodes"]!;
                    foreach(var node in releaseNodes.OfType<JObject>().ToArray())
                    {
                        if((string?)node["type"]=="node.Note"){node.Remove();continue;}
                        node.Remove("label");node.Remove("group");node.Remove("width");node.Remove("height");
                    }
                }
                return result;
            }
            if(!string.IsNullOrWhiteSpace(content.WorkTitle)) result["title"]=content.WorkTitle;
            if(localEdit)
            {
                if(content.PersonalOnly)result["personalOnly"]=true;
                if(!string.IsNullOrEmpty(content.PersonalNote))result["private"]=content.PersonalNote;
                if(!string.IsNullOrEmpty(content.Origin))result["origin"]=content.Origin;
            }
            if (content.UseCustomDescription && string.IsNullOrWhiteSpace(content.Description)) result["editingDescription"] = true;
            if (localEdit)
            {
                if (!content.UseCustomDescription && !string.IsNullOrEmpty(content.CustomDescription))
                    result["inactiveDescription"] = content.CustomDescription;
                if (!string.IsNullOrEmpty(content.ReviewedEffects)) result["reviewedEffects"] = content.ReviewedEffects;
            }
            if(content.ImportReview==null||content.ImportReview.Count>2048||content.ImportReview.Any(s=>s==null||s.Length>4096))
                throw new InvalidDataException("作品修订说明损坏或过长。");
            if(localEdit&&content.ImportReview.Count>0)result["importReview"]=new JArray(content.ImportReview);
            if(content.OriginalReferences==null||content.OriginalReferences.Count>2048||content.OriginalReferences.Any(r=>r==null))
                throw new InvalidDataException("作品参考清单无效。");
            if(content.OriginalReferences.Count!=0)
                result["originalReferences"]=new JArray(content.OriginalReferences.Select(r=>new JObject{
                    ["kind"]=r.Kind,["id"]=r.Id,["ownerId"]=r.OwnerId,["ownerName"]=r.OwnerName,["name"]=r.Name,["observedVersion"]=r.ObservedVersion}));
            return result;
        }
        private static JObject WriteArt(PixelArt art)
        {
            if(art.Frames==null||art.Frames.Any(f=>f==null||f.Rgba==null)||art.Frames.Sum(f=>(long)f.Rgba.Length)>MaxBytes)
                throw new InvalidDataException("像素帧无效或超过作品大小上限。");
            var body=new JObject{["width"]=art.Width,["height"]=art.Height,
                ["frames"]=new JArray(art.Frames.Select(f=>new JObject{["durationMs"]=f.DurationMs,["rgba"]=Convert.ToBase64String(f.Rgba)}))};
            if(art.PlayOnce)body["playOnce"]=true;
            return body;
        }

        internal static JObject Node(WorkNode n)
        {
            var result = new JObject
            {
                ["id"] = n.Id, ["kind"] = n.Kind.ToString(), ["target"] = n.Target.ToString(),
                ["amount"] = n.Amount, ["scheme"] = n.Scheme, ["schemeVersion"] = n.SchemeVersion
            };
            if (n.Trigger != WorkTrigger.Use) result["trigger"] = n.Trigger.ToString();
            return result;
        }

        internal static WorkNode Node(JToken n)
        {
            var kind = EnumValue<WorkNodeKind>(n, "kind");
            return new WorkNode
            {
                Id = RequiredText(n, "id"), Kind = kind,
                Trigger = n["trigger"] == null ? WorkTrigger.Use : EnumValue<WorkTrigger>(n, "trigger"),
                Target = kind == WorkNodeKind.Start || kind == WorkNodeKind.Named ? SimulationTarget.Selected : EnumValue<SimulationTarget>(n, "target"),
                Amount = kind == WorkNodeKind.Start || kind == WorkNodeKind.Named ? 1 : Integer(n, "amount"),
                Scheme = kind == WorkNodeKind.Named ? RequiredText(n, "scheme") : "",
                SchemeVersion = kind == WorkNodeKind.Named ? RequiredText(n, "schemeVersion") : ""
            };
        }

        internal static WorkContent ReadContent(JToken body, WorkKind kind)
        {
            if (body is not JObject) throw new InvalidDataException("作品缺少内容。");
            var content = new WorkContent { Name = RequiredText(body, "name") };
            if (kind == WorkKind.Card)
            {
                content.WorkTitle=OptionalText(body,"title","");
                content.Origin=OptionalText(body,"origin","");
                content.PersonalNote=OptionalText(body,"private","");
                content.PersonalOnly=Flag(body,"personalOnly");
                if(content.WorkTitle.Length>100||content.WorkTitle.Any(char.IsControl)||content.PersonalNote.Length>1024||content.Origin.Length>512)
                    throw new InvalidDataException("作品名、来源或个人备注超出范围。");
                content.Description = RequiredText(body, "description");
                if (Flag(body, "editingDescription")) content.UseCustomDescription = true;
                if (!content.UseCustomDescription) content.CustomDescription = OptionalText(body, "inactiveDescription", "");
                content.ReviewedEffects = OptionalText(body, "reviewedEffects", "");
                if (content.ReviewedEffects.Length != 0 &&
                    (content.ReviewedEffects.Length != 64 || !content.ReviewedEffects.All(Uri.IsHexDigit)))
                    throw new InvalidDataException("卡牌说明的复核记录损坏。");
                content.GameIcon = RequiredText(body, "gameIcon");
                content.Cost = Integer(body, "cost");
                content.Burnout=Flag(body,"burnout");content.Retain=Flag(body,"retain");content.Note=OptionalText(body,"note","");
                if(body["importReview"]!=null)content.ImportReview=Array(body,"importReview").Select(t=>t.Type==JTokenType.String?t.Value<string>()!:throw new InvalidDataException("作品修订说明含非文本。")).ToList();
                if(body["originalReferences"]!=null)
                {
                    var seen=new HashSet<(string,string)>();
                    foreach(var value in Array(body,"originalReferences"))
                    {
                        var r=new OriginalWorkReference{Kind=RequiredText(value,"kind"),Id=RequiredText(value,"id"),
                            OwnerId=RequiredText(value,"ownerId"),OwnerName=RequiredText(value,"ownerName"),
                            Name=RequiredText(value,"name"),ObservedVersion=RequiredText(value,"observedVersion")};
                        if(seen.Count>=2048||r.Kind!="PublishedStatus"||string.IsNullOrWhiteSpace(r.Id)||
                            r.Id.Length>500||r.Name.Length>500||r.OwnerId.Length>200||r.OwnerName.Length>500||r.ObservedVersion.Length>256||
                            !seen.Add((r.Kind,r.Id)))throw new InvalidDataException("作品参考记录损坏。");
                        content.OriginalReferences.Add(r);
                    }
                }
                content.Rarity = Integer(body, "rarity");
                content.Nodes = Array(body, "nodes").Select(Node).ToList();
                content.Edges = Array(body, "edges").Select(e => new WorkEdge
                {
                    From = RequiredText(e, "from"), To = RequiredText(e, "to"),
                    Output = RequiredText(e, "output"), Input = RequiredText(e, "input")
                }).ToList();
                if (body["blueprint"] is JToken graph) content.Blueprint = Graph.BlueprintFormat.Read(graph);
            }
            if (body["dependencies"] != null) content.Dependencies = Array(body, "dependencies").Select(Reference).ToList();
            if (body["art"] is JToken art)content.Art=ReadArt(art);
            return content;
        }
        private static PixelArt ReadArt(JToken art)=>new PixelArt
        {
            Source=OptionalText(art,"source","unknown"),Width=Integer(art,"width"),Height=Integer(art,"height"),PlayOnce=Flag(art,"playOnce"),
            Frames=Array(art,"frames").Select(f=>new PixelFrame
            {DurationMs=f["durationMs"]==null?150:Integer(f,"durationMs"),Rgba=Convert.FromBase64String(RequiredText(f,"rgba"))}).ToList()
        };

        internal static byte[] Encode(JObject json)
        {
            var bytes = AtomicFileStore.Utf8(json.ToString(Formatting.None));
            if (bytes.Length > MaxBytes) throw new InvalidDataException("单份作品超过 2 MiB。");
            return bytes;
        }

        internal static JObject Decode(byte[] bytes)
        {
            if (bytes.Length > MaxBytes) throw new InvalidDataException("单份作品超过 2 MiB。");
            return OperationJournal.Parse(new UTF8Encoding(false, true).GetString(bytes)) as JObject ??
                throw new InvalidDataException("作品必须为对象。");
        }

        internal static JArray Array(JToken parent, string key) => parent[key] as JArray ?? throw new InvalidDataException("缺少数组 " + key);
        internal static int Integer(JToken parent, string key) => parent[key]?.Type == JTokenType.Integer ?
            checked((int)parent[key]!) : throw new InvalidDataException("缺少整数字段 " + key);
        internal static string RequiredText(JToken parent, string key) => parent[key]?.Type == JTokenType.String ?
            (string)parent[key]! : throw new InvalidDataException("缺少文本字段 " + key);
        private static string OptionalText(JToken parent, string key, string fallback) => parent[key] == null ? fallback : RequiredText(parent, key);
        private static bool Flag(JToken parent,string field)=>parent[field]==null?false:parent[field]!.Type==JTokenType.Boolean?(bool)parent[field]!:throw new InvalidDataException("作品标签损坏 "+field);
        internal static T EnumValue<T>(JToken parent, string key) where T : struct, Enum
        {
            string text = RequiredText(parent, key);
            return Enum.TryParse<T>(text, out var value) && value.ToString() == text && Enum.IsDefined(typeof(T), value) ? value :
                throw new InvalidDataException("无效的 " + key + " 值 " + text);
        }
    }
}
