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
    private ResourceList? materials;
    private bool sounds;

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
        sounds=audio;
        materials=new ResourceList(options.OrderBy(o=>o.Address,StringComparer.Ordinal).ToArray());
        return Result<Unit>.Success(Unit.Value);
    }

    private void DrawMaterials(List<ViewComponent> right)
    {
        if(materials==null)return;
        var list=materials;
        right.Add(GuiControls.Heading("PageTitle",MenuText("创作素材")));
        right.Add(GuiControls.Segments("MaterialTypes",
            GuiControls.Choice("MaterialImages",T("图片","圖片","Images","画像"),!sounds,sounds),
            GuiControls.Choice("MaterialSounds",T("声音","聲音","Audio","音声"),sounds,!sounds)));
        right.Add(GuiControls.Search("ResourceSearch",list.Query,
            T("搜索名称或来源","搜尋名稱或來源","Search by name or source","名前または提供元を検索"),editGeneration));
        if(list.Selection!=null&&!IsCurrent(list.Selection,null))
        {
            StopMedia();list.Selection=null;status=ResourceChanged;
        }
        if(status.Length>0)right.Add(Label("Notice",status));
        string selected=ResourceChoices(right,list,true);
        if(list.Selection is {} option)
        {
            bool active=playing==option;
            right.Add(GuiControls.SettingsRow("MaterialPreview",GuiControls.SettingsLabel("ResourceName",selected),
                Button("MaterialPlay",active?StopText:sounds?ListenText:PreviewText)));
            if(active)right.Add(PreviewComponent(option));
        }
        right.Add(Row("MaterialActions",Button("Back",T("返回","返回","Back","戻る")),
            Button("MaterialRefresh",T("刷新","重新整理","Refresh","更新"))));
    }

    private Result<Unit> MaterialsInput(ResourceList list,ViewAction action)
    {
        string key=action.Key;
        if(key is "MaterialImages" or "MaterialSounds" or "MaterialRefresh")
        {
            var loaded=LoadMaterials(key=="MaterialRefresh"?sounds:key=="MaterialSounds");
            if(!loaded.IsSuccess)return ResourceError(loaded.Error.Code);
        }
        else if(key=="ResourceSearch"){list.Query=action.Value??"";list.Page=list.Query.Length==0?-1:0;}
        else if(key is "ResourcePrev" or "ResourceNext")list.Page+=key=="ResourceNext"?1:-1;
        else if(list.Visible.TryGetValue(key,out var option))
        {
            StopMedia();status="";list.Selection=option;
        }
        else if(key=="MaterialPlay"&&list.Selection is {} selected)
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
