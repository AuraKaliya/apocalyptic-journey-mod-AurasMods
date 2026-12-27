using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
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
    private readonly GuiPicker selectors=new();
    private string skinQuery="",skinSource="",pictureQuery="";
    private int skinPage,picturePage,reviewPage;
    private bool reviewAll;
    private readonly IContentApi? visualCatalog;
    private static readonly S[] CardSlots={S.CardArtwork,S.CardFrame,S.CardMaterial};
    private readonly Dictionary<S,(PresentationChoices Before,string? Pick)> layers=new();
    private readonly HashSet<string> marked=new(StringComparer.Ordinal);
    private readonly Dictionary<string,float> numbers=new(StringComparer.Ordinal);
    private (PresentationChoices Before,string? Pick)? newPaper,newBack;
    private CardMaterialValues? materialBefore;
    private CardParameterOverrides? parameterOverrides;
    private readonly HashSet<string> withParameters=new(StringComparer.Ordinal);
    private bool resetParameters;
    private string mode="单卡",visualPage="外观编辑",rule="卡包",proofMode="对照",activePack="",kind="",rank="",cost="",filter="",visualPrompt="";
    private bool backFace,paused,includeSpecific,filters,compactCards;
    private string sourceFilter="";
    private readonly Dictionary<string,bool> missingCache=new(StringComparer.Ordinal);
    private string? pendingExit;
    private ContentSnapshot[]? visualCards;
    private Dictionary<string,string> packTitles=new();
    private readonly Dictionary<S,IReadOnlyDictionary<string,string>> savedVisuals=new();
    private int visualIndex;
    private bool Changed=>newBack.HasValue||resetParameters||layers.Count!=0||newPaper.HasValue||numbers.Count!=0;
    private static V H(string key,string style,int[] widths,params V[] cells)=>G.CollectionRegion(key,true,style,widths,cells);
    private static V D(string key,string style,int[] heights,params V[] cells)=>G.CollectionRegion(key,false,style,heights,cells);
    private static V Row(string key,params V[] cells)=>H(key,"Line",cells.Select(_=>-1).ToArray(),cells);
    private static V L(string key,string text)=>G.Label(key,text);
    private V Pick(string key,string text,bool selected,Action run,bool enabled=true)=>
        Button(key,text,run,enabled).WithAction(GuiActionRole.Segment,selected,size:GuiControlSize.Compact);
    private static string Field(ContentSnapshot row,string key)=>row.Effective.TryGetValue(key,out var text)?text.Trim():"";
    private static IEnumerable<string> CardPacks(ContentSnapshot row)=>Field(row,"PackBelong").Split(',',';','|')
        .Select(x=>x.Trim()).Where(x=>x.Length>0).DefaultIfEmpty("cardpack_1");
    private static string Pack(ContentSnapshot row)=>CardPacks(row).First();
    private static string RankName(string key)=>key switch{"1"=>"铜卡","2"=>"金卡","3"=>"彩卡",_=>"其他"};
    private string PackName(string id)=>packTitles.TryGetValue(id,out var name)?name:"其他卡包";
    private static string CardName(ContentSnapshot row)=>string.IsNullOrWhiteSpace(row.Name)?"未命名卡牌":row.Name;
    private static string LayerName(S which)=>which switch{S.CardFrame=>"卡框与牌底",S.CardArtwork=>"卡图",_=>"动态特效"};
    private void DiscardStyle()
    {
        includeSpecific=resetParameters=false;layers.Clear();numbers.Clear();newPaper=newBack=null;materialBefore=null;paused=false;
        visualPrompt="";pendingExit=null;message="";
    }
    private void ReleaseVisuals()
    {
        selectors.Close();pictureType=pictureQuery=skinQuery=skinSource=styleQuery="";stylePage=0;picturePage=skinPage=0;
        DiscardStyle();visualCards=null;savedVisuals.Clear();parameterOverrides=null;withParameters.Clear();marked.Clear();includeSpecific=filters=backFace=false;
        sourceFilter="";compactCards=false;mode="单卡";visualPage="外观编辑";rule="卡包";proofMode="对照";activePack=rank=cost=kind=filter="";visualIndex=0;
        ReleaseMaterials();ResetSkinView();
    }
    private void ExitVisual(string key)
    {
        if(Changed||skinEditor&&SkinDirty){pendingExit=key;visualPrompt="离开";return;}
        if(panel==overlay){Clear();views.Refresh(overlay!);panel=settingsPanel;return;}
        if(key=="Back"&&skinEditor){returnRole=subject;ResetPending();skinEditor=false;subject="*";ResetSkinView();return;}
        if(key=="Back"&&allMedia)Select(null);
        else ((IGuiSettingsDirectory)((IGuiSource)views).Gui).ReturnFromTool();
    }
    private void ReadVisuals(ScopeRef scope)
    {
        if(visualCards!=null)return;
        missingCache.Clear();
        var query=visualCatalog?.GetCardTable(new ContentQuery(scope,ContentKind.Card,locale:language));
        visualCards=query?.IsSuccess==true?query.Value.Rows.Where(x=>x.NativeId!=null&&x.IsAvailable&&x.IsVisible!=false)
            .OrderBy(x=>Pack(x)).ThenBy(CardName).ToArray():Array.Empty<ContentSnapshot>();
        var packs=visualCatalog?.ListContributions(new ContentQuery(scope,ContentKind.CardPack,locale:language));
        packTitles=packs?.IsSuccess==true?packs.Value.Rows.Where(x=>x.NativeId!=null&&x.Name.Length>0).ToDictionary(x=>x.NativeId!,x=>x.Name):new();
        foreach(var s in CardSlots)
        {
            var stored=(media as IVisualPreferences)?.ReadOverrides(scope,s);
            savedVisuals[s]=stored?.IsSuccess==true?stored.Value:new Dictionary<string,string>();
        }
        var parameters=(media as ICardMaterialApi)?.ReadCardParameters(scope);
        parameterOverrides=parameters?.IsSuccess==true?parameters.Value:null;
        withParameters.Clear();
        if(parameterOverrides!=null)withParameters.UnionWith(parameterOverrides.Subjects);
        if(subject=="*"&&visualCards.Length>0)subject=visualCards[0].NativeId!;
    }
    private bool HasStyle(string id)=>savedVisuals[S.CardArtwork].ContainsKey(VisualScope.BackArt(id))||withParameters.Contains(id)||savedVisuals.Values.Any(x=>x.ContainsKey(id)||x.ContainsKey(VisualScope.Paper(id)));
    private static string Provider(ContentSnapshot item)=>item.Source switch
    {
        ContentSource.Game=>"游戏本体",
        ContentSource.Workshop=>"自制卡牌",
        ContentSource.Unknown=>"来源未知",
        _=>item.Id.Provider.Value
    };
    private IEnumerable<string> MatchingScopes(ContentSnapshot item)
    {
        yield return item.NativeId!;
        foreach(var group in CardPacks(item))yield return VisualScope.Pack(group);
        yield return VisualScope.Rarity(Field(item,"Rarity"));
        if(Field(item,"Career").Length>0)yield return VisualScope.Role(Field(item,"Career"));
        yield return "*";
    }
    private bool NeedsRepair(ContentSnapshot item)
    {
        foreach(var id in MatchingScopes(item))
        {
            if(!HasStyle(id))continue;
            if(!missingCache.TryGetValue(id,out bool missing))
            {
                foreach(var slotId in CardSlots)
                foreach(var key in slotId==S.CardFrame?new[]{id,VisualScope.Paper(id)}:slotId==S.CardArtwork?new[]{id,VisualScope.BackArt(id)}:new[]{id})
                {
                    if(!savedVisuals[slotId].TryGetValue(key,out var selected))continue;
                    var current=media.GetPresentationChoices(open!.Value,slotId,key);
                    if(!current.IsSuccess||!current.Value.Options.Any(o=>o.Id==selected&&o.Available))missing=true;
                }
                missingCache[id]=missing;
            }
            if(missing)return true;
        }
        return false;
    }
    private IEnumerable<ContentSnapshot> FilterCards()
    {
        foreach(var item in visualCards!)
        {
            if(activePack.Length>0&&!CardPacks(item).Contains(activePack)||rank.Length>0&&rank!=Field(item,"Rarity")||
                kind.Length>0&&kind!=item.Localize("Type")||cost.Length>0&&cost!=Field(item,"Expend"))continue;
            if(filter=="已设置"&&!HasStyle(item.NativeId!))continue;
            if(sourceFilter.Length>0&&Provider(item)!=sourceFilter)continue;
            if(visualPage=="已应用外观"&&!MatchingScopes(item).Any(HasStyle))continue;
            if(filter=="待修复"&&!NeedsRepair(item))continue;
            if(filter=="未设置"&&HasStyle(item.NativeId!))continue;
            yield return item;
        }
    }
    private string RuleKey(ContentSnapshot item)=>rule switch
    {
        "通用"=>"*","稀有度"=>VisualScope.Rarity(Field(item,"Rarity")),"角色"=>VisualScope.Role(Field(item,"Career")),_=>VisualScope.Pack(Pack(item))
    };
    private string TargetOf(ContentSnapshot? row)=>mode=="规则"&&row!=null?RuleKey(row):row?.NativeId??"*";
    private V CardWindow(ScopeRef scope)
    {
        ReadVisuals(scope);
        if(visualPrompt=="离开")return LeaveWindow(false);
        if(visualPage=="个人素材")return MaterialWindow(false);
        var current=visualCards!.FirstOrDefault(x=>x.NativeId==subject);
        var filtered=GuiDirectory.Filter(FilterCards(),subjectQuery,CardName,item=>string.Join(" ",
            item.Description,item.Localize("Tag"),PackName(Pack(item)),item.Id.Provider.Value,item.Localize("Type")));
        if(!Changed&&mode=="批量"&&marked.Count>0&&(current==null||!marked.Contains(subject)||!filtered.Contains(current)))
        {
            current=filtered.FirstOrDefault(c=>marked.Contains(c.NativeId!))??visualCards!.FirstOrDefault(c=>marked.Contains(c.NativeId!));
            if(current!=null)subject=current.NativeId!;
        }
        else if(current==null||!Changed&&filtered.Length>0&&!filtered.Contains(current))
        {
            current=filtered.FirstOrDefault()??current;
            if(current!=null)subject=current.NativeId!;
        }
        bool outside=current!=null&&!filtered.Contains(current);
        if(outside&&!Changed)current=null;
        var target=TargetOf(current);
        if(visualPrompt=="应用")return ReviewCards(current);
        var head=new List<V>{L("WorkTitle","卡牌视觉")};
        if(allMedia)head.Add(Button("Back","音画分类",()=>ExitVisual("Back")));
        foreach(var title in new[]{"外观编辑","已应用外观","个人素材"})
            head.Add(Pick("Area/"+title,title,title==visualPage,()=>{visualPage=title;visualIndex=0;message="";},!Changed));
        var enabled=settings.GetEffectiveSetting("Core/Media.CardFrame.Enabled",scope);
        if(enabled.IsSuccess)
        {
            var on=enabled.Value.EffectiveJson!="false";
            bool can=CanEdit&&enabled.Value.CanWrite;
            if(can)preferences["ToggleEnabled"]=(enabled.Value,on?"false":"true");
            head.Add(G.Switch("ToggleEnabled",on?"个人外观已开":"个人外观已关",on,can));
        }
        head.Add(L("LocalOnly","仅本机可见"));head.Add(Button("Close","关闭",()=>ExitVisual("Close")));
        V left=CardDirectory(filtered,current);
        V proof=current!=null?ProofArea(current):L("NoCard","暂时没有可预览的卡牌。");
        V inspector=current==null?D("VisualControls","Sheet",new[]{54,-1},Row("Layers",CardSlots.Select(x=>
            Pick("SubSlot."+x,LayerName(x),slot==x,()=>slot=x)).ToArray()),L("NothingApplied","当前范围内没有可编辑的卡牌。")):visualPage=="已应用外观"?Applied(target):CardInspector(target);
        string status=message.Length>0?message:outside&&Changed&&current!=null?"筛选范围外 · 正在编辑「"+CardName(current)+"」   "+StyleSummary():Changed?"应用或放弃修改后可切换对象    ·    "+StyleSummary():mode=="规则"?"规则将持续匹配当前及后续卡牌，保留单卡例外。":
            mode=="批量"?"本次仅修改所选卡牌，已有设置默认保留。":"试配只在此窗口显示。";
        return G.Workspace("CardVisual",G.Toolbar("DocumentBar",head.ToArray()),
            H("VisualBody","Line",new[]{-23,-49,-28},left,proof,inspector),
            G.Toolbar("VisualBar",L("Notice",status),Button("Revert","恢复继承",()=>RestoreLayers(target),CanEdit&&current!=null),
                Button("Discard","放弃修改",DiscardStyle,Changed),Button("Save",mode=="单卡"?"应用":"核对范围",
                    ()=>{if(mode=="单卡")ApplyStyle(false);else {reviewPage=0;reviewAll=false;visualPrompt="应用";}},Changed&&CanEdit&&current!=null&&(mode!="批量"||marked.Count>0),true)));
    }
    private string StyleSummary()=>string.Join("  /  ",layers.Select(p=>p.Value.Pick==null?"继承"+LayerName(p.Key):
        p.Value.Before.Options.FirstOrDefault(x=>x.Id==p.Value.Pick)?.Title??Unavailable).Concat(newPaper.HasValue?new[]{"牌底"}:Array.Empty<string>())
        .Concat(newBack.HasValue?new[]{"背面卡图"}:Array.Empty<string>())
        .Concat(resetParameters?new[]{"恢复参数继承"}:numbers.Count>0?new[]{"材质参数"}:Array.Empty<string>()));
    private V CardDirectory(ContentSnapshot[] rows,ContentSnapshot? current)
    {
        int count=mode=="批量"?marked.Count:rows.Length;
        var body=new List<V>{G.Section("ApplyTo",mode=="批量"?"应用对象    已选 "+count+" 张":"应用对象    "+count+" 张")};
        var dims=new List<int>{42};
        void Add(V view,int h){body.Add(view);dims.Add(h);}
        actions["SubjectSearch"]=v=>{subjectQuery=v??"";visualIndex=0;};
        Add(G.Search("SubjectSearch",subjectQuery,"搜索名称、效果或关键词",subjectGeneration),52);
        Add(Row("ScopeModes",new[]{"单卡","批量","规则"}.Select(m=>Pick("Mode/"+m,m,m==mode,()=>{
            mode=m;backFace=false;marked.Clear();if(mode=="批量"&&current!=null)marked.Add(current.NativeId!);
        },!Changed)).ToArray()),50);
        if(mode=="规则"&&current!=null)
        {
            var keys=new List<string>{"卡包","稀有度","通用"};
            if(Field(current,"Career").Length>0)keys.Add("角色");
            if(!keys.Contains(rule))rule="卡包";
            Add(Row("RuleKinds",keys.Select(k=>Pick("Rule/"+k,k,k==rule,()=>rule=k,!Changed)).ToArray()),46);
        }
        V Filter(string key,string title,string value,IEnumerable<string> values,Action<string> choose,Func<string,string>? caption=null)
        {
            string Name(string id)=>id.Length==0?title:caption?.Invoke(id)??id;
            return selectors.Field(key,Name(value),()=>values.Where(x=>x.Length>0).Distinct().OrderBy(Name).Prepend("")
                .Select((option,i)=>Pick(key+"/Value"+i,Name(option),value==option,()=>{choose(option);visualIndex=0;})),language:language);
        }
        bool narrowed=rank!=""||cost!=""||kind!=""||filter!=""||sourceFilter!="";
        Add(H("CardFilters","Line",new[]{-2,-1},Filter("Pack","所有卡包",activePack,visualCards!.SelectMany(CardPacks),x=>activePack=x,PackName),
            Pick("Filters",narrowed?"筛选 ·":"筛选",filters,()=>filters=!filters)),52);
        if(filters)
        {
            Add(Row("FilterTop",Filter("Rank","稀有度",rank,visualCards!.Select(x=>Field(x,"Rarity")),x=>rank=x,RankName),
                Filter("Expend","费用",cost,visualCards!.Select(x=>Field(x,"Expend")),x=>cost=x,x=>x+" 费")),52);
            Add(Row("FilterMore",Filter("Kind","类别",kind,visualCards!.Select(x=>x.Localize("Type")),x=>kind=x),
                Filter("Config","配置",filter,new[]{"已设置","未设置","待修复"},x=>filter=x)),52);
            Add(Row("FilterSource",Filter("Provider","全部来源",sourceFilter,visualCards!.Select(Provider),x=>sourceFilter=x),
                Button("ClearFilters","重置筛选",()=>{sourceFilter=activePack=kind=rank=cost=filter="";visualIndex=0;},narrowed||activePack!="")),52);
            Add(Pick("Compact",compactCards?"紧凑列表":"缩略图",compactCards,()=>{compactCards=!compactCards;visualIndex=0;}),42);
        }
        if(mode=="批量")Add(Row("BatchMark",Button("MarkAll","选中结果 · "+rows.Length,()=>marked.UnionWith(rows.Select(x=>x.NativeId!)),rows.Length>0),
            Button("ClearMarks","清空",marked.Clear)),44);
        int size=filters||mode!="单卡"?6:9;
        visualIndex=Math.Clamp(visualIndex,0,Math.Max(0,(rows.Length-1)/size));
        var cells=new List<V>();
        foreach(var item in rows.Skip(visualIndex*size).Take(size))
        {
            var id=item.NativeId!;
            var choice=Pick("Card/"+id,CardName(item),mode=="批量"?marked.Contains(id):subject==id,()=>{
                bool removed=mode=="批量"&&!marked.Add(id);
                if(removed)marked.Remove(id);
                if(!Changed){if(!removed||marked.Count==0)subject=id;backFace=false;DiscardStyle();}
            },!Changed||mode=="批量"||subject==id);
            cells.Add(compactCards?choice:choice.WithArtwork(new SelectionArtwork(ContentKind.Card,id)));
        }
        var lines=new List<V>();
        if(cells.Count==0)lines.Add(L("EmptyCards","没有匹配的卡牌"));
        else if(compactCards)lines.AddRange(cells);
        else for(int i=0;i<size;i+=3)
        {
            var row=cells.Skip(i).Take(3).ToList();
            while(row.Count<3)row.Add(L("Gap/"+i+"/"+row.Count,""));
            lines.Add(Row("CardLine/"+i,row.ToArray()));
        }
        Add(D("CardGrid","Tight",lines.Select(_=>-1).ToArray(),lines.ToArray()),-1);
        int pages=Math.Max(1,(rows.Length+size-1)/size);
        Add(Row("CardPages",Button("Prev","‹",()=>visualIndex--,visualIndex>0),L("Count",(visualIndex+1)+" / "+pages),
            Button("Next","›",()=>visualIndex++,visualIndex+1<pages)),46);
        return D("CardDirectory","Sheet",dims.ToArray(),body.ToArray());
    }
    private static string TextOf(ContentSnapshot row,string field)
    {
        string value=row.Localize(field);
        return Regex.Replace(Regex.Replace(value,"<[^>]+>",""),@"\s+"," ").Trim();
    }
    private V CompleteCard(ContentSnapshot row,string key,bool trial)
    {
        var id=row.NativeId!;
        if(mode=="批量"&&!includeSpecific&&HasStyle(id))trial=false;
        bool flip=backFace&&Field(row,"BackIcon").Length>0;
        string Read(string field)=>TextOf(row,flip&&Field(row,"Back"+field).Length>0?"Back"+field:field);
        int.TryParse(Read("Expend"),out int price);int.TryParse(Read("Rarity"),out int level);
        var tag=Read("Tag");
        string? AppliedId(S layer)
        {
            var choice=media.GetPresentationChoices(open!.Value,layer,id);
            return choice.IsSuccess?choice.Value.Effective:null;
        }
        var style=new CardTryOn(id,mode=="规则"?RuleKey(row):id,flip?"Back":"Front",
            trial?layers.ToDictionary(p=>p.Key,p=>p.Value.Pick):null,trial&&newPaper.HasValue,newPaper?.Pick,trial?numbers:null,paused,trial&&resetParameters,
            AppliedId(S.CardFrame),AppliedId(S.CardMaterial),trial&&newBack.HasValue,newBack?.Pick,materialBefore?.Presentation);
        return new V(key,new CardProof(Read("Name"),Read("Description") is {Length:>0} text?text:Read("Des"),price,level,
            tag.Contains("Retain")||tag.Contains("保留"),tag.Contains("Burnout")||tag.Contains("焚毁"),Field(row,"Type") is "攻击牌" or "Attack" or "攻击",Read("Icon"),note:Read("Note"),visual:style));
    }
    private V ProofArea(ContentSnapshot row)
    {
        V Preview(string name,string caption,bool trial)
        {
            var selected=media.GetPresentationChoices(open!.Value,S.CardFrame,subject);
            var hint=trial&&Changed?StyleSummary():selected.IsSuccess?CurrentName(selected.Value):Original;
            return D(name,"Tight",new[]{42,-1,60},L(name+"Title",caption),CompleteCard(row,name+"Face",trial),L(name+"Style",hint));
        }
        var options=new[]{"单卡","对照","多卡","场景"};
        var controls=new List<V>{G.Section("CardTitleText",CardName(row))};
        controls.AddRange(options.Select(x=>Pick("View/"+x,x,x==proofMode,()=>proofMode=x)));
        V center;
        if(proofMode=="多卡")
        {
            var list=visualCards!.Where(x=>marked.Count!=0?marked.Contains(x.NativeId!):mode=="规则"?RuleKey(row)==RuleKey(x):Pack(x)==Pack(row)).Take(3).ToArray();
            center=list.Length==0?L("MarkHint","请先选中卡牌。"):Row("GroupProof",list.Select((x,i)=>CompleteCard(x,"Group/"+i,true)).ToArray());
        }
        else if(proofMode=="单卡")center=Preview("Trial","本次试配",true);
        else if(proofMode=="场景")
        {
            V Scene(string key,string title,int inset)=>D(key,"Info",new[]{52,inset,-1,inset,56},
                G.Section(key+"Title",title),L(key+"Top",""),CompleteCard(row,key+"Face",true),L(key+"Bottom",""),L(key+"Caption","试配 · 尺寸参考"));
            center=H("SceneScale","Line",new[]{-38,-34,-28},Scene("Book","图鉴",18),Scene("Market","商店",52),Scene("Hand","手牌",86));
        }
        else center=Row("Compare",Preview("Worn","当前外观",false),Preview("Trial","本次试配",true));
        var tools=new List<V>{L("SourceInfo",PackName(Pack(row))+"   ·   "+RankName(Field(row,"Rarity"))+"   ·   "+
            (row.Id.Provider.Value=="Game"?"游戏本体":row.Id.Provider.Value))};
        if(mode=="单卡"&&Field(row,"BackIcon").Length>0)tools.Add(Button("FlipFace",backFace?"查看正面":"查看背面",()=>backFace=!backFace));
        tools.Add(Button("Enlarge",proofMode=="单卡"?"对照":"放大",()=>proofMode=proofMode=="单卡"?"对照":"单卡"));
        return D("ProofSheet","Stage",new[]{50,-1,46},G.Toolbar("ViewModes",controls.ToArray()),center,
            G.Toolbar("ProofInfo",tools.ToArray()));
    }
}
