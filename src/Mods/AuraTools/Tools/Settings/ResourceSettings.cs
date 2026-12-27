using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Tools.Settings;

namespace AuraTools.Presentation;

internal sealed partial class SettingsPanel
{
    // The key saved in settings is stable, but its published bytes may change while the picker is open.
    private sealed class ResourceOption
    {
        internal readonly string Address;
        internal readonly ResourceKind Kind;
        internal readonly PublishedResource? Published;
        internal bool Audio=>Kind==ResourceKind.Audio;
        internal bool CanPreview=>Audio||Kind is ResourceKind.Image or ResourceKind.Skin;
        internal ResourceOption(PublishedResource entry)
        {Published=entry;Address=entry.Identity.Id.ToString();Kind=entry.Descriptor.Kind;}
        internal ResourceOption(string address,ResourceKind kind){Address=address;Kind=kind;}
    }
    private class ResourceList
    {
        internal const int PageSize=16;
        internal readonly ResourceOption[] Options;
        internal readonly Dictionary<string,ResourceOption> Visible=new(StringComparer.Ordinal);
        internal string Query="",Language="";
        internal int Page=-1,Capacity=PageSize;
        internal (ResourceOption Option,string Key,string Caption,string Title)[] Labels=Array.Empty<(ResourceOption,string,string,string)>();
        internal ResourceOption? Selection;
        internal ResourceList(ResourceOption[] options){Options=options;}
    }
    private sealed class ResourceEditor : ResourceList
    {
        internal readonly SettingSnapshot Field;
        internal bool Reset;
        internal ResourceEditor(SettingSnapshot field,ResourceOption[] options):base(options)
        {Field=field;Selection=options.FirstOrDefault(o=>o.Address==Display(field.EffectiveJson));}
    }
    private ResourceEditor? resourceEditor;
    private readonly Dictionary<string,ResourceOption> displayedResources=new(StringComparer.Ordinal);
    private string? resourceReturnField;
    private long previewSession;
    private ResourceOption? playing;
    private SettingSnapshot? playingField;

    private string ResourceTitle(ResourceOption option)=>option.Published==null?NativeText:GuiControls.ResourceTitle(option.Published,language);
    private string ResourceSource(ResourceOption option)=>option.Published?.Identity.Id.Provider.Value??NativeText;
    private string ResourceCaption(ResourceOption option)
    {
        if(option.Published==null)return NativeText;
        return ResourceTitle(option)+" · "+ResourceSource(option);
    }
    private ResourceOption? ResolveOption(string address)
    {
        if(address.StartsWith("resource:",StringComparison.Ordinal))address=address.Substring("resource:".Length);
        if(GameMedia.TryResolveAddress(address,out var kind,out _))return new ResourceOption(address,kind);
        if(!ResourceId.TryParse(address,out var id))return null;
        var resolved=resources.ResolveResource(id,context);
        return resolved.IsSuccess?new ResourceOption(resolved.Value):null;
    }
    private static bool SameField(SettingSnapshot a,SettingSnapshot b)=>a.Key==b.Key&&a.TargetId==b.TargetId&&
        a.Revision.Equals(b.Revision)&&a.DeclarationRevision.Equals(b.DeclarationRevision);
    private bool IsCurrent(ResourceOption option,SettingSnapshot? field)
    {
        if(option.Published==null)return true;
        var active=resources.ResolveResource(option.Published.Identity.Id,context);
        if(!active.IsSuccess||!active.Value.Identity.Equals(option.Published.Identity)||active.Value.Descriptor.Kind!=option.Kind)return false;
        return field?.AllowsResource(active.Value)??active.Value.Descriptor.Creative;
    }
    private bool IsPlaying(SettingSnapshot field,ResourceOption? option)
    {
        if(playingField==null||playingField.Key!=field.Key)return false;
        if(playing!=null&&option!=null&&SameField(playingField,field)&&playing.Address==option.Address&&
            Nullable.Equals(playing.Published?.Identity,option.Published?.Identity))return true;
        StopMedia();return false;
    }
    private void StopMedia(){playing=null;playingField=null;}
    private ViewComponent PreviewComponent(ResourceOption option)=>option.Audio?
        ViewComponent.AudioPreview("Media",option.Address,ResourceTitle(option),previewSession,played=>
        {
            StopMedia();if(!played)status=SourceUnavailable;
            Refresh();
        }):new ViewComponent("Media",ComponentKind.Image,resource:option.Address,accessibleName:ResourceTitle(option));

