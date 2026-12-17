using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    // The workshop has its own read-only selection. No setting, intent or submission is created here.
    private sealed class MaterialLibrary:ResourceList
    {
        internal readonly bool Sounds;
        internal bool Expanded;
        internal MaterialLibrary(ResourceOption[] options,bool sounds):base(options){Sounds=sounds;}
    }
    private MaterialLibrary? materials;

    private Result<Unit> LoadMaterials(bool audio)
    {
        StopMedia();status="";editGeneration++;
        var options=new List<ResourceOption>();
        var kinds=audio?new[]{ResourceKind.Audio}:new[]{ResourceKind.Image,ResourceKind.Skin};
        foreach(var kind in kinds)
        {
            var catalogue=resources.GetCreativeResources(kind,context);
            if(!catalogue.IsSuccess)
            {
                status=SourceUnavailable;
                return Result<Unit>.Failure(catalogue.Error.Code,status);
            }
            options.AddRange(catalogue.Value.Entries.Select(entry=>new ResourceOption(entry)));
        }
        var next=new MaterialLibrary(options.OrderBy(o=>o.Address,StringComparer.Ordinal).ToArray(),audio);
        if(materials is {} prior&&prior.Sounds==audio)
        {
            next.Query=prior.Query;
            if(prior.Selection is {} selected)
                next.Selection=next.Options.FirstOrDefault(o=>o.Address==selected.Address&&o.Kind==selected.Kind&&
                    Nullable.Equals(o.Published?.Identity,selected.Published?.Identity));
        }
        materials=next;
        return Result<Unit>.Success(Unit.Value);
    }

    private ViewComponent DrawMaterials(List<ViewComponent> right,int size)
    {
        var list=materials!;
        if(list.Selection!=null&&!IsCurrent(list.Selection,null))
        {
            StopMedia();list.Selection=null;list.Expanded=false;status=ResourceChanged;
        }
        var header=GuiControls.DetailHeader("MaterialHeader",GuiControls.Heading("PageTitle",MenuText("创作素材")),
            new ViewComponent("CloseMaterials",ComponentKind.Button,"×",accessibleName:T("关闭","關閉","Close","閉じる")),
            list.Expanded?Button("MaterialBack",T("素材列表","素材列表","Materials","素材一覧")):
                Button("Back",MenuText("来源查询")));
        ResourceLabels(list);
        var title=list.Labels.FirstOrDefault(entry=>entry.Option==list.Selection).Title;
        if(list.Expanded&&list.Selection is {Audio:false} image)
        {
            list.Visible.Clear();
            var footer=GuiControls.DetailLine("PreviewActions","detail.caption",Label("ResourceName",title),
                Label("ResourceSource",ResourceSource(image)),Button("MaterialPlay",T("收起大图","收起大圖","Close preview","大きな画像を閉じる")));
            return GuiControls.Detail("Materials",GuiDetailLayout.Resources,header,PreviewComponent(image),footer,"MaterialPlay",
                T("收起大图","收起大圖","Close preview","大きな画像を閉じる"));
        }
        right.Add(header);
        right.Add(GuiControls.DetailTools("MaterialFilters",
            GuiControls.Search("ResourceSearch",list.Query,
                T("搜索名称或来源","搜尋名稱或來源","Search by name or source","名前または提供元を検索"),editGeneration),
            Button("MaterialRefresh",T("刷新","重新整理","Refresh","更新")),
            GuiControls.Segments("MaterialTypes",
                GuiControls.Choice("MaterialImages",T("图片","圖片","Images","画像"),!list.Sounds,list.Sounds),
                GuiControls.Choice("MaterialSounds",T("声音","聲音","Audio","音声"),list.Sounds,!list.Sounds))));
        if(status.Length>0)right.Add(Label("Notice",status));
        var tools=GuiControls.DetailBlock("MaterialTools","detail.header",right.ToArray());
        string back=list.Query.Length!=0?"ResourceSearch":"Back";
        var choices=ResourceChoices(list,true,list.Sounds?null:size);
        string hint=list.Query.Length!=0?T("清空搜索","清空搜尋","Clear search","検索をクリア"):
            T("返回来源查询","返回來源查詢","Back to sources","出典に戻る");
        if(!list.Sounds)
            return GuiControls.Detail("Materials",GuiDetailLayout.Resources,tools,choices.Options,choices.Pages,back,hint);

        var browser=new List<ViewComponent>{choices.Options};
        if(choices.Pages!=null)browser.Add(choices.Pages);
        var info=new List<ViewComponent>{GuiControls.Section("MaterialPreview",T("声音试听","聲音試聽","Listen","試聴"))};
        if(list.Selection is {} option)
        {
            bool active=playing==option;
            info.Add(Label("ResourceName",title));
            info.Add(Label("ResourceSource",ResourceSource(option)));
            info.Add(Button("MaterialPlay",active?StopText:ListenText));
            if(active)info.Add(PreviewComponent(option));
        }
        else info.Add(Label("MaterialEmpty",T("尚未选择素材","尚未選擇素材","No selection","未選択")));
        return GuiControls.Detail("Materials",GuiDetailLayout.Resources,tools,
            GuiControls.DetailSplit("MaterialSplit",new ViewComponent("MaterialLibrary",ComponentKind.Column,children:browser),
                GuiControls.List("MaterialInspector",info),.64f),backKey:back,backText:hint);
    }

    private Result<Unit> MaterialsInput(MaterialLibrary list,ViewAction action)
    {
        string key=action.Key;
        if(list.Expanded)
        {
            if(key is not ("MaterialBack" or "MaterialPlay"))return ResourceError(CoreErrorCode.StaleRevision);
            list.Expanded=false;
            return Refresh();
        }
        if(key is "MaterialImages" or "MaterialSounds" or "MaterialRefresh")
        {
            var loaded=LoadMaterials(key=="MaterialRefresh"?list.Sounds:key=="MaterialSounds");
            if(!loaded.IsSuccess)return ResourceError(loaded.Error.Code);
        }
        else if(key=="ResourceSearch"){list.Query=action.Value??"";list.Page=list.Query.Length==0?-1:0;}
        else if(key is "ResourcePrev" or "ResourceNext")list.Page+=key=="ResourceNext"?1:-1;
        else if(list.Visible.TryGetValue(key,out var option))
        {
            if(!option.CanPreview||option.Audio!=list.Sounds||!IsCurrent(option,null))
                return ResourceError(CoreErrorCode.StaleRevision);
            if(list.Sounds)StopMedia();
            status="";list.Selection=option;list.Expanded=!list.Sounds;
        }
        else if(key=="MaterialPlay"&&list.Selection is {Audio:true} selected)
        {
            bool stop=playing==selected;
            StopMedia();status="";
            if(!stop)
            {
                if(!selected.CanPreview||!IsCurrent(selected,null))
                    return ResourceError(CoreErrorCode.StaleRevision);
                previewSession++;playing=selected;
            }
        }
        else return ResourceError(CoreErrorCode.StaleRevision);
        return Refresh();
    }
}
