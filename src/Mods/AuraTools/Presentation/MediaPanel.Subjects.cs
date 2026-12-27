using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private const int SubjectsPerPage=12, OptionsPerPage=12;
    private int skinPageSize=3;
    private string MissingPortrait=>T("暂无立绘","暫無立繪","No portrait","立ち絵なし");

    // Subject ids are the catalogue's identities. Only their player-facing names are shown.
    private (string Id,string Name)[] Subjects(ScopeRef scope,PresentationSlot section)
    {
        if(media is not IRegisteredPresentationSubjects index)return Array.Empty<(string,string)>();
        var known=index.ListSubjects(scope,section,language);
        if(!known.IsSuccess)return Array.Empty<(string,string)>();
        var subjects=known.Value.ToDictionary(x=>x.Key,x=>x.Value);
        if(section==PresentationSlot.RoleSkin)
        {
            var all=visualCatalog?.ListContributions(new ContentQuery(scope,ContentKind.Career,locale:language));
            if(all?.IsSuccess==true)
            {
                var forms=all.Value.Rows.Where(x=>x.IsAvailable&&x.IsVisible!=false&&x.NativeId!=null&&!string.IsNullOrWhiteSpace(x.Name)).ToArray();
                formTitles=forms.ToDictionary(x=>x.NativeId!,x=>x.Name+(x.NativeId=="career_13"?" · 变身":""));
                var mine=pictures?.Pictures();
                if(mine?.IsSuccess==true)foreach(var skin in mine.Value.Where(x=>x.Use==PictureUse.Portrait))
                    if(formTitles.TryGetValue(skin.Subject,out var name))subjects[skin.Subject]=name;
                foreach(var form in forms)if(showAllForms||subjects.ContainsKey(form.NativeId!))subjects[form.NativeId!]=form.Name;
            }
            subjects=subjects.GroupBy(x=>RoleGroup(x.Key)).Select(group=>group.OrderByDescending(x=>x.Key==returnRole).ThenBy(x=>x.Key).First())
                .ToDictionary(x=>x.Key,x=>x.Value);
        }
        var ordered=subjects
            .OrderBy(pair=>pair.Value,StringComparer.Ordinal)
            .ThenBy(pair=>pair.Key,StringComparer.Ordinal).ToArray();
        var counts=ordered.GroupBy(pair=>pair.Value).ToDictionary(g=>g.Key,g=>g.Count());
        int repeat=0;
        return ordered.Select((item,i)=>
        {
            repeat=i>0&&ordered[i-1].Value==item.Value?repeat+1:1;
            return (item.Key,counts[item.Value]>1?item.Value+" · "+repeat:item.Value);
        }).ToArray();
    }

    private ViewComponent SearchSubjects(bool roles)
    {
        actions["SubjectSearch"]=value=>{subjectQuery=value??"";subjectPage=0;returnRole="";};
        return GuiControls.Search("SubjectSearch",subjectQuery,roles?
            T("搜索角色","搜尋角色","Search characters","キャラクターを検索"):
            T("搜索对象","搜尋對象","Search subjects","対象を検索"),subjectGeneration);
    }

    private ViewComponent GeneralButton()
    {
        actions["Subject"]=_=>{subjectQuery="";subjectGeneration++;subjectPage=0;Target("*");};
        return GuiControls.Choice("Subject",General,subject=="*"&&slot!=PresentationSlot.RoleSkin);
    }

    private (string Id,string Name)[] Filter((string Id,string Name)[] source,int size)
    {
        string query=subjectQuery.Trim();
        var filtered=GuiDirectory.Filter(source,query,x=>x.Name,x=>slot==PresentationSlot.RoleSkin?
            x.Id+" "+string.Join(" ",formTitles.Where(pair=>RoleGroup(x.Id)==RoleGroup(pair.Key)).Select(pair=>pair.Value)):x.Id);
        subjectPage=Math.Min(subjectPage,Math.Max(0,(filtered.Length-1)/size));
        return filtered;
    }

    private ViewComponent Paging(bool subjects,int count,int size)
    {
        int pages=(count+size-1)/size, number=subjects?subjectPage:page;
        void Change(int step)
        {
            if(subjects){returnRole="";subjectPage+=step;}
            else page+=step;
        }
        var prefix=subjects?"Subject":"";
        var buttons=new[]{
            Button(prefix+"Prev",T("上一页","上一頁","Previous","前へ"),()=>Change(-1),number>0),
            GuiControls.Label(prefix+"Page",(number+1)+" / "+pages),
            Button(prefix+"Next",T("下一页","下一頁","Next","次へ"),()=>Change(1),number+1<pages)};
        return (subjects&&slot==PresentationSlot.RoleSkin||!subjects&&slot is {} channel&&IsPlaybackPage(channel))?GuiControls.DetailLine(prefix+"Pages","detail.pages",buttons):
            GuiControls.TableRow(prefix+"Pages",buttons);
    }

    private static ViewComponent Picture(string key,string address,string caption)=>
        new(key,ComponentKind.Image,resource:address,accessibleName:caption);

    private ViewComponent? RoleImage(string key,ScopeRef scope,string id,string name)
    {
        if(id=="*"||media is not ICharacterAppearanceApi appearances)return null;
        var resolved=appearances.ResolveAppearance(scope,new CharacterAppearance(id,ResourceUse.CareerPortrait));
        return resolved.IsSuccess&&resolved.Value.Image is {Length:>0} image?Picture(key,image,name):null;
    }

    // Never turn video, sound, a material texture or a withdrawn option into a static preview.
    // The actual audition is a separate request, only on explicit input.
    private ViewComponent? OptionImage(string key,ScopeRef scope,PresentationSlot section,string id,PresentationOption? option)
    {
        if(option is not {Available:true}||section==PresentationSlot.CardMaterial||IsSound(section))return null;
        if(section==PresentationSlot.SkillScene&&option.PreviewStill is {} poster)
        {
            var image=resources.ResolveResource(poster.Id,scope);
            return image.IsSuccess&&image.Value.Identity.Equals(poster)&&image.Value.Descriptor.Kind==ResourceKind.Image
                ?Picture(key,poster.Id.ToString(),Caption(option)):null;
        }
        var target=ResourceTarget.ForSlot(section,id);
        if(GameMedia.TryResolveAddress(option.Resource,out var native,out _))
            return native==ResourceKind.Image&&target.Accepts(native)?Picture(key,option.Resource,Caption(option)):null;
        if(option.Id.StartsWith("personal:",StringComparison.Ordinal))return new ViewComponent(key,new VisualPose(section,id,option),option.Title);
        if(!ResourceId.TryParse(option.Resource,out var resource))return null;
        var current=resources.ResolveResource(resource,scope);
        if(!current.IsSuccess)return null;
        var item=current.Value;
        if(item.Identity.Version.ToString()!=option.Version||item.Identity.Sha256!=option.Sha256||
            item.Descriptor.Kind is not (ResourceKind.Image or ResourceKind.Skin))return null;
        if(section==PresentationSlot.RoleSkin&&id!="*")
        {
            // The catalogue authorized this exact declared skin, which can wrap a creator-only
            // portrait. Resolve the pinned pose, never enumerate that portrait as a raw option.
            if(media is not ICharacterAppearanceApi appearances)return null;
            var resolved=appearances.ResolveAppearance(scope,new CharacterAppearance(id,ResourceUse.RoleSkin,published:item.Identity));
            if(!resolved.IsSuccess||resolved.Value.Image!=option.Resource)return null;
        }
        else if(!item.Descriptor.Supports(target))return null;
        return Picture(key,option.Resource,Caption(option));
    }

    private ViewComponent RoleOverview(ScopeRef scope,(string Id,string Name)[] subjects,List<ViewComponent> header,
        List<ViewComponent> footer,int size)
    {
        var collection=new List<ViewComponent>();
        var drawer=settings.GetEffectiveSetting(showDrawer,scope);
        if(drawer.IsSuccess)
        {
            bool show=drawer.Value.EffectiveJson=="true",write=CanEdit&&drawer.Value.CanWrite;
            if(write)preferences["Drawer"]=(drawer.Value,show?"false":"true");
            footer.Add(GuiControls.CheckBox("Drawer","备战显示换装入口",show,write));
        }
        var general=media.GetPresentationChoices(scope,PresentationSlot.RoleSkin,"*");
        actions["Subject"]=_=>Target("*");
        header.Add(GuiControls.DetailLine("RoleSearch","detail.filters",SearchSubjects(true),
            Button("AllForms",showAllForms?"只看有皮肤":"全部角色",()=>{showAllForms=!showAllForms;subjectPage=0;returnRole="";}),
            GuiControls.DetailLink("Subject",GeneralSkin+"　"+(general.IsSuccess?CurrentName(general.Value):Unavailable))));
        // After a size change retain the first visible character, or the one just inspected.
        if(skinPageSize!=size)subjectPage=subjectPage*skinPageSize/size;
        skinPageSize=size;
        var filtered=Filter(subjects,size);
        int anchor=returnRole.Length==0?-1:Array.FindIndex(filtered,item=>item.Id==returnRole);
        if(anchor>=0)subjectPage=anchor/size;
        var cards=new List<ViewComponent>();
        foreach(var (id,name) in filtered.Skip(subjectPage*size).Take(size))
        {
            var state=media.GetPresentationChoices(scope,PresentationSlot.RoleSkin,id);
            var picture=RoleImage("RoleImage/"+id,scope,id,name);
            if(state.IsSuccess&&state.Value.Effective?.StartsWith("personal:",StringComparison.Ordinal)==true)
                picture=OptionImage("RoleImage/"+id,scope,PresentationSlot.RoleSkin,id,state.Value.Options.FirstOrDefault(x=>x.Id==state.Value.Effective));
            string current=state.IsSuccess?CurrentName(state.Value):Unavailable;
            string label=T("当前　","目前　","Current · ","現在　")+current;
            // The native career portrait is resolved separately. Only declared, available options are extra skins.
            int count=state.IsSuccess?state.Value.Options.Count(o=>o.Available&&o.Id!=VisualScope.Original):0;
            if(picture==null&&state.IsSuccess)
            {
                foreach(var option in state.Value.Options.Where(o=>o.Available).OrderByDescending(o=>o.Id==state.Value.Effective))
                {
                    picture=OptionImage("RoleImage/"+id,scope,PresentationSlot.RoleSkin,id,option);
                    if(picture==null)continue;
                    if(option.Id!=state.Value.Effective)
                        label+="\n"+T("示例　","示例　","Example · ","例　")+Caption(option,false);
                    break;
                }
            }
            string hint=state.IsSuccess?T($"额外皮肤 {count} 款",$"額外皮膚 {count} 款",$"Extra skins · {count}",$"追加スキン {count} 種"):Unavailable;
            var key="Registered/"+id;
            cards.Add(GuiControls.DetailBlock("RoleCard/"+id,"detail.subject",Button(key,name,()=>Target(id)),
                picture??GuiControls.Label("NoImage/"+id,MissingPortrait),
                GuiControls.Label("RoleSelection/"+id+"/Title",label),GuiControls.Label("RoleSelection/"+id+"/Hint",hint)));
        }
        if(cards.Count>0)collection.Add(GuiControls.DetailGrid("RoleGrid",cards,3,340));
        else collection.Add(GuiControls.Label("EmptyRoster",subjects.Length==0?
            T("暂无已注册皮肤","暫無已註冊皮膚","No skins registered","登録されたスキンはありません"):
            T("没有匹配的角色","沒有符合的角色","No matching characters","該当するキャラクターがいません")));
        if(general.IsSuccess)AddRecent(collection,general.Value);
        if(filtered.Length>size)footer.Add(Paging(true,filtered.Length,size));
        string focus=anchor>=0?"Registered/"+returnRole:returnRole=="*"?"Subject":"";
        return new ViewComponent("RoleOverview",ComponentKind.Scroll,children:collection,resource:focus);
    }

    private ViewComponent ObjectList((string Id,string Name)[] subjects,out bool activeSubject)
    {
        var rows=new List<ViewComponent>{
            GuiControls.Section("Subjects",T("应用对象","套用對象","Apply to","適用先")),
            SearchSubjects(false),GeneralButton()};
        var filtered=Filter(subjects,SubjectsPerPage);
        var visible=filtered.Skip(subjectPage*SubjectsPerPage).Take(SubjectsPerPage).ToArray();
        activeSubject=subject=="*"?subjectQuery.Trim().Length==0:visible.Any(s=>s.Id==subject);
        foreach(var (id,name) in visible)
        {
            string key="Registered/"+id;
            rows.Add(GuiControls.Choice(key,name,id==subject));
            actions[key]=_=>Target(id);
        }
        if(subjects.Length==0)rows.Add(GuiControls.Label("NoSubjects",
            T("当前仅有通用设置","目前僅有通用設定","General settings only","現在は共通設定のみ")));
        else if(filtered.Length==0)rows.Add(GuiControls.Label("NoSubjects",
            T("没有匹配的对象","沒有符合的對象","No matches","該当なし")));
        if(filtered.Length>SubjectsPerPage)rows.Add(Paging(true,filtered.Length,SubjectsPerPage));
        return GuiControls.List("Objects",rows);
    }
}