    private void ResourceRow(List<ViewComponent> rows,MenuItem item,string label,Func<string,string> key,bool edit)
    {
        var field=item.Field!;
        var option=ResolveOption(Display(field.EffectiveJson));
        if(option!=null)displayedResources.Add(field.Key,option);
        bool active=IsPlaying(field,option);
        bool audio=option?.Audio??field.ResourceKinds.Contains(ResourceKind.Audio);
        string caption=option==null?SourceUnavailable:ResourceCaption(option);
        if(!field.SelectedSourceAvailable&&option!=null)caption=SourceUnavailable+" · "+caption;
        rows.Add(GuiControls.ResourceSelector("Row/"+item.Key,GuiControls.SettingsLabel("Name/"+item.Key,label+"\n"+caption),
            GuiControls.Action(key("Preview"),active?StopText:audio?ListenText:PreviewText,option?.CanPreview==true),
            GuiControls.Action(key("Select"),T("更换","更換","Change","変更"),edit)));
        if(active)rows.Add(PreviewComponent(option!));
        if(!field.DeclarationAvailable&&field.PlayerJson!=null)
            rows.Add(Button(key("Reset"),ResetText,field.CanWrite||field.CanRequestHostChange));
    }

    private Result<Unit> ResourceError(CoreErrorCode code)
    {
        StopMedia();status=code==CoreErrorCode.StaleRevision?ResourceChanged:ApplyError(code);
        Refresh();return Result<Unit>.Failure(code,status);
    }
    private bool ValidateOption(SettingSnapshot field,ResourceOption option)
    {
        var fresh=settings.GetEffectiveSetting(field.Key,context);
        if(!fresh.IsSuccess||!SameField(field,fresh.Value)||!IsCurrent(option,field))return false;
        var token=settings.BeginPreview("AuraTools.Settings",field.Key,option.Address,context,field.Revision);
        return token.IsSuccess&&settings.CompletePreview(token.Value).IsSuccess;
    }
    private Result<Unit> Play(SettingSnapshot field,ResourceOption option)
    {
        StopMedia();
        if(!option.CanPreview||!ValidateOption(field,option))return ResourceError(CoreErrorCode.StaleRevision);
        previewSession++;playing=option;playingField=field;status="";return Refresh();
    }
    private Result<Unit> PreviewCurrent(SettingSnapshot field)
    {
        if(!displayedResources.TryGetValue(field.Key,out var option))return ResourceError(CoreErrorCode.SourceUnavailable);
        if(IsPlaying(field,option)){StopMedia();return Refresh();}
        return Play(field,option);
    }
    private Result<Unit> OpenResources(SettingSnapshot field)
    {
        var manifest=field.GetResourceCandidates(resources,context);
        if(!manifest.IsSuccess)return ResourceError(manifest.Error.Code);
        var options=manifest.Value.Select(e=>new ResourceOption(e)).OrderBy(o=>o.Address,StringComparer.Ordinal).ToList();
        foreach(var native in field.NativeChoices)
            if(ResolveOption(native) is {} original&&ValidateOption(field,original))options.Add(original);
        StopMedia();editGeneration++;status="";detailId="page:resource";focusItem=resourceReturnField="field:"+field.Key;
        var editor=resourceEditor=new ResourceEditor(field,options.ToArray());
        if(editor.Selection is {CanPreview:true,Audio:false} current)return Play(field,current);
        return Refresh();
    }

