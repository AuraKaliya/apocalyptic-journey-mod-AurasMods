using System;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class OpeningPreparationPanel
    {
        private static readonly string[] OriginLabels={"力量","幸运","感知","智慧"};
        private readonly AdventureModeService world;
        private readonly IOpeningPreparationApi api;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly string dataRoot;
        private ViewRegistration? panel;
        private string offered="";
        private readonly Dictionary<string,Action> actions=new Dictionary<string,Action>(StringComparer.Ordinal);
        private readonly List<string> cards=new List<string>(),blessings=new List<string>();
        private readonly int[] origins=new int[4];
        private ScopeRef? visible;
        private string key="",revision="",intent="",message="",lastNotice="";
        private int step;
        private const int PageSize=10;
        private int candidatePage,filterStep=-1;
        private string filter="";
        private bool damaged;
        internal OpeningPreparationPanel(AdventureModeService world,IOpeningPreparationApi api,IViewApi views,IChoiceApi choices,string dataRoot)
        {this.world=world;this.api=api;this.views=views;this.choices=choices;this.dataRoot=dataRoot;}
        internal void Attach()
        {
            var a=((IGuiSource)views).Gui.Register(new GuiMapEntry("ModeOpeningEntry","继续整备","",10,
                _=>new GuiEntryState("继续本人的开局整备"),GuiArea.MapAction),ctx=>Open(ctx.Scope),ctx=>world.expeditionChoices?.HasMap!=true&&world.ShowPreparation(ctx.Scope));
            if(!a.IsSuccess)throw new InvalidOperationException(a.Error.Message);
            var b=views.RegisterView(new ViewDefinition("ModeOpeningPanel","1",ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.13f,.08f,.86f,.92f)),GuiControls.MapTheme,GuiWindowKind.MapWindow,"Close"),Render,Click);
            if(!b.IsSuccess)throw new InvalidOperationException(b.Error.Message);panel=b.Value;
        }
        private static ViewComponent Hidden()=>new ViewComponent("Hidden",ComponentKind.Hidden);
        internal Result<Unit> Open(ScopeRef scope)
        {
            if(choices.HasPendingInput)return AdventureModeService.No(CoreErrorCode.Conflict,"请先完成当前选择。");
            if(!world.LocalPreparationPending(scope))return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"本次模式没有开局整备。");
            visible=scope;cachedForm=null;
            current=world.OpeningIdentity(scope) is string id?editors.GetValueOrDefault(id):null;
            return RefreshWindow();
        }
        internal void Offer(ScopeRef scope,string save,string member)
        {
            string identity=scope.InstanceId+"/"+save+"/"+member;
            if(offered==identity||choices.HasPendingInput||Witch.UI.UIManager.Instance is not {} ui||NativeMapTopBar.Visible(ui)==null)return;
            if(Open(scope).IsSuccess)offered=identity;
        }
        internal void Notice(string identity)
        {
            if(visible.HasValue&&!world.ShowPreparation(visible.Value)){YieldToStory();return;}
            if(lastNotice==identity)return;lastNotice=identity;
            cachedForm=null;
            if(visible.HasValue)RefreshWindow();
        }
        internal void Close()
        {visible=null;offered="";actions.Clear();key="";revision="";intent="";message="";lastNotice="";cards.Clear();blessings.Clear();Array.Clear(origins,0,origins.Length);
            var editor=current?.Editor;current=null;cachedForm=null;editorUnavailable=false;ResetEditor(editor);}
        internal bool CanShowStory => !choices.HasPendingInput;
        internal void YieldToStory()
        {
            if(!visible.HasValue)return;
            visible=null;actions.Clear();cachedForm=null;RefreshWindow();
        }
        private string PathFor()=>AtomicFileStore.Resolve(dataRoot,"OpeningDrafts/"+key+".json");
        private void Store()
        {
            if(key.Length==0||damaged)return;
            var body=new JObject{["owner"]=key,["revision"]=revision,["intent"]=intent,["step"]=step,["cards"]=new JArray(cards),
                ["origins"]=new JArray(origins),["blessings"]=new JArray(blessings)};
            string data=body.ToString(Formatting.None);
            var file=PathFor();AtomicFileStore.Write(file,AtomicFileStore.Utf8(new JObject{["version"]=1,["digest"]=AtomicFileStore.Key(data),["data"]=body}.ToString(Formatting.None)));
        }
        private void Restore(OpeningForm form)
        {
            string owner=OpeningOrder.Hash(new[]{form.Mode,form.Save,form.Player});
            if(key==owner&&revision==form.Revision)return;
            key=owner;revision=form.Revision;intent="";message="";damaged=false;step=0;filterStep=-1;
            cards.Clear();blessings.Clear();Array.Clear(origins,0,origins.Length);
            try
            {
                byte[] bytes;
                try{bytes=File.ReadAllBytes(PathFor());}
                catch(FileNotFoundException){return;}catch(DirectoryNotFoundException){return;}
                var document=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));
                if((int?)document["version"]!=1||document["data"] is not JObject body||(string?)body["owner"]!=key||
                    (string?)document["digest"]!=AtomicFileStore.Key(body.ToString(Formatting.None)))throw new InvalidDataException("原草稿的身份或摘要不符。");
                if((string?)body["revision"]!=revision){message="原生开局已变化，请按当前角色重新选择。";return;}
                var values=body["origins"]!.ToObject<int[]>()!;
                if(values.Length!=4)throw new InvalidDataException("原草稿的本源字段不完整。");
                cards.AddRange(body["cards"]!.ToObject<string[]>()!);blessings.AddRange(body["blessings"]!.ToObject<string[]>()!);
                Array.Copy(values,origins,4);step=Math.Max(0,Math.Min(3,(int)body["step"]!));intent=(string?)body["intent"]??"";
            }
            catch(Exception ex)
            {
                damaged=true;message="无法读取本人的草稿。重新填写会替换这份草稿。";
                Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",world.ActiveScope.InstanceId),("reason",ex.GetBaseException()));
            }
        }
        private ViewComponent Render(ViewContext context)
        {
            if(current!=null&&!context.View.Equals(current.Registration.Id))return Hidden();
            actions.Clear();if(!visible.Equals(context.Scope)||!world.WantsOpening(context.Scope))return Hidden();
            ViewComponent Button(string id,string text,Action click,bool enabled=true,GuiActionRole role=GuiActionRole.Standard,bool selected=false)
            {
                if(enabled)actions[id]=click;
                return role switch
                {
                    GuiActionRole.Primary=>GuiControls.Primary(id,text,enabled),
                    GuiActionRole.Danger=>GuiControls.Danger(id,text,enabled),
                    GuiActionRole.Choice=>GuiControls.Choice(id,text,selected,enabled),
                    _=>GuiControls.Action(id,text,enabled)
                };
            }
            var headerNodes=new List<ViewComponent>();
            var footerNodes=new List<ViewComponent>{Button("Close","收起",()=>visible=null),
                Button("Refresh","重新读取状态",()=>{cachedForm=null;message="";world.QueryOpening(context.Scope);})};
            ViewComponent body;
            var read=cachedForm!=null&&current!=null?Result<OpeningForm>.Success(cachedForm):api.GetOpening(context.Scope);
            if(!read.IsSuccess)
            {
                headerNodes.Add(GuiControls.Heading("Title","开局整备"));
                if(message.Length>0)headerNodes.Add(GuiControls.Label("StatusMessage",message));
                body=GuiControls.List("Body",new[]{GuiControls.Label("ReadError",read.Error.Message)});
            }
            else
            {
                var form=read.Value;Restore(form);
                var invalidCards=form.State==OpeningState.Editing
                    ?cards.Except(form.Cards.Select(c=>c.Id)).Distinct(StringComparer.Ordinal).ToArray()
                    :Array.Empty<string>();
                var invalidBlessings=form.State==OpeningState.Editing
                    ?blessings.Except(form.Blessings.Select(c=>c.Id)).Distinct(StringComparer.Ordinal).ToArray()
                    :Array.Empty<string>();
                if(current!=null&&!editorUnavailable&&!damaged&&invalidCards.Length==0&&invalidBlessings.Length==0&&RenderEditor(form) is {} page)
                    return page;
                cachedForm=null;
                if(world.OpeningWaiting)
                    return GuiControls.Workspace("Opening",GuiControls.Heading("Title","开局整备"),
                        GuiControls.List("Body",new[]{GuiControls.Label("Waiting","已提交整备，正在等待房主确认。")}),
                        GuiControls.Row("Footer",footerNodes.ToArray()));
                void AppendInvalidRows(List<ViewComponent> target,string[] ids,bool fromDeck,string keyPrefix)
                {
                    for(int i=0;i<ids.Length;i++)
                    {
                        string badId=ids[i];
                        int count=fromDeck?cards.Count(c=>c==badId):blessings.Count(c=>c==badId);
                        string label=InvalidLabel(badId,fromDeck,i+1)+(count>1?" ×"+count:"");
                        target.Add(GuiControls.Row(keyPrefix+"Row/"+i,GuiControls.Label(keyPrefix+"Name/"+i,label),
                            Button(keyPrefix+"Discard/"+i,"移除失效项",()=>{(fromDeck?cards:blessings).RemoveAll(c=>c==badId);step=0;Edit();},role:GuiActionRole.Danger)));
                    }
                }
                if(form.State!=OpeningState.Editing||damaged)
                {
                    headerNodes.Add(GuiControls.Heading("Title","开局整备"));
                    if(message.Length>0)headerNodes.Add(GuiControls.Label("StatusMessage",message));
                    var stateRows=new List<ViewComponent>();
                    if(form.Detail.Length>0)stateRows.Add(GuiControls.Label("FormDetail",form.Detail));
                    else if(form.State!=OpeningState.Editing)stateRows.Add(GuiControls.Label("StateFallback","当前整备已处理。"));
                    if(form.State==OpeningState.Editing&&damaged)
                        stateRows.Add(Button("ResetDraft","重新填写个人草稿",()=>{damaged=false;cards.Clear();blessings.Clear();Array.Clear(origins,0,origins.Length);step=0;Edit();},role:GuiActionRole.Danger));
                    if(invalidCards.Length>0||invalidBlessings.Length>0)
                    {
                        stateRows.Add(GuiControls.Section("InvalidSection","已失效的草稿选项"));
                        AppendInvalidRows(stateRows,invalidCards,true,"InvalidCard");
                        AppendInvalidRows(stateRows,invalidBlessings,false,"InvalidBlessing");
                    }
                    if(stateRows.Count==0)stateRows.Add(GuiControls.Label("EmptyState","当前没有可操作项。"));
                    body=GuiControls.List("Body",stateRows);
                }
                else
                {
                    if(step==0&&!form.ChooseDeck)step++;
                    if(step==1&&!form.ChooseOrigins)step++;
                    if(step==2&&!form.ChooseBlessings)step++;
                    int previous=step-1;
                    while(previous>=0&&(previous==0&&!form.ChooseDeck||previous==1&&!form.ChooseOrigins||previous==2&&!form.ChooseBlessings))previous--;
                    bool canBack=step>0&&previous>=0;
                    bool valid=invalidCards.Length==0&&invalidBlessings.Length==0;
                    void Advance(){step++;Store();}
                    string stepTitle=step switch{0=>"开局整备 · 开局牌组",1=>"开局整备 · 分配本源",2=>"开局整备 · 开局祝福",_=>"开局整备 · 确认整备"};
                    headerNodes.Add(GuiControls.Heading("Title",stepTitle));
                    if(step==0&&world.OpeningThemes(context.Scope) is {Count:>0} themes)
                    {
                        var options=themes.Where(t=>t.Cards.Count==form.Rules.DeckSize&&
                            (t.RequiredPack==null||form.Packs.Contains(t.RequiredPack,StringComparer.OrdinalIgnoreCase))&&
                            t.Cards.All(id=>form.Cards.Any(c=>c.Id==id))).ToArray();
                        headerNodes.Add(GuiControls.Label("PresetHint","选择整套起始牌后，再确认本人的牌组。"));
                        body=GuiControls.List("Body",options.Select((theme,index)=>Button("Preset/"+index,theme.Title,()=>{
                            cards.Clear();cards.AddRange(theme.Cards);step=3;Edit();
                        },role:GuiActionRole.Choice,selected:theme.Cards.SequenceEqual(cards))).ToArray());
                    }
                    else if(step==0||step==2)
                    {
                        bool deck=step==0;var picked=deck?cards:blessings;var pool=deck?form.Cards:form.Blessings;
                        int quota=deck?form.Rules.DeckSize:form.Rules.BlessingsPerTier.Values.Sum();
                        bool TierFull(OpeningCandidate c)=>!deck&&(!form.Rules.BlessingsPerTier.TryGetValue(c.Tier,out int limit)||
                            picked.Count(v=>pool.Any(x=>x.Id==v&&x.Tier==c.Tier))>=limit);
                        headerNodes.Add(GuiControls.Label("QuotaSummary",(deck?"已选牌组 ":"已选祝福 ")+picked.Count+" / "+quota+
                            (deck?"":form.Rules.BlessingsPerTier.Count==0?"":"　"+string.Join("　",form.Rules.BlessingsPerTier.OrderByDescending(q=>q.Key).Select(q=>
                                q.Key+"阶 "+picked.Count(id=>pool.Any(c=>c.Id==id&&c.Tier==q.Key))+"/"+q.Value)))));
                        if(form.Detail.Length>0)headerNodes.Add(GuiControls.Label("FormDetail",form.Detail));
                        if(message.Length>0)headerNodes.Add(GuiControls.Label("StatusMessage",message));
                        if(filterStep!=step){filter="";candidatePage=0;filterStep=step;}
                        var matches=pool.Where(c=>filter.Length==0||c.Name.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0);
                        if(!deck)matches=matches.OrderByDescending(c=>c.Tier).ThenBy(c=>c.Name,StringComparer.Ordinal);
                        var available=matches.ToArray();
                        int pages=Math.Max(1,(available.Length+PageSize-1)/PageSize);
                        candidatePage=Math.Clamp(candidatePage,0,pages-1);
                        var candRows=new List<ViewComponent>();
                        for(int i=candidatePage*PageSize;i<Math.Min(available.Length,(candidatePage+1)*PageSize);i++)
                        {
                            var current=available[i];string id=current.Id;int count=picked.Count(v=>v==id);
                            bool canAdd=picked.Count<quota&&!TierFull(current);
                            bool canRemove=count>0;
                            string title=current.Name+(deck?"":" · "+current.Tier+"阶")+(count>0?" ×"+count:"");
                            candRows.Add(GuiControls.Row("CandRow/"+i,
                                Button("CandAdd/"+i,title,()=>{picked.Add(id);Edit();},enabled:canAdd,role:GuiActionRole.Choice,selected:count>0)
                                    .WithArtwork(new SelectionArtwork(deck?Api.Content.ContentKind.Card:Api.Content.ContentKind.Blessing,id)),
                                Button("CandSub/"+i,"－",()=>{picked.Remove(id);Edit();},enabled:canRemove)));
                        }
                        if(candRows.Count==0)candRows.Add(GuiControls.Label("CandidatesEmpty",filter.Length>0?"没有匹配的候选。":deck?"当前没有可选卡牌。":"当前没有可选祝福。"));
                        var pickedRows=new List<ViewComponent>();
                        var groups=picked.GroupBy(v=>v,StringComparer.Ordinal).ToArray();
                        int invalidIndex=0;
                        for(int p=0;p<groups.Length;p++)
                        {
                            string id=groups[p].Key;int count=groups[p].Count();
                            var current=pool.FirstOrDefault(v=>v.Id==id);
                            if(current!=null)
                            {
                                bool canAdd=picked.Count<quota&&!TierFull(current);
                                string label=current.Name+(deck?"":" · "+current.Tier+"阶")+" ×"+count;
                                pickedRows.Add(GuiControls.Row("PickRow/"+p,GuiControls.Label("PickName/"+p,label),
                                    Button("PickSub/"+p,"－",()=>{picked.Remove(id);Edit();},enabled:true),
                                    Button("PickAdd/"+p,"＋",()=>{picked.Add(id);Edit();},enabled:canAdd)));
                            }
                            else
                            {
                                string label=InvalidLabel(id,deck,++invalidIndex)+(count>1?" ×"+count:"");
                                pickedRows.Add(GuiControls.Row("PickInvalidRow/"+p,GuiControls.Label("PickInvalid/"+p,label),
                                    Button("PickDiscard/"+p,"移除",()=>{picked.RemoveAll(c=>c==id);step=0;Edit();},role:GuiActionRole.Danger)));
                            }
                        }
                        var otherInvalid=deck?invalidBlessings:invalidCards;
                        if(otherInvalid.Length>0)
                        {
                            pickedRows.Add(GuiControls.Section("OtherInvalidTitle",deck?"已失效祝福":"已失效卡牌"));
                            AppendInvalidRows(pickedRows,otherInvalid,!deck,"OtherInvalid");
                        }
                        if(pickedRows.Count==0)pickedRows.Add(GuiControls.Label("PickedEmpty",deck?"尚未选择开局卡牌。":"尚未选择开局祝福。"));
                        var leftPane=new ViewComponent("CandidatesPane",ComponentKind.Column,children:new[]{
                            GuiControls.Search("Filter",filter,deck?"搜索卡牌":"搜索祝福",step+1),
                            GuiControls.List("CandidatesList/"+candidatePage,candRows),
                            GuiControls.TableRow("CandidateNav",
                                Button("PrevCandidates","上一页",()=>candidatePage--,candidatePage>0),
                                GuiControls.Label("CandidatesTitle",(candidatePage+1)+" / "+pages+"　共 "+available.Length+" 项"),
                                Button("NextCandidates","下一页",()=>candidatePage++,candidatePage+1<pages))});
                        var rightPane=new ViewComponent("PickedPane",ComponentKind.Column,children:new[]{
                            GuiControls.Section("PickedTitle",(deck?"已选牌组":"已选祝福")+"（"+picked.Count+" / "+quota+"）"),
                            GuiControls.List("PickedList",pickedRows)});
                        body=GuiControls.SplitColumns("Split",leftPane,rightPane);
                        footerNodes.Add(Button("Back","上一步",()=>{step=previous;Store();},enabled:canBack));
                        footerNodes.Add(Button("Next","下一步",Advance,enabled:valid&&picked.Count==quota,role:GuiActionRole.Primary));
                    }
                    else if(step==1)
                    {
                        headerNodes.Add(GuiControls.Label("QuotaSummary","已分配　"+origins.Sum()+" / "+form.AvailablePoints));
                        if(form.Detail.Length>0)headerNodes.Add(GuiControls.Label("FormDetail",form.Detail));
                        if(message.Length>0)headerNodes.Add(GuiControls.Label("StatusMessage",message));
                        var originRows=new List<ViewComponent>
                        {
                            GuiControls.TableRow("OriginsHeader",GuiControls.Section("ColAttr","本源"),GuiControls.Section("ColValue","当前 / 上限"),
                                GuiControls.Section("ColMinus","减少"),GuiControls.Section("ColPlus1","＋1"),GuiControls.Section("ColPlus5","＋5"))
                        };
                        for(int i=0;i<form.Origins.Count;i++)
                        {
                            int at=i;var o=form.Origins[i];
                            string attr=i<OriginLabels.Length?OriginLabels[i]:o.Name;
                            bool canMinus=origins[i]>0;
                            bool canPlus=origins[i]<o.Room&&origins.Sum()<form.AvailablePoints;
                            void Add(int amount){origins[at]+=Math.Min(amount,Math.Min(o.Room-origins[at],form.AvailablePoints-origins.Sum()));Edit();}
                            originRows.Add(GuiControls.TableRow("OriginRow/"+i,
                                GuiControls.Label("OriginName/"+i,attr),
                                GuiControls.Label("OriginVal/"+i,o.Current+(origins[i]>0?" + "+origins[i]:"")+" / "+o.Maximum),
                                Button("Minus/"+i,"－1",()=>{origins[at]--;Edit();},enabled:canMinus),
                                Button("Plus/"+i,"＋1",()=>Add(1),enabled:canPlus),
                                Button("More/"+i,"＋5",()=>Add(5),enabled:canPlus)));
                        }
                        if(invalidCards.Length>0||invalidBlessings.Length>0)
                        {
                            originRows.Add(GuiControls.Section("InvalidOriginsTitle","已失效的草稿选项"));
                            AppendInvalidRows(originRows,invalidCards,true,"InvalidCard");
                            AppendInvalidRows(originRows,invalidBlessings,false,"InvalidBlessing");
                        }
                        body=GuiControls.List("OriginsList",originRows);
                        footerNodes.Add(Button("Back","上一步",()=>{step=previous;Store();},enabled:canBack));
                        footerNodes.Add(Button("Next","下一步",Advance,enabled:valid&&origins.Sum()==form.AvailablePoints,role:GuiActionRole.Primary));
                    }
                    else
                    {
                        if(form.Detail.Length>0)headerNodes.Add(GuiControls.Label("FormDetail",form.Detail));
                        if(message.Length>0)headerNodes.Add(GuiControls.Label("StatusMessage",message));
                        var confirmRows=new List<ViewComponent>{GuiControls.Section("ConfirmHeading","请核对以下选择")};
                        if(form.ChooseDeck)confirmRows.Add(GuiControls.Label("ConfirmDeck","牌组（"+cards.Count+" / "+form.Rules.DeckSize+"）　"+Names(cards,form.Cards)));
                        if(form.ChooseOrigins)confirmRows.Add(GuiControls.Label("ConfirmOrigins","本源（"+origins.Sum()+" / "+form.AvailablePoints+"）　"+
                            string.Join("　",origins.Select((n,i)=>(i<OriginLabels.Length?OriginLabels[i]:form.Origins[i].Name)+" +"+n))));
                        if(form.ChooseBlessings)confirmRows.Add(GuiControls.Label("ConfirmBlessings","祝福（"+blessings.Count+" / "+form.Rules.BlessingsPerTier.Values.Sum()+"）　"+Names(blessings,form.Blessings)));
                        if(invalidCards.Length>0||invalidBlessings.Length>0)
                        {
                            confirmRows.Add(GuiControls.Section("InvalidConfirmTitle","已失效的草稿选项"));
                            AppendInvalidRows(confirmRows,invalidCards,true,"InvalidCard");
                            AppendInvalidRows(confirmRows,invalidBlessings,false,"InvalidBlessing");
                        }
                        body=GuiControls.List("ConfirmList",confirmRows);
                        footerNodes.Add(Button("Back","上一步",()=>{step=previous;Store();},enabled:canBack));
                        footerNodes.Add(Button("Submit",intent.Length==0?"提交本次角色整备":"继续上次提交",()=>{
                            if(intent.Length==0)intent=Guid.NewGuid().ToString("N");Store();
                            var pick=new OpeningSelection(cards,OpeningBaseline.Names.Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>origins[x.i]),blessings);
                            var result=api.SubmitOpening(context.Scope,revision,pick,intent);
                            message=result.IsSuccess?"已提交，等待确认。":result.Error.Message;
                        },enabled:valid,role:GuiActionRole.Primary));
                    }
                }
            }
            var header=new ViewComponent("Header",ComponentKind.Column,children:headerNodes);
            var footer=GuiControls.Row("Footer",footerNodes.ToArray());
            return GuiControls.Workspace("Opening",header,body,footer);
        }
        private static string ResolveNameFallback(string id)
        {
            string localized=ExpeditionGrant.DisplayName(id);
            return !string.IsNullOrWhiteSpace(localized)&&localized!=id?localized:"已失效选项";
        }
        private static string InvalidLabel(string id,bool fromDeck,int index)
        {
            string localized=ExpeditionGrant.DisplayName(id);
            if(!string.IsNullOrWhiteSpace(localized)&&localized!=id)return localized;
            return (fromDeck?"已失效卡牌":"已失效祝福")+" #"+index;
        }
        private static string Names(IEnumerable<string> ids,IReadOnlyList<OpeningCandidate> pool)=>
            string.Join("、",ids.GroupBy(v=>v,StringComparer.Ordinal).Select(g=>(pool.FirstOrDefault(v=>v.Id==g.Key)?.Name??ResolveNameFallback(g.Key))+(g.Count()>1?" ×"+g.Count():"")));
        private void Edit(){intent="";message="";Store();}
        private Result<Unit> Click(ViewContext context,ViewAction action)
        {
            if(visible.Equals(context.Scope)&&action.Key=="Filter"&&step==filterStep&&panel!=null)
            {
                filter=action.Value??"";candidatePage=0;return RefreshWindow();
            }
            if(!visible.Equals(context.Scope)||!actions.TryGetValue(action.Key,out var apply))return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原整备窗口已关闭。");
            try{apply();}catch(Exception ex)
            {
                message=AdventureModeService.OpeningNotice(ex.GetBaseException().Message);
                Diag.For(world.Log,"mode.opening-pending")?.Write(("scope",context.Scope.InstanceId),("reason",ex.GetBaseException()));
            }
            return RefreshWindow();
        }
    }
}
