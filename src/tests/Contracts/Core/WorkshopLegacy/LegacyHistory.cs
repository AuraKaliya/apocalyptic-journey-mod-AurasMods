#nullable enable
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.LegacyEditor;
using Aura.Foundation.Storage;
using AuraTools.Presentation;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Aura.Product.Tests.Checks;

namespace Aura.Product.Tests;

internal static partial class LegacyWorkshopChecks
{
    private static WorkEditSession Resume(WorkshopContext c) =>
        Take(c.History.ResumeLastEditor(WorkKind.Card)) ?? throw new InvalidDataException("重开后未找到本人工作区。");

    private static void StartHistory(WorkshopContext c,byte[] editor,byte[] library)
    {
        var file=LegacyEditorFile.Read(Source("CustomCardEditor"),c.Author,CancellationToken.None);
        var current=file.Current ?? throw new InvalidDataException("缺少当前编辑原稿。");
        var baseline=file.Baseline ?? throw new InvalidDataException("缺少保存基准。");
        Check(file.Author.Equals(c.Author) && file.SourceRevision==1 && file.OriginalRevision==1 && file.OriginalId=="amber_pick" &&
              file.SourceSha256==AtomicFileStore.Digest(editor),"原件的模块写入修订与本次本机作者分别绑定");
        Check(baseline.Cost==1 && current.Cost==2 && file.Undo.Single().Cost==1 && file.Redo.Single().Cost==3 &&
              current.Retain && current.Burnout && Graph(current).Groups.Single().Collapsed &&
              !Graph(baseline).Groups.Single().Collapsed && Pixel(current,63,0,98,169,209,255) &&
              Pixel(baseline,63,0,0,0,0,0),"六段原始记录同时还原价格、卡面、原标签、折叠表和两栈");
        var view=LegacyEditorImportView.From(file);
        Check(view.Page=="Graph" && view.Selected.SequenceEqual(new[]{"pick","guard"}) && view.Fields["graph.selected"]=="pick" &&
              view.Fields["diagram.x"]=="-48" && view.Fields["diagram.y"]=="-96" && view.Fields["diagram.scale"]=="0.5" &&
              view.Fields["art.tool"]=="Fill" && view.Fields["art.brush"]=="B82E35FF" && view.Fields["legacy.input.cost"]=="12?" &&
              view.Fields["legacy.source.sha256"]==file.SourceSha256 && view.Fields["legacy.pixel.grid"]=="False",
              "真实界面映射按负平移除以缩放还原视口，待提交值不替换费用");
        var archive=new WorkEditArchive(current,baseline,file.Undo,file.Redo,view);
        Check(!c.History.ImportEditor(Take(c.Api.OpenDraft(WorkKind.Card,"imported")),archive).IsSuccess,
            "同名已存在的正式草稿不能被旧编辑记录替换");
        var fresh=Take(c.Api.OpenDraft(WorkKind.Card,"restored",true));
        var opened=Take(c.History.ImportEditor(fresh,archive));
        Check(opened.CanUndo && opened.CanRedo && opened.Dirty && opened.Draft.Revision.Value==0 && !opened.SavedChanged &&
              !Take(c.Api.ListDrafts(WorkKind.Card)).Contains("restored"),"确认只产生一份可恢复工作区，未提前保存或发布");
        Check(!c.History.ImportEditor(fresh,archive).IsSuccess &&
              !c.Exchange.ImportWork(Take(c.Exchange.InspectWorkFile(library)),0,"restored").IsSuccess &&
              Resume(c).Revision.Equals(opened.Revision),"从编辑记录或旧库重复占用未保存 ID 均被拒绝");
        current.Cost=99;view.Fields.Clear();
        Check(Resume(c).Draft.Content.Cost==2 && Resume(c).View.Fields["legacy.input.cost"]=="12?",
            "工作区已独立保存，调用方之后修改旧快照不会污染正文或视图");
    }