    // Keep names and tie-breakers stable while filtering. Construct controls only for the current page.
    private void ResourceLabels(ResourceList editor)
    {
        if(editor.Language==language&&editor.Labels.Length==editor.Options.Length)return;
        editor.Language=language;editor.Page=-1;
        var numbers=new Dictionary<string,int>(StringComparer.Ordinal);
        editor.Labels=editor.Options.Select((option,index)=>
        {
            string title=ResourceTitle(option),caption=option.Published==null?title:title+" · "+ResourceSource(option);
            numbers.TryGetValue(caption,out int prior);numbers[caption]=prior+1;
            if(prior>0){string suffix=" · "+(prior+1);title+=suffix;caption+=suffix;}
            return (Option:option,Key:"ResourceOption/"+editGeneration+"/"+index,Caption:caption,Title:title);
        }).OrderBy(p=>p.Option.Published is {} published&&published.Descriptor.DisplayName==null)
          .ThenBy(p=>p.Caption,StringComparer.Ordinal).ToArray();
    }
    private ViewComponent ResourcePage(List<ViewComponent> rail,ResourceEditor editor)
    {
        var field=editor.Field;
        var right=new List<ViewComponent>{GuiControls.DetailHeader("ResourceCaption",GuiControls.Heading("PageTitle",SettingTitle(field.Key)),
            new ViewComponent("CloseResource",ComponentKind.Button,"×",accessibleName:T("关闭","關閉","Close","閉じる"))),
            GuiControls.Search("ResourceSearch",editor.Query,T("搜索名称或来源","搜尋名稱或來源","Search by name or source","名前または提供元を検索"),editGeneration)};
        bool live=menuItems.TryGetValue("field:"+field.Key,out var item)&&item.Field!=null&&SameField(field,item.Field)&&
            item.Field.DeclarationAvailable&&(item.Field.CanWrite||item.Field.CanRequestHostChange);
        bool valid=live&&(editor.Selection==null||IsCurrent(editor.Selection,field));
        if(!valid)StopMedia();
        if(!valid||status.Length!=0)right.Add(Label("Notice",valid?status:ResourceChanged));
        var choices=ResourceChoices(editor,live);
        var browser=new List<ViewComponent>{choices.Options};
        if(choices.Pages!=null)browser.Add(choices.Pages);
        var side=new List<ViewComponent>();
        bool hidden=editor.Selection!=null&&!editor.Reset&&valid&&!editor.Visible.Values.Contains(editor.Selection);
        if(hidden)
        {
            if(editor.Selection?.Audio==true)StopMedia();
            right.Add(Label("FilteredSelection",T("所选资源不在本页，请重新选择或清空搜索。","所選資源不在本頁，請重新選擇或清空搜尋。",
                "Select a resource on this page or clear the search.","このページで選び直すか検索をクリアしてください。")));
        }
        ResourceActions(side,editor,choices.Name,live,valid&&!hidden);
        var footer=side[side.Count-1];side.RemoveAt(side.Count-1);
        if(side.Count==0)side.Add(Label("ResourceName",NoResource));
        var illustration=side.FirstOrDefault(view=>view.Kind==ComponentKind.Image);
        if(illustration!=null)
        {
            side.Remove(illustration);
            side.Add(footer);
            footer=new ViewComponent("SelectionSummary",ComponentKind.Column,children:side);
        }
        return GuiControls.Detail("ResourceEditor",GuiDetailLayout.Resources,
            GuiControls.DetailBlock("ResourceHeader","detail.header",right.ToArray()),
            GuiControls.DetailSplit("ResourceSplit",new ViewComponent("ResourceBrowser",ComponentKind.Column,children:browser),
                illustration??GuiControls.List("ResourcePreview",side),illustration==null?.64f:.4f),footer,editor.Query.Length==0?"Back":"ResourceSearch");
    }
    private (ViewComponent Options,ViewComponent? Pages,string Name) ResourceChoices(ResourceList editor,bool live,int? materialSize=null)
    {
        var rows=new List<ViewComponent>();
        editor.Visible.Clear();
        ResourceLabels(editor);
        var matches=GuiDirectory.Filter(editor.Labels,editor.Query,o=>o.Title,o=>ResourceSource(o.Option));
        int size=materialSize??ResourceList.PageSize;
        if(editor.Page<0||editor.Capacity!=size)
        {
            int selected=Array.FindIndex(matches,p=>p.Option==editor.Selection);
            int first=Math.Max(0,editor.Page)*editor.Capacity;
            editor.Page=(selected>=0&&(editor.Page<0||selected>=first&&selected<first+editor.Capacity)?selected:first)/size;
            editor.Capacity=size;
        }
        int last=Math.Max(0,matches.Length-1)/size;
        editor.Page=Math.Clamp(editor.Page,0,last);
        string focus="",selectedName=editor.Labels.FirstOrDefault(p=>p.Option==editor.Selection).Caption??NoResource;
        bool gallery=editor.Options.Any(o=>o.CanPreview&&!o.Audio);
        foreach(var row in matches.Skip(editor.Page*size).Take(size))
        {
            bool selected=editor.Selection==row.Option;
            bool allowed=live&&IsCurrent(row.Option,(editor as ResourceEditor)?.Field);
            var choice=materialSize.HasValue?GuiControls.Action(row.Key,row.Title,allowed):
                GuiControls.Choice(row.Key,row.Caption,selected,allowed);
            if(materialSize.HasValue||gallery&&allowed&&row.Option.CanPreview&&!row.Option.Audio)
            {
                var thumb=allowed?new ViewComponent("Thumbnail/"+row.Key,ComponentKind.Image,
                    resource:row.Option.Address,accessibleName:row.Title):Label("Missing/"+row.Key,SourceUnavailable);
                rows.Add(materialSize.HasValue?
                    GuiControls.DetailBlock("Tile/"+row.Key,"detail.material",choice,thumb,Label("Source/"+row.Key,ResourceSource(row.Option))):
                    new ViewComponent("Tile/"+row.Key,ComponentKind.Column,children:new[]{thumb,choice}));
            }
            else rows.Add(choice);
            if(allowed)editor.Visible.Add(row.Key,row.Option);
            if(allowed&&selected&&(materialSize.HasValue||editor.Query.Length==0))focus=row.Key;
        }
        if(rows.Count==0)rows.Add(Label("Empty",editor.Options.Length==0?NoResource:
            T("没有匹配的资源。","沒有相符的資源。","No matching resources.","該当する素材はありません。")));
        var contents=gallery&&matches.Length>0?new[]{GuiControls.DetailGrid("ResourceGrid",rows,4,materialSize.HasValue?300:228)}:rows.ToArray();
        var list=new ViewComponent("ResourceOptions",ComponentKind.Scroll,children:contents,resource:focus);
        if(last==0)return (list,null,selectedName);
        var buttons=new[]{
            Button("ResourcePrev",T("上一页","上一頁","Previous","前へ"),editor.Page>0),
            Label("ResourcePage",(editor.Page+1)+" / "+(last+1)),
            Button("ResourceNext",T("下一页","下一頁","Next","次へ"),editor.Page<last)};
        return (list,materialSize.HasValue?GuiControls.DetailLine("ResourcePages","detail.pages",buttons):
            Row("ResourcePages",buttons),selectedName);
    }
    private void ResourceActions(List<ViewComponent> right,ResourceEditor editor,string selectedName,bool live,bool valid)
    {
        var field=editor.Field;
        bool active=IsPlaying(field,editor.Selection);
        bool ready=valid&&editor.Selection!=null;
        if(editor.Reset)selectedName=ResetText+" · "+selectedName;
        if(editor.Selection!=null||editor.Reset)
        {
            if(editor.Selection?.Audio==true)
                right.Add(GuiControls.SettingsRow("Audition",GuiControls.SettingsLabel("ResourceName",selectedName),Button("ResourceListen",active?StopText:ListenText,ready)));
            else right.Add(Label("ResourceName",selectedName));
            if(active&&valid)right.Add(PreviewComponent(editor.Selection!));
        }
        var actions=new List<ViewComponent>{Button("Back",CancelText)};
        if(field.PlayerJson!=null)actions.Add(Button("ResourceReset",ResetText,live&&!editor.Reset));
        bool changed=editor.Reset||ready&&editor.Selection!.Address!=Display(field.EffectiveJson);
        actions.Add(GuiControls.Primary("ResourceConfirm",field.CanRequestHostChange?MenuText("向主机申请"):
            T("确认更换","確認更換","Confirm","変更を確定"),changed&&valid));
        right.Add(Row("ResourceActions",actions.ToArray()));
    }

