using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopBlueprintImportChecks
{
    internal static void Run(string root)
    {
        using (var context = new WorkshopContext(root))
        {
            var palette = (IWorkshopBlueprintApi)context.Api;
            var draft = Take(context.Api.OpenDraft(WorkKind.Card, "original", true));
            var hit = Take(palette.CreateNode("effect.Damage", "hit"));
            hit.Numbers["a"] = new WorkOperand { Filled = true, Value = 5 };
            var note = Take(palette.CreateNode("node.Note", "note"));
            note.X = -1_000_000;
            note.Y = 1_000_000;
            note.NoteWidth = 180;
            note.NoteHeight = 1400;
            draft.Content.Nodes.Clear();
            draft.Content.Blueprint = new WorkBlueprint
            {
                Nodes = { Take(palette.CreateNode("entry.Use", "use")), hit, note },
                Groups = { new WorkBlueprintGroup { Id = "one", Name = "注释" } }
            };
            var workspace = Take(context.History.OpenEditor(draft));
            var original = File.ReadAllBytes(Take(context.Exchange.ExportDraft(draft)));
            void Reject(string reason, Action<JToken> corrupt)
            {
                var envelope = JObject.Parse(AtomicFileStore.ReadUtf8(original));
                var body = (JObject)envelope["content"]!;
                corrupt(body["blueprint"]!);
                // Keep the envelope valid so the read reaches the canvas checks.
                envelope["sha256"] = AtomicFileStore.Digest(WorkFormat.Encode(body));
                byte[] bytes = WorkFormat.Encode(envelope);
                var file = Take(context.Exchange.InspectWorkFile(bytes));
                Check(file.Rows.Single().Issue.Contains(reason, StringComparison.Ordinal) &&
                    context.Exchange.ImportWork(file, 0, "incoming").Error.Code == CoreErrorCode.InvalidInput &&
                    File.ReadAllBytes(Take(context.Exchange.ExportOriginal(file))).SequenceEqual(bytes),
                    "损坏的蓝图可导出原件，拒绝导入并说明原因 " + reason);
            }
            Reject("节点标识", g => g["nodes"]![0]!["id"] = "");
            Reject("节点标识", g => g["nodes"]![1]!["id"] = "use");
            Reject("节点位置", g => g["nodes"]![2]!["x"] = -1_000_001);
            Reject("节点位置", g => g["nodes"]![2]!["y"] = 1_000_001);
            Reject("注释尺寸", g => g["nodes"]![2]!["width"] = 179);
            Reject("注释尺寸", g => g["nodes"]![2]!["height"] = 1401);
            Reject("分组标识", g => g["groups"]![0]!["id"] = " ");
            Reject("分组标识", g => ((JArray)g["groups"]!).Add(g["groups"]![0]!.DeepClone()));
            Reject("连线", g => ((JArray)g["edges"]!).Add(JValue.CreateNull()));

            hit.Id = "use";
            var other = Take(context.Api.OpenDraft(WorkKind.Card, "invalid", true));
            other.Content.Nodes.Clear();
            other.Content.Blueprint = draft.Content.Blueprint;
            Check(!context.History.RecordEdit(workspace, draft.Content, workspace.View).IsSuccess &&
                !context.Api.SaveDraft(draft).IsSuccess && !context.History.OpenEditor(other).IsSuccess &&
                Take(context.Api.ListDrafts(WorkKind.Card)).Count == 0,
                "损坏的编辑不能写入工作区、保存或新增草稿");
            var resumed = Take(context.History.ResumeLastEditor(WorkKind.Card))!;
            Check(resumed.Revision.Equals(workspace.Revision) && resumed.Draft.Content.Blueprint!.Nodes[1].Id == "hit",
                "导入和写入失败不污染上次编辑");

            var selection = Take(context.Exchange.InspectWorkFile(original));
            var incoming = Take(context.Exchange.ImportWork(selection, 0, "incoming"));
            Check(Take(context.Api.ValidateDraft(incoming)).Any(d => d.Path.StartsWith("blueprint.", StringComparison.Ordinal)) &&
                !context.Api.PublishDraft(incoming, new Version(1, 0, 0)).IsSuccess,
                "坐标和注释尺寸在边界上且尚未连线的草稿允许导入，保留业务诊断并阻止发布");
            var editor = Take(context.History.OpenEditor(incoming));
            editor.Draft.Content.Blueprint!.Edges.Add(new WorkEdge { From = "use", To = "hit" });
            var edited = Take(context.History.RecordEdit(editor, editor.Draft.Content, editor.View));
            var saved = Take(context.History.SaveEditor(edited, edited.View));
            Check(Take(context.Api.ValidateDraft(saved.Draft)).Count == 0 &&
                File.ReadAllBytes(Take(context.Exchange.ExportImportedOriginal(saved.Draft))).SequenceEqual(original),
                "补齐连线后可保存并通过诊断，仍保留最初导入的原件");
        }
        using var reopened = new WorkshopContext(root);
        var restored = Take(reopened.History.ResumeLastEditor(WorkKind.Card))!;
        Check(restored.Draft.LocalId == "incoming" && restored.Draft.Content.Blueprint!.Edges.Single().To == "hit",
            "重启后恢复修复过的蓝图和工作区");
    }
}