    private static void ResumeHistory(WorkshopContext c)
    {
        var current=Resume(c);
        Check(current.Draft.LocalId=="restored" && current.Draft.Content.Cost==2 && current.CanUndo && current.CanRedo &&
              current.View.Fields["legacy.input.cost"]=="12?" && current.View.Selected.SequenceEqual(new[]{"pick","guard"}),
            "销毁原服务并重新绑定后，重开原稿、待输入文本和原选区");
        WorkEditSession Move(WorkEditSession source,bool redo)=>Take(c.History.MoveHistory(source,redo,source.View));
        var undo=Move(current,false);
        Check(!undo.CanUndo && undo.CanRedo && undo.Draft.Content.Cost==1 && !undo.Draft.Content.Burnout &&
              !Graph(undo.Draft.Content).Groups.Single().Collapsed && Pixel(undo.Draft.Content,63,0,0,0,0,0),
              "首次撤销恢复 1 费、原组展开、未焚毁与原透明像素");
        Check(!c.History.SaveEditor(current,current.View).IsSuccess && !c.History.DiscardEditor(current).IsSuccess,
            "过期窗口不能保存或关闭已撤销的工作区");
        var two=Move(undo,true);
        var three=Move(two,true);
        Check(two.Draft.Content.Cost==2 && three.Draft.Content.Cost==3 && !three.CanRedo && three.CanUndo &&
              Graph(three.Draft.Content).Groups.Single().Name=="第三封信" && Node(three.Draft.Content,"guard").Numbers["a"].Value==8 &&
              Pixel(three.Draft.Content,9,63,246,221,106,255),"原重做栈顺序为 2 再 3，组、数字端口和卡面同步恢复");
        var saved=Take(c.History.SaveEditor(three,three.View));
        Check(!saved.Dirty && saved.Draft.Revision.Value==1 && Take(c.Api.OpenDraft(WorkKind.Card,"restored")).Content.Cost==3,
            "首次正式保存将二次恢复的工作区、草稿及作者索引一并落盘");
        var branch=Move(saved,false);
        branch.Draft.Content.Cost=4;
        var changed=Take(c.History.RecordEdit(branch,branch.Draft.Content,branch.View));
        var next=Take(c.History.SaveEditor(changed,changed.View));
        Check(!next.CanRedo && next.Draft.Revision.Value==2 && next.Draft.Content.Cost==4 && !next.Dirty,
              "撤回 3 费再写 4 费时放弃旧重做，正式修订只增加一次");
    }

    private static void BrokenEditors(WorkshopContext c,byte[] original,string root)
    {
        string path=Path.Combine(root,"damaged-editor.json");
        void Reject(string observation,Action<JObject> mutate)
        {
            var saved=Parse(original);mutate(saved);
            var bytes=Serialize(saved);File.WriteAllBytes(path,bytes);
            bool rejected=false;
            try{LegacyEditorFile.Read(path,c.Author,CancellationToken.None);}
            catch(Exception e)when(e is InvalidDataException or IOException or NotSupportedException or JsonException){rejected=true;}
            Check(rejected && File.ReadAllBytes(path).SequenceEqual(bytes),observation);
        }
        Reject("拒绝另一写入者冒充原作者信封",rootDoc=>rootDoc["authorityId"]="Elsewhere");
        Reject("拒绝未知编辑器版本",rootDoc=>rootDoc["data"]!["SchemaVersion"]=2);
        Reject("拒绝损坏的 gzip 尾部且不改动来源",rootDoc=>{
            var data=rootDoc["data"]!;
            var bytes=Convert.FromBase64String((string)data["History"]!);bytes[^8]^=1;
            data["History"]=Convert.ToBase64String(bytes);
        });
        Reject("文档内折叠状态不同于历史当前项时拒绝整次导入",rootDoc=>{
            var data=rootDoc["data"]!;var doc=JObject.Parse((string)data["Document"]!);
            doc["Graph"]!["Groups"]![0]!["Collapsed"]=false;
            data["Document"]=doc.ToString(Formatting.None);
        });
        Reject("旧历史基线中的越界原件索引不会退化为当前稿",rootDoc=>{
            var data=rootDoc["data"]!;
            using var bytes=new MemoryStream(Convert.FromBase64String((string)data["History"]!));
            using var zip=new GZipStream(bytes,CompressionMode.Decompress);
            using var reader=new StreamReader(zip,Encoding.UTF8);
            var archive=JObject.Parse(reader.ReadToEnd());archive["Baseline"]![0]=9999;
            using var output=new MemoryStream();
            using(var changed=new GZipStream(output,CompressionLevel.Optimal,true))
            {
                byte[] raw=Serialize(archive);changed.Write(raw,0,raw.Length);
            }
            data["History"]=Convert.ToBase64String(output.ToArray());
        });
        Reject("异常数组在原外层项目预算内被中止",rootDoc=>rootDoc["Unused"]=new JArray(Enumerable.Repeat(0,12500)));
        var empty=Parse(original);empty["data"]=new JObject{["SchemaVersion"]=1,["History"]=""};
        File.WriteAllBytes(path,Serialize(empty));
        var none=LegacyEditorFile.Read(path,c.Author,CancellationToken.None);
        Check(none.Current==null && none.Baseline==null && none.Undo.Count==0 && none.Redo.Count==0,
            "旧空编辑会话不虚构新作品");
        var plain=Parse(original);plain["data"]!["History"]="";
        File.WriteAllBytes(path,Serialize(plain));
        var standalone=LegacyEditorFile.Read(path,c.Author,CancellationToken.None);
        Check(standalone.Current?.Cost==2 && standalone.Baseline?.Cost==2 && standalone.Undo.Count==0 &&
              !ReferenceEquals(standalone.Current,standalone.Baseline),"无历史的实际旧稿独立恢复当前稿和基线");
        bool cancelled=false;
        try{LegacyEditorFile.Read(path,c.Author,new CancellationToken(true));}
        catch(OperationCanceledException){cancelled=true;}
        Check(cancelled && Take(c.History.ResumeLastEditor(WorkKind.Card))==null &&
              File.ReadAllBytes(Source("CustomCardEditor")).SequenceEqual(original),"取消及所有检查均无工作区副作用，原件完整");
    }
}
