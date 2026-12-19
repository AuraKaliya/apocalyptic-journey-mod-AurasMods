using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private sealed class Received
    {
        internal readonly WorkImportFile File;
        internal readonly WorkImportRow Row;
        internal readonly CardImport? Card;
        internal string? Summary;
        internal Received(WorkImportFile file,WorkImportRow row,CardImport? preview)
        {File=file;Row=row;Card=preview;}
    }
    private readonly List<Received> receipts=new();
    private int fileIndex;
    private Received? SelectedFile=>receipts.ElementAtOrDefault(fileIndex);
    private void ReloadReceipts()
    {
        InvalidateCollection();
        RefreshFiles(0);
    }
    private void RefreshFiles(int offset)
    {
        var requests=receipts.Skip(offset).Select(r=>(r.File,r.Row.Index)).ToArray();
        var batch=Cards.InspectCards(requests);
        for(int i=offset;i<receipts.Count;i++)
        {
            var r=receipts[i];var result=batch.IsSuccess?batch.Value[i-offset]:Result<CardImport>.Failure(batch.Error);
            receipts[i]=new Received(r.File,r.Row,result.IsSuccess?result.Value:null);
        }
    }
    private void ReloadReceipt(int i)
    {
            var item=receipts[i];
            var read=Cards.InspectCard(item.File,item.Row.Index);
            receipts[i]=new Received(item.File,item.Row,read.IsSuccess?read.Value:null);
    }

    private Result<Unit> ReceiveFiles(IReadOnlyList<WorkImportFile> files)
    {
        int first=receipts.Count;
        foreach(var file in files)
        foreach(var row in file.Rows.Where(r=>r.Kind==WorkKind.Card))
            receipts.Add(new Received(file,row,null));
        RefreshFiles(first);
        if(receipts.Count==first)return Message("没有卡牌作品。表情文件请在像素表情中导入。");
        fileIndex=first;
        if(page!=Page.Files)beforeFiles=page;
        return Navigate(Page.Files);
    }

    private Result<Unit> PickForPanel<T>(Func<Action<Result<T>>,Result<IDisposable>> choose,Func<T,Result<Unit>> accepted)
    {
        if(workPicker!=null)return Message("请先完成文件选择。");
        var original=scopes.LocalPlayer;var prior=page;
        bool finished=false;
        var result=choose(read=>
        {
            finished=true;workPicker=null;
            if(!visible||!scopes.HasLocalPlayer||!scopes.LocalPlayer.Equals(original)||prior!=page||kind!=WorkKind.Card)return;
            if(read.IsSuccess)accepted(read.Value);else Fault(read.Error);
        });
        if(!result.IsSuccess)return Fault(result.Error);
        if(finished){result.Value.Dispose();return Result<Unit>.Success(Unit.Value);}
        workPicker=result.Value;
        return Message("请选择文件。");
    }

    private string FileState(Received item)
    {
        if(item.Card==null)return "无法读取";
        if(!item.Card.Allowed)return "仅供游戏使用";
        if(item.Card.ExistingId.Length>0)
        {
            if(item.Card.Exact)return "已导入过";
            if(item.Card.PriorVersion is {} old&&item.Row.OriginalRelease?.Version is {} now)
                return now>old?"收到新版":now<old?"收到旧版":"同版内容不同";
            return "同源内容有变化";
        }
        if(item.Summary!=null)return item.Summary;
        var check=workshop.ValidateDraft(item.Card.Preview);
        return item.Summary=!check.IsSuccess||check.Value.Count>0?"需要修复":"可导入";
    }

    private ViewComponent FileShelf(List<ViewComponent> bottom,out string tip)
    {
        var options=receipts.Select((item,i)=>Tab("File/"+i,(item.Row.Name.Length==0?"作品文件 "+(i+1):item.Row.Name)+"   ·   "+FileState(item),i==fileIndex)).ToList();
        var left=Stack("FileList","Sheet",new[]{44,-1,52},Head("Files","已选文件"),GuiControls.List("Incoming",options),
            Line("Add",Hint("Count","共 "+receipts.Count+" 个文件"),Command("ChooseWorkFile","添加文件")));
        var selected=SelectedFile!;
        var buttons=new List<ViewComponent>();
        tip="导入后打开未保存的独立副本，主动保存后才进入我的作品。";
        bottom.Add(Command("CancelImport","取消"));
        if(selected.File.Sha256.Length!=0)buttons.Add(Command("SaveOriginal","导出收到的原文件"));
        var parts=new List<ViewComponent>();var sizes=new List<int>();
        void Add(ViewComponent p,int size){parts.Add(p);sizes.Add(size);}
        ViewComponent main;
        if(selected.Card is {} data)
        {
            var work=data.Preview;
            if(data.Allowed&&!data.Exact&&data.ExistingId.Length>0&&Stored(data.ExistingId) is {} savedCopy)
            {
                tip="导入会新建独立副本，保留个人修改。";
                bottom.AddRange(buttons);
                bottom.Add(Command("Open/"+savedCopy.LocalId,"打开已有副本"));
                bottom.Add(GuiControls.Primary("AcceptFile","导入独立副本"));
                return ImportDifferences(left,data,savedCopy,selected);
            }
            main=ProofOf("IncomingProof",work);
            var diagnostics=workshop.ValidateDraft(work);
            Add(Label("Title/Incoming",TitleOf(work.Content)),58);
            Add(Hint("Incoming",Meta(work.Content)),44);
            Add(Head("Description",selected.Row.OriginalRelease is {} rel?"发布原件   ·   "+rel.Version:"设计稿   ·   卡牌效果"),42);
            Add(Label("IncomingText",main.Card!.Description),98);
            if(!data.Allowed)
            {
                Add(Label("Warn/NoCopy","原作者仅开放游戏使用，无法导入为个人设计稿。"),80);
            }
            else if(data.ExistingId.Length>0)
            {
                var saved=Stored(data.ExistingId);
                Add(Head("Existing",data.Exact?"这份文件已经导入过":"原作者提供了另一份版本"),44);
                if(saved!=null)
                {
                    Add(Label("Existing",WorkName(saved.Content)+"   ·   "+Meta(saved.Content)+"\n"+ProofOf("OldProof",saved).Card!.Description),100);
                    bottom.Add(Command("AcceptFile","再导入一份"));
                    bottom.Add(GuiControls.Primary("Open/"+saved.LocalId,"打开已有副本"));
                }
                else bottom.Add(GuiControls.Primary("AcceptFile","导入独立副本"));
                if(!diagnostics.IsSuccess||diagnostics.Value.Count>0)
                    Add(Label("Warn/Missing","这份作品仍需修复引用或效果。修复前无法制作或发布。"),66);
                tip="已有副本仍会保留，导入不会覆盖个人修改。";
            }
            else
            {
                Add(Head("Check","本机检查"),42);
                bool ok=diagnostics.IsSuccess&&diagnostics.Value.Count==0;
                Add(Label("New/File","作品结构可读　 ·　 "+(work.Content.Art!=null?"卡面已包含在文件中":"使用原有卡图引用")),56);
                Add(ok?Label("New/Ready","效果与引用均可用。"):
                    Stack("Repair","Warn",new[]{-1},Label("Warn/Repair",(diagnostics.IsSuccess?IssueCaption(diagnostics.Value[0]):"效果或引用暂不可用。")+"\n可以先导入，修复前无法制作和发布。")),126);
                bottom.Add(GuiControls.Primary("AcceptFile",ok?"导入独立副本":"仍然导入副本"));
            }
        }
        else
        {
            main=Stack("Unreadable","CardBack",new[]{-1,66},Label("UnavailableCard",""),Label("Center/Unreadable","暂时无法预览"));
            Add(Label("Title/Issue","文件无法读取"),68);
            Add(Label("Warn/File","文件不完整或格式不受支持。当前编辑已保留，可重新选择文件或请对方重新导出。"),128);
            bottom.Add(GuiControls.Primary("AcceptFile","导入独立副本",false));
            tip="其他文件仍可正常导入。";
        }
        if(buttons.Count!=0)Add(Line("OriginalActions",buttons.ToArray()),50);
        return Band("ImportPreview","Plain",new[]{-26,-32,-42},left,main,Stack("FileDetails","Sheet",sizes.ToArray(),parts.ToArray()));
    }
    private ViewComponent ImportDifferences(ViewComponent left,CardImport data,WorkDraft saved,Received selected)
    {
        ViewComponent Column(string key,string heading,WorkDraft? card)
        {
            if(card==null)return Stack(key,"Sheet",new[]{40,-1},Head(key,heading),Hint(key,"本机没有保留此前原件，无法还原当时的设计。"));
            var content=card.Content;
            var text=((IWorkshopDescriptionApi)workshop).InspectCardText(card);
            var check=workshop.ValidateDraft(card);
            bool ok=check.IsSuccess&&check.Value.Count==0;
            var names=content.Blueprint?.Nodes.Where(n=>n.StatusId.Length>0).Select(n=>n.StatusId).Distinct().Select(id=>
            {
                var source=content.OriginalReferences.FirstOrDefault(r=>r.Kind=="PublishedStatus"&&r.Id==id);
                var live=ResolveStatus(id);
                return (live?.Name??source?.Name??"缺失")+" · "+(live==null?"不可用":StatusOwner(live)+(live.PackageVersion==null?"":" "+live.PackageVersion));
            }).ToArray();
            string status=names?.Length>0?string.Join("、",names):"无状态依赖";
            if(content.Dependencies.Count>0)status+=" · 另有 "+content.Dependencies.Count+" 项作品依赖";
            string effect=text.IsSuccess&&text.Value.Automatic.Length>0?text.Value.Automatic:"暂时无法生成效果";
            return Stack(key,"Sheet",new[]{44,-1,58,compact?62:94,56},Head(key,heading),ProofOf("Proof/"+key,card),
                Label("CardMeta/"+key,Meta(content)),Label("Effect/"+key,effect),Label((ok?"New/":"Warn/")+key,(ok?"检查通过":"待修复")+" · "+status));
        }
        string author=data.Signature.Length==0?"未署名":data.Signature;
        return Band("ImportDifferences","Plain",new[]{-22,-26,-26,-26},left,
            Column("PriorFile","上次原件  "+data.PriorVersion,data.PriorOriginal),Column("Mine","我的修改",saved),
            Column("Arrival",FileState(selected)+"  "+selected.Row.OriginalRelease?.Version+" · "+author,data.Preview));
    }

    private Result<Unit> ExportSelection(bool withoutArt=false)
    {
        var exchange=(IWorkshopExchangeApi)workshop;
        var selected=Inventory().Where(r=>bulk?marked.Contains(r.LocalId):focusWork==r.LocalId).ToArray();
        var ready=new List<WorkDraft>();
        foreach(var row in selected)
        {
            var saved=workshop.OpenDraft(WorkKind.Card,row.LocalId);
            if(!saved.IsSuccess||saved.Value.Revision.Value!=row.Revision)return Message("所选作品已变化，请刷新后重新选择。");
            var share=Cards.CheckSharing(saved.Value,withoutArt);
            if(!share.IsSuccess)return Fault(share.Error);
            ready.Add(saved.Value);
        }
        int count=0;string path="";
        foreach(var work in ready)
        {
            var result=withoutArt?Cards.ExportWithoutArt(work):exchange.ExportDraft(work);
            if(!result.IsSuccess)return Message("已导出 "+count+" 份。"+result.Error.Message);
            count++;path=result.Value;
        }
        if(count==1)return Message("已导出至 "+path);
        return Message("已分别导出 "+count+" 份作品至工坊导出目录。");
    }
}