    private Result<Unit> ResourceInput(ResourceEditor editor,ViewAction action)
    {
        var field=editor.Field;
        string key=action.Key;
        if(key is "Back" or "CloseResource"){LeaveDetail();status="";return Refresh();}
        if(key=="ResourceSearch"){editor.Query=action.Value??"";editor.Page=editor.Query.Length==0?-1:0;return Refresh();}
        if(key=="ResourcePrev"||key=="ResourceNext"){editor.Page+=key=="ResourcePrev"?-1:1;return Refresh();}
        if(key=="ResourceListen"&&editor.Selection is {Audio:true} sound)
        {
            if(IsPlaying(field,sound)){StopMedia();return Refresh();}
            return Play(field,sound);
        }
        if(key=="ResourceReset"||editor.Visible.ContainsKey(key))
        {
            StopMedia();status="";editor.Reset=key=="ResourceReset";
            if(editor.Reset){editor.Page=-1;editor.Query="";}
            editor.Selection=editor.Reset?editor.Options.FirstOrDefault(o=>o.Address==field.DefaultResource)
                ??editor.Options.FirstOrDefault(o=>o.Address==field.NativeResource):editor.Visible[key];
            if(editor.Selection is {CanPreview:true,Audio:false} image)return Play(field,image);
            return Refresh();
        }
        if(key!="ResourceConfirm"||!editor.Reset&&editor.Selection==null)return ResourceError(CoreErrorCode.StaleRevision);
        if(editor.Selection!=null&&!ValidateOption(field,editor.Selection))return ResourceError(CoreErrorCode.StaleRevision);
        StopMedia();
        var applied=Save(field,editor.Reset?null:Quote(editor.Selection!.Address));
        if(!applied.IsSuccess)return ResourceError(applied.Error.Code);
        resourceEditor=null;
        if(detailId=="page:resource")detailId="";
        return Refresh();
    }
}
