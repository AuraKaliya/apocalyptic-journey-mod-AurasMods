using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Linq;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal sealed partial class CustomCardWorkshopController
{
    private void ShowDependencies(string introduction="")
    {
        if(!CustomCardInputFeedback.CommitAll(root))return;
        // Refresh on explicit inspection, including externally restored resources.
        dependencyReport=null;var report=Dependencies();
        var window=Overlay("CustomCards.Dependencies",root,TextCatalog.Text("蓝图依赖"),maxWidth:820,preferredHeight:660);
        void Close()=>CustomCardUiLifetime.Destroy(window.transform.parent.gameObject);
        if(introduction.Length>0)Hint(window.transform,introduction);
        Hint(window.transform,report.Summary,report.BlocksCraft?CustomCardVisuals.Error:CustomCardVisuals.Ink);
        Hint(window.transform,TextCatalog.Text("缺少资源仍可保存和编辑。制作前需要补齐实际使用的引用，或在蓝图中主动更换。版本仅记录创作环境，不要求完全相同。"));
        var list=CustomCardUi.CreateScroll(window.transform,"Dependencies");
        int page=0;const int pageSize=12;int pages=Math.Max(1,(report.Items.Count+pageSize-1)/pageSize);
        var navigation=Row(window.transform,"DependencyPages");
        UnityEngine.UI.Button previous=null!,next=null!;
        previous=Secondary(Button(navigation,TextCatalog.Text("上一页"),()=>{page--;Fill();},90));
        next=Secondary(Button(navigation,TextCatalog.Text("下一页"),()=>{page++;Fill();},90));
        Secondary(Button(navigation,TextCatalog.Text("重新检查"),()=>{Close();InvalidateCompilation();ShowDependencies(introduction);},110));
        void Fill()
        {
        CustomCardUiLifetime.Clear(list);previous.interactable=page>0;next.interactable=page+1<pages;
        if(report.EmbeddedArtwork&&page==0)Section(list,TextCatalog.Text("自绘像素卡面"),TextCatalog.Text("已随蓝图携带，无需另行提供图片。"));
        foreach(var dependency in report.Items.Skip(page*pageSize).Take(pageSize))
        {
            var reference=dependency.Reference;
            string name=string.IsNullOrWhiteSpace(reference.Name)?reference.Id:reference.Name;
            string usage=dependency.Required?TextCatalog.Text("当前制作使用"):TextCatalog.Text("保留引用，当前未使用");
            var section=Section(list,name,$"{(reference.Kind==CardBlueprintReferenceKind.State?TextCatalog.Text("状态"):TextCatalog.Text("卡面"))} · {usage} · {(dependency.Available?TextCatalog.Text("本地可用"):TextCatalog.Text("本地缺失"))}");
            Hint(section,TextCatalog.Text("标识：{0}", reference.Id));
            string source=reference.OwnerName.Length>0?reference.OwnerName:reference.OwnerId;
            Hint(section,source.Length>0?(dependency.SourceVerified?TextCatalog.Text("本地来源："):TextCatalog.Text("作者记录："))+source+(reference.ObservedVersion.Length>0?" · "+reference.ObservedVersion:""):TextCatalog.Text("来源未确认"));
            if(dependency.SourceChanged)Hint(section,TextCatalog.Text("本地解析来源与作者记录不同，请检查当前状态说明。"),CustomCardVisuals.Error);
            var actions=Row(section,"DependencyActions");
            if(reference.Kind==CardBlueprintReferenceKind.State)
            {
                var id=dependency.NodeIds.FirstOrDefault();var node=doc.Graph.Nodes.FirstOrDefault(n=>n.Id==id);
                if(node!=null)Button(actions,TextCatalog.Text("定位：{0}", CardNodeCatalog.Title(node)),()=>{Close();Navigate(0);graphEditor?.FocusNode(node.Id);},230);
                if(dependency.NodeIds.Length>1)Hint(section,TextCatalog.Text("共 {0} 处引用；定位到首个引用节点。", dependency.NodeIds.Length));
            }
            else
            {
                Button(actions,TextCatalog.Text("选择素材"),()=>{Close();showGameArtwork=true;Navigate(2);},110);
                if(dependency.Required&&!dependency.Available)
                    Secondary(Button(actions,TextCatalog.Text("使用空白画布"),()=>
                    {
                        Change(()=>doc.Artwork=new(),false,CardBlueprintEditPart.Artwork);
                        Close();showGameArtwork=false;Navigate(2);
                    },140));
            }
        }
        var scroll=list.GetComponentInParent<UnityEngine.UI.ScrollRect>();scroll.StopMovement();scroll.verticalNormalizedPosition=1;
        }
        Fill();
        RefreshState();
    }
}
