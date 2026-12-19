using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api
    {
        private const int FragmentCount = 128;
        private const int FragmentBytes = 4 * 1024 * 1024;

        // This document never becomes part of a draft, publication, craft or shared resource.
        private Result<WorkshopFiles.Document> OpenFragments(bool write, bool create = false)
        {
            if (!access.HasLocalPlayer)
                return Result<WorkshopFiles.Document>.Failure(CoreErrorCode.NotAuthorized, "请先选择本机作者档案。");
            var initial = create ? new JObject
            {
                ["version"] = 1, ["owner"] = access.LocalPlayer.Id, ["provider"] = access.Provider.Value, ["items"] = new JArray()
            } : null;
            return owner.files.Open(WorkshopFiles.Fragments, RecentKey(WorkKind.Card), write, initial);
        }

        private static bool ValidName(string name) => name != null && !string.IsNullOrWhiteSpace(name) &&
            name.Length <= IWorkshopBlueprintEditingApi.MaxFragmentNameLength && !name.Any(char.IsControl);

        private List<WorkSavedFragment> ReadFragments(WorkshopFiles.Document file)
        {
            var data = file.Data;
            if (WorkFormat.Integer(data, "version") != 1 || WorkFormat.RequiredText(data, "owner") != access.LocalPlayer.Id ||
                WorkFormat.RequiredText(data, "provider") != access.Provider.Value)
                throw new InvalidDataException("个人片段库的版本、作者或提供者不匹配，已保留原件。");
            var rows = WorkFormat.Array(data, "items");
            if (rows.Count > FragmentCount) throw new InvalidDataException("个人片段库已超出容量。");
            var result = new List<WorkSavedFragment>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int bytes = 0;
            foreach (var row in rows)
            {
                if (row is not JObject) throw new InvalidDataException("个人片段记录损坏，已保留原件。");
                string id = WorkFormat.RequiredText(row, "id");
                string name = WorkFormat.RequiredText(row, "name");
                string text = WorkFormat.RequiredText(row, "fragment");
                int count = WorkFormat.Integer(row, "nodes");
                if (!Guid.TryParseExact(id, "N", out _) || !seen.Add(id) || !ValidName(name) || count is <= 0 or > 1024 ||
                    text.Length > Aura.Core.Api.Presentation.ViewDiagram.MaxClipboardCharacters ||
                    (bytes += AtomicFileStore.Utf8(text).Length) > FragmentBytes ||
                    WorkFormat.RequiredText(row, "digest") != FragmentDigest(id, name, count, text))
                    throw new InvalidDataException("个人片段身份、内容或容量异常，已保留原件。");
                result.Add(new WorkSavedFragment(id, name, count, text));
            }
            return result;
        }

        private static string FragmentDigest(string id, string name, int count, string text) =>
            AtomicFileStore.Key(new JArray(id, name, count, text).ToString(Newtonsoft.Json.Formatting.None));

        public Result<IReadOnlyList<WorkSavedFragment>> ListFragments() => Run(false, () =>
        {
            var opened = OpenFragments(false);
            if (!opened.IsSuccess) return WorkshopFiles.Missing(opened.Error)
                ? Result<IReadOnlyList<WorkSavedFragment>>.Success(Array.Empty<WorkSavedFragment>())
                : Result<IReadOnlyList<WorkSavedFragment>>.Failure(opened.Error);
            using var file = opened.Value;
            return Result<IReadOnlyList<WorkSavedFragment>>.Success(ReadFragments(file).AsReadOnly());
        });

        public Result<WorkSavedFragment> SaveFragment(WorkDraft draft, IReadOnlyCollection<string> selected, string name) => Run(true, () =>
        {
            if (name == null || name.Any(char.IsControl) || !ValidName(name.Trim()))
                return Result<WorkSavedFragment>.Failure(CoreErrorCode.InvalidInput, "请输入 1 至 64 个字符的片段名称，不可包含控制字符。");
            name = name.Trim();
            var copy = CopyNodes(draft, selected);
            if (!copy.IsSuccess) return Result<WorkSavedFragment>.Failure(copy.Error);
            return StoreFragment(name,copy.Value);
        });

        public Result<WorkSavedFragment> ImportFragment(string name,string fragment)=>Run(true,()=>StoreFragment(name,fragment));
        private Result<WorkSavedFragment> StoreFragment(string name,string text)
        {
            if(!ValidName(name))return Result<WorkSavedFragment>.Failure(CoreErrorCode.InvalidInput,"请填写有效片段名。");
            var checkedCopy = ReadFragment(text);
            if (!checkedCopy.IsSuccess) return Result<WorkSavedFragment>.Failure(checkedCopy.Error);
            var opened = OpenFragments(true, true);
            if (!opened.IsSuccess) return Result<WorkSavedFragment>.Failure(opened.Error);
            using var file = opened.Value;
            var items = ReadFragments(file);
            var duplicate = items.FirstOrDefault(item => item.Name == name && item.Fragment == text);
            if (duplicate != null) return Result<WorkSavedFragment>.Success(duplicate);
            if (items.Count >= FragmentCount || items.Sum(item => AtomicFileStore.Utf8(item.Fragment).Length) +
                AtomicFileStore.Utf8(text).Length > FragmentBytes)
                return Result<WorkSavedFragment>.Failure(CoreErrorCode.InvalidInput, "个人片段库最多保存 128 个片段，总计 4 MiB。");
            string id = Guid.NewGuid().ToString("N");
            int count = checkedCopy.Value.Nodes.Count;
            WorkFormat.Array(file.Data, "items").Insert(0, new JObject
            {
                ["id"] = id, ["name"] = name, ["nodes"] = count, ["fragment"] = text,
                ["digest"] = FragmentDigest(id, name, count, text)
            });
            var saved = owner.files.Commit("SaveFragment", file);
            return saved.IsSuccess ? Result<WorkSavedFragment>.Success(new WorkSavedFragment(id, name, count, text))
                : Result<WorkSavedFragment>.Failure(saved.Error);
        }

        public Result<Unit> DeleteFragment(string id) => Run(true, () =>
        {
            if (!Guid.TryParseExact(id, "N", out _))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "请选择个人片段。");
            var opened = OpenFragments(true);
            if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
            using var file = opened.Value;
            int index = ReadFragments(file).FindIndex(item => item.Id == id);
            if (index < 0) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "此片段已从个人片段库移除。");
            WorkFormat.Array(file.Data, "items").RemoveAt(index);
            return owner.files.Commit("DeleteFragment", file);
        });
    }
}
