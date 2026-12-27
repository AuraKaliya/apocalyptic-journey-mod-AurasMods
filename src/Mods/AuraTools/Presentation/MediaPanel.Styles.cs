using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using V=Aura.Core.Api.Presentation.ViewComponent;
using S=Aura.Core.Api.Presentation.PresentationSlot;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class MediaPanel
{
    private string presetField="",styleQuery="",styleScope="";
    private int stylePage;
    private long styleGeneration;
    private static string? Own(PresentationChoices value)=>value.Inherited?null:value.Selection;
    private void Change(S which,PresentationChoices state,string? next,bool paper=false)
    {
        if(which==S.CardMaterial)
        {
            string? previous=layers.TryGetValue(which,out var draft)?draft.Pick:Own(state);
            if(previous==next&&(mode!="批量"||layers.ContainsKey(which)))return;
            if((previous??state.Effective)!=next){materialBefore=null;numbers.Clear();paused=false;}
        }
        if(which==S.CardArtwork&&VisualScope.IsBackArt(state.Subject))newBack=next==Own(state)?null:(state,next);
        else if(paper)newPaper=mode!="批量"&&next==Own(state)?null:(state,next);
        else if(mode!="批量"&&next==Own(state))layers.Remove(which);
        else layers[which]=(state,next);
        message="";
    }
    private void RestoreLayers(string target)
    {
        DiscardStyle();
        foreach(var which in CardSlots)
        {
            var options=media.GetPresentationChoices(open!.Value,which,target);
            if(options.IsSuccess)Change(which,options.Value,null);
        }
        if(mode=="单卡"&&savedVisuals[S.CardArtwork].ContainsKey(VisualScope.BackArt(target)))
        {
            var reverse=media.GetPresentationChoices(open!.Value,S.CardArtwork,VisualScope.BackArt(target));
            if(reverse.IsSuccess)Change(S.CardArtwork,reverse.Value,null);
        }
        var paper=media.GetPresentationChoices(open!.Value,S.CardFrame,VisualScope.Paper(target));
        if(paper.IsSuccess)Change(S.CardFrame,paper.Value,null,true);
        resetParameters=mode=="批量"||withParameters.Contains(target);
    }
    private V CardInspector(string target)
    {
        S section=slot!.Value;
        var tabs=CardSlots.Select(x=>Pick("SubSlot."+x,LayerName(x),x==section,()=>{slot=x;page=0;})).ToArray();
        var list=new List<V>();
        bool reverse=section==S.CardArtwork&&backFace&&mode=="单卡"&&visualCards!.Any(x=>x.NativeId==target&&Field(x,"BackIcon").Length>0);
        var read=media.GetPresentationChoices(open!.Value,section,reverse?VisualScope.BackArt(target):target);
        if(!read.IsSuccess)return D("VisualControls","Info",new[]{54,-1},Row("Layers",tabs),L("Unavailable",read.Error.Message));
        var state=read.Value;
        string? value=reverse?(newBack.HasValue?newBack.Value.Pick:Own(state)):layers.TryGetValue(section,out var trial)?trial.Pick:Own(state);
        var entry=state.Options.FirstOrDefault(x=>x.Id==value&&x.Available);
        var choices=state.Options.Where(x=>x.Id!=VisualScope.Recommended&&x.Id!=VisualScope.Original).ToArray();
        string origin=value==null?"继承设置":value==VisualScope.Original?"游戏原版":
            value==VisualScope.Recommended?"来源推荐":entry!=null?"自选样式":Unavailable;
        list.Add(H("DefaultChoices","Line",new[]{-2,-3},L("LayerCaption",reverse?"背面来源":"样式来源"),
            selectors.Field("StyleOrigin",origin,()=>new[]{
                Pick("Inherit","继承设置",value==null,()=>Change(section,state,null),CanEdit),
                Pick("Native","游戏原版",value==VisualScope.Original,()=>Change(section,state,VisualScope.Original),CanEdit),
                Pick("Recommended","来源推荐",value==VisualScope.Recommended,()=>Change(section,state,VisualScope.Recommended),CanEdit)
            },CanEdit,language)));
        V Choose(PresentationOption item)=>Pick("Pick/"+item.Id,Caption(item,false)+(item.Available?"":" · 不可用"),item.Id==value,
            ()=>Change(section,state,item.Id),CanEdit&&item.Available).WithAction(GuiActionRole.Category,item.Id==value);
        if(state.Reason.Length>0)list.Add(L("Availability",state.Reason+"  当前显示："+CurrentName(state)));
        if(choices.Length==0)list.Add(L("NoOptions",section==S.CardArtwork?"可在个人素材中导入一张卡图。":"当前对象没有额外的可选样式。"));
        else if(section==S.CardMaterial&&choices.Length==1)list.Add(Choose(choices[0]));
        else if(section==S.CardMaterial)
            list.Add(selectors.Field("EffectMenu",entry!=null?Caption(entry,false):CurrentName(state),()=>choices.Select(Choose),CanEdit,language));
        else
        {
            if(styleScope!=section+"/"+state.Subject){styleScope=section+"/"+state.Subject;styleQuery="";stylePage=0;styleGeneration++;}
            if(choices.Length>6||styleQuery.Length>0)
            {
                list.Add(G.Search("StyleQuery",styleQuery,"搜索名称或来源",styleGeneration));
                actions["StyleQuery"]=v=>{styleQuery=v??"";stylePage=0;};
            }
            var shown=GuiDirectory.Filter(choices,styleQuery,o=>Caption(o,false),o=>SkinSource(o.Resource));
            stylePage=Math.Clamp(stylePage,0,Math.Max(0,shown.Length-1)/6);
            foreach(var item in shown.Skip(6*stylePage).Take(6))
            {
                var image=OptionImage("StyleImage/"+item.Id,open!.Value,section,state.Subject,item);
                var choice=Choose(item);
                list.Add(image==null?choice:H("Candidate/"+item.Id,item.Id==value?"Picked":"Info",new[]{-1,-3},image,choice));
            }
            if(shown.Length==0)list.Add(L("StyleEmpty","没有匹配的外观。"));
            if(shown.Length>6)
            {
                list.Add(GuiDirectory.Pages("StylePages",stylePage,shown.Length,6));
                actions["StylePages/Prev"]=_=>stylePage--;
                actions["StylePages/Next"]=_=>stylePage++;
            }
        }
        if(section==S.CardFrame)
        {
            var paper=media.GetPresentationChoices(open!.Value,S.CardFrame,VisualScope.Paper(target));
            if(paper.IsSuccess)
            {
                string? selected=newPaper.HasValue?newPaper.Value.Pick:Own(paper.Value);
                string Name(PresentationOption item)=>item.Id==VisualScope.Original?"原生牌底":Caption(item,false);
                var chosen=paper.Value.Options.FirstOrDefault(x=>x.Id==selected);
                if(selected!=null||paper.Value.Options.Count>0)
                    list.Add(H("SeparatePaper","Line",new[]{-2,-3},L("BaseLabel","牌底"),
                        selectors.Field("PaperMenu",selected==null?"跟随主题":chosen==null?Unavailable:Name(chosen),()=>
                            paper.Value.Options.Select(item=>Pick("Paper/"+item.Id,Name(item),item.Id==selected,
                                ()=>Change(section,paper.Value,item.Id,true),CanEdit&&item.Available))
                            .Prepend(Pick("Tie","跟随主题或继承",selected==null,()=>Change(section,paper.Value,null,true),CanEdit)),CanEdit,language)));
            }
        }
        if(section==S.CardMaterial&&media is ICardMaterialApi ctl)
        {
            var chosen=!layers.ContainsKey(section)&&value==VisualScope.Recommended?state.Effective:
                entry?.Id??(value==null&&!layers.ContainsKey(section)?state.Effective:null);
            if(chosen!=null&&chosen!=VisualScope.Original)
            {
                var config=ctl.GetCardMaterialValues(open!.Value,target,chosen);
                if(config.IsSuccess&&!resetParameters)ParameterEditor(list,config.Value);
                if(resetParameters)list.Add(L("ResetHint","应用后，特效参数将恢复继承。"));
            }
        }
        return D("VisualControls","Sheet",new[]{54,-1},Row("Layers",tabs),G.List("VisualChoices",list));
    }
    private void ParameterEditor(List<V> list,CardMaterialValues config)
    {
        var inv=CultureInfo.InvariantCulture;
        float Current(string key)=>numbers.TryGetValue(key,out var n)?n:config.Values[key];
        void Update(CardMaterialParameter p,float value,bool quantize=true)
        {
            if(!CanEdit||float.IsNaN(value)||float.IsInfinity(value))return;
            materialBefore??=config;
            if(quantize)value=Math.Clamp((float)Math.Round(value/p.Step)*p.Step,p.Minimum,p.Maximum);
            if(Math.Abs(value-config.Values[p.Property])<0.00001)numbers.Remove(p.Property);else numbers[p.Property]=value;
            if(numbers.Count==0)materialBefore=null;
        }
        foreach(var p in config.Parameters)
        {
            var v=Current(p.Property);var key=p.Property;
            string Number()=>v.ToString("0.######",inv);
            actions["Value/"+key]=x=>{if(float.TryParse(x,NumberStyles.Float,inv,out var n))Update(p,n);};
            actions["Slider/"+key]=x=>{if(float.TryParse(x,NumberStyles.Float,inv,out var n))Update(p,p.Minimum+n*(p.Maximum-p.Minimum));};
            list.Add(H("Param/"+key,"Line",new[]{-1,96},L("ParamName/"+key,p.Title),
                new V("Value/"+key,ComponentKind.Input,Number(),enabled:CanEdit)));
            list.Add(new V("Slider/"+key,ComponentKind.Slider,enabled:CanEdit,fraction:(v-p.Minimum)/(p.Maximum-p.Minimum),accessibleName:p.Title));
        }
        list.Add(Row("EffectButtons",Button("Pause",paused?"继续预览":"暂停预览",()=>paused=!paused),
            Button("RestoreNumbers","还原参数",()=>{numbers.Clear();materialBefore=null;},numbers.Count>0)));
        var saved=settings.GetEffectiveSetting(presetField,open!.Value);
        if(!saved.IsSuccess)return;
        string identity=config.PresetPrefix;
        string preset=(saved.Value.EffectiveJson??"").Trim('"');
        list.Add(Row("PresetButtons",Button("SavePreset","保存个人预设",()=>{
            string body=identity+string.Join("|",config.Parameters.Select(p=>Current(p.Property).ToString("R",inv)));
            var reply=MediaPreference.Save(settings,ops,scopes.LocalPlayer,open.Value,saved.Value,"\""+body+"\"");
            message=reply.IsSuccess?"预设已保存，试配仍需应用。":reply.Error.Message;
        },CanEdit),Button("ReadPreset","使用预设",()=>{
            var parts=preset.Substring(identity.Length).Split('|');
            var values=new float[config.Parameters.Count];
            bool valid=parts.Length==values.Length;
            for(int i=0;valid&&i<values.Length;i++)
                valid=float.TryParse(parts[i],NumberStyles.Float,inv,out values[i])&&
                    values[i]>=config.Parameters[i].Minimum&&values[i]<=config.Parameters[i].Maximum;
            if(!valid){message="预设与当前参数不符，已保留本次试配。";return;}
            for(int i=0;i<values.Length;i++)Update(config.Parameters[i],values[i],false);
            message="已读入预设，应用后生效。";
        },CanEdit&&preset.StartsWith(identity,StringComparison.Ordinal))));
    }
    private V Applied(string target)
    {
        bool reverse=backFace&&mode=="单卡"&&visualCards!.Any(x=>x.NativeId==target&&Field(x,"BackIcon").Length>0);
        var list=new List<V>{G.Section("Wearing","逐层来源")};
        foreach(var item in new[]{(S.CardArtwork,reverse?"背面卡图":"卡图",reverse?VisualScope.BackArt(target):target),(S.CardFrame,"卡框",target),(S.CardFrame,"牌底",VisualScope.Paper(target)),(S.CardMaterial,"特效",target)})
        {
            var response=media.GetPresentationChoices(open!.Value,item.Item1,item.Item3);
            if(!response.IsSuccess)continue;
            var row=response.Value;
            string origin=row.Selection==null||row.Selection==VisualScope.Recommended?row.Source==PresentationSource.Provider?"来源推荐":"原生":
                !row.Inherited?"单卡":reverse&&item.Item1==S.CardArtwork&&row.MatchedSubject==target?"沿用正面卡图":
                row.MatchedSubject.Contains("@pack/")?"卡包规则":row.MatchedSubject.Contains("@rarity/")?"稀有度规则":
                row.MatchedSubject.Contains("@role/")?"角色规则":"个人通用";
            var label=item.Item2=="牌底"&&row.Selection==null?"随卡框主题":CurrentName(row);
            list.Add(G.Section("Layer/"+item.Item2,item.Item2+"    "+label));
            list.Add(L("Origin/"+item.Item2,row.Reason.Length>0?row.Reason+"  已回退":origin));
            list.Add(Button("Edit/"+item.Item2,"修改"+item.Item2,()=>{slot=item.Item1;visualPage="外观编辑";}));
        }
        if(withParameters.Contains(target))list.Add(L("NumbersSet","此范围内有自定义特效参数。"));
        return D("Sources","Info",new[]{-1},G.List("AppliedChoices",list));
    }
    private string[] SelectedCards()=>marked.Where(id=>visualCards!.Any(x=>x.NativeId==id)&&(includeSpecific||!HasStyle(id))).OrderBy(x=>x).ToArray();
    private bool CompatibleMaterial(string id)
    {
        if(materialBefore==null)return true;
        if(layers.TryGetValue(S.CardMaterial,out var layer))
        {
            if(layer.Pick!=VisualScope.Recommended)return layer.Pick==materialBefore.Presentation;
            var recommended=((ICardMaterialApi)media).GetCardMaterialValues(open!.Value,id,VisualScope.Recommended);
            return recommended.IsSuccess&&recommended.Value.Presentation==materialBefore.Presentation;
        }
        var option=media.GetPresentationChoices(open!.Value,S.CardMaterial,id);
        return option.IsSuccess&&option.Value.Effective==materialBefore.Presentation;
    }
    private bool RuleTouches(ContentSnapshot card,string key)
    {
        var order=MatchingScopes(card).ToArray();
        if(!order.Contains(key))return false;
        var prior=order.TakeWhile(id=>id!=key).ToArray();
        if(layers.Keys.Any(layer=>!prior.Any(id=>savedVisuals[layer].ContainsKey(id))))return true;
        if(newPaper.HasValue&&!prior.Any(id=>savedVisuals[S.CardFrame].ContainsKey(VisualScope.Paper(id))))return true;
        if(resetParameters&&parameterOverrides?.AnyUnshadowed(key,prior)==true)return true;
        return materialBefore!=null&&numbers.Keys.Any(property=>!prior.Any(id=>
            parameterOverrides?.Contains(id,materialBefore.Presentation,property)==true));
    }
    private V ReviewCards(ContentSnapshot? item)
    {
        string key=TargetOf(item);
        int total=mode=="规则"?visualCards!.Count(x=>MatchingScopes(x).Contains(key)):marked.Count;
        var targets=mode=="批量"?SelectedCards():Array.Empty<string>();
        bool mismatch=materialBefore!=null&&targets.Any(id=>!CompatibleMaterial(id));
        int writable=mode=="规则"?visualCards!.Count(x=>RuleTouches(x,key)):targets.Length;
        string label=mode=="规则"?(rule=="卡包"?PackName(Pack(item!)):rule=="稀有度"?RankName(Field(item!,"Rarity")):rule)+"   ·   持续生效":"仅这一次";
        string counts=(mode=="规则"?"匹配 ":"已选 ")+total+" 张    ·    保留 "+(total-writable)+" 张    ·    修改 "+writable+" 张";
        bool Affected(ContentSnapshot card)=>mode=="规则"?RuleTouches(card,key):includeSpecific||!HasStyle(card.NativeId!);
        var rows=visualCards!.Where(c=>mode=="规则"?MatchingScopes(c).Contains(key):marked.Contains(c.NativeId!))
            .OrderByDescending(c=>Affected(c)).ToArray();
        reviewPage=reviewAll?Math.Min(reviewPage,Math.Max(0,rows.Length-1)/3):0;
        var visible=rows.Skip(reviewPage*3).Take(3);
        var examples=rows.Length==0?L("None","没有可应用的卡牌。"):Row("Examples",visible.Select((card,i)=>
            D("Tile/"+i,"Info",new[]{-1,48},CompleteCard(card,"Example/"+i,Affected(card)),
                L("Center/"+i,Affected(card)?"试配":"保留当前外观"))).ToArray());
        var option=mode=="规则"?L("Future","以后加入的匹配卡牌也会生效，优先保留更具体的设置。"):
            Pick("Include",includeSpecific?"已选中 · 覆盖单卡设置":"保留单卡设置 · 点此覆盖",includeSpecific,()=>includeSpecific=!includeSpecific);
        var buttons=Row("Commands",Button("Close","取消",()=>{visualPrompt="";includeSpecific=false;pendingExit=null;}),
            Button("Confirm",mode=="规则"?"保存规则":"应用到 "+writable+" 张",()=>ApplyStyle(false),CanEdit&&!mismatch&&(writable>0||mode=="规则"),true));
        var range=rows.Length<=3?L("ExampleHint","已显示全部对象"):Row("Range",
            Button("ReviewAll",reviewAll?"返回示例":"查看全部 "+total+" 张",()=>reviewAll=!reviewAll),
            Button("ReviewPrev","上一页",()=>reviewPage--,reviewAll&&reviewPage>0),
            L("Center/ReviewIndex",reviewAll?(reviewPage+1)+" / "+((rows.Length+2)/3):"示例 3 张"),
            Button("ReviewNext","下一页",()=>reviewPage++,reviewAll&&(reviewPage+1)*3<rows.Length));
        return G.Workspace("VisualReview",G.Toolbar("DocumentBar",L("WorkTitle","确认应用范围")),
            H("Shade","Line",new[]{-1,-4,-1},L("SpaceA",""),D("ReviewDialog","Dialog",new[]{58,54,-1,52,68,68},
                G.Section("Prompt",label+"    ·    "+counts),L("Detail",mismatch?"部分卡牌未启用此特效，请返回并明确选择特效后再应用。":StyleSummary()),examples,range,option,buttons),L("SpaceB","")),
            G.Toolbar("DialogStatus",L("Notice",message)));
    }
    private V Decision(string title,string text,string detail,V note,params V[] commands)=>G.Workspace("VisualReview",
        G.Toolbar("DocumentBar",L("WorkTitle",title)),
        H("Shade","Line",new[]{-1,-3,-1},L("SpaceA",""),D("ReviewDialog","Dialog",new[]{-1,68,64,76,68,-1},
            L("Blank1",""),G.Section("Prompt",text),L("Detail",detail),note,Row("Commands",commands),L("Blank2","")),L("SpaceB","")),
        G.Toolbar("DialogStatus",L("Notice",message)));
    private V LeaveWindow(bool skin)
    {
        string key=pendingExit??"Close";
        return Decision(skin?"离开试穿":"离开卡牌视觉","还有未应用的修改",skin?pendingOption?.Title??Original:StyleSummary(),
            L("Consequences","放弃修改会恢复已保存的外观。"),
            Button("Close","取消",()=>{pendingExit=null;visualPrompt="";}),
            Button("Abandon","放弃修改",()=>{DiscardStyle();ResetPending();ResetSkinView();ExitVisual(key);}),
            Button("ApplyExit","应用并返回",()=>{if(skin)ApplySkin(true);else if(mode!="单卡")visualPrompt="应用";else ApplyStyle(true);},CanEdit&&(skin||visualCards?.Any(x=>x.NativeId==subject)==true),true));
    }
    private void ApplyStyle(bool leave)
    {
        if(!CanEdit||!Changed)return;
        var scope=open!.Value;
        var focus=visualCards?.FirstOrDefault(c=>c.NativeId==subject);
        if(focus==null){message="当前卡牌已不可用，未写入修改。";return;}
        var targets=mode=="批量"?SelectedCards():new[]{TargetOf(focus)};
        if(targets.Length==0){message="没有可修改的卡牌。";return;}
        string? after=pendingExit;
        var started=ops.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),scopes.LocalPlayer,"AuraTools.ApplyVisual"));
        if(!started.IsSuccess){message=started.Error.Message;return;}
        var tx=started.Value.Transaction!;
        bool Abort(string problem){ops.Cancel(tx,CancelReason.Requested);message=problem;return false;}
        bool Put(S layer,string id,PresentationChoices previous,string? picked)
        {
            var fresh=media.GetPresentationChoices(scope,layer,id);
            if(!fresh.IsSuccess)return Abort(fresh.Error.Message);
            if(previous.Revision.Value!=fresh.Value.Revision.Value)return Abort("应用范围已变更，请重新试配。");
            if(picked!=null&&!previous.Options.Any(a=>a.Id==picked&&fresh.Value.Options.Any(b=>Same(a,b))))
                return Abort("有对象不支持本次素材，或素材已更新。未写入任何修改。");
            var stage=media.SetPreference(tx,previous.Subject==id?previous:fresh.Value,picked);
            return stage.IsSuccess||Abort(stage.Error.Message);
        }
        foreach(var id in targets)
        {
            if(mode=="批量"&&!CompatibleMaterial(id)){Abort("目标特效不一致，请重新选择特效。");return;}
            foreach(var item in layers)
                if(!Put(item.Key,id,item.Value.Before,item.Value.Pick))return;
            if(newBack is {} back&&!Put(S.CardArtwork,VisualScope.BackArt(id),back.Before,back.Pick))return;
            if(newPaper is {} paper&&!Put(S.CardFrame,VisualScope.Paper(id),paper.Before,paper.Pick))return;
            if(resetParameters&&withParameters.Contains(id)&&media is ICardMaterialApi reset)
            {
                var stage=reset.ClearCardParameters(tx,parameterOverrides!,id);
                if(!stage.IsSuccess){Abort(stage.Error.Message);return;}
            }
            if(materialBefore!=null&&media is ICardMaterialApi api)
            {
                var current=api.GetCardMaterialValues(scope,id,materialBefore.Presentation);
                if(!current.IsSuccess||current.Value.Revision.Value!=materialBefore.Revision.Value||current.Value.DeclarationVersion!=materialBefore.DeclarationVersion||
                    !current.Value.MatchesSource(materialBefore))
                {Abort("个人材质或参数已变化，请重新试配。");return;}
                foreach(var p in numbers)
                {
                    var stage=api.StageCardMaterialValue(tx,current.Value,p.Key,p.Value);
                    if(!stage.IsSuccess){Abort(stage.Error.Message);return;}
                }
            }
        }
        var done=ops.Commit(tx);
        if(!done.IsSuccess||done.Value.Status!=OperationStatus.Committed){message=done.IsSuccess?done.Value.Reason:done.Error.Message;return;}
        DiscardStyle();visualCards=null;message=mode=="规则"?"已保存持续生效的规则。":"已应用到 "+targets.Length+" 张卡牌。";
        if(leave||after!=null)ExitVisual(after??"Close");
    }
}
