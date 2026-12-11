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
    internal sealed class OpeningPreparationPanel
    {
        private const int PageSize=10;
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
        private int step,page;
        private bool damaged;
        internal OpeningPreparationPanel(AdventureModeService world,IOpeningPreparationApi api,IViewApi views,IChoiceApi choices,string dataRoot)
        {this.world=world;this.api=api;this.views=views;this.choices=choices;this.dataRoot=dataRoot;}
        internal void Attach()
        {
            var a=((IGuiSource)views).Gui.Register(new GuiMapEntry("ModeOpeningEntry","继续整备","",10,
                _=>new GuiEntryState("继续本人的开局整备"),GuiArea.MapAction),ctx=>Open(ctx.Scope),ctx=>world.ShowPreparation(ctx.Scope));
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
            visible=scope;return panel==null?AdventureModeService.Ok():views.Refresh(panel);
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
            if(visible.HasValue&&panel!=null)views.Refresh(panel);
        }
        internal void Close()
        {visible=null;offered="";actions.Clear();key="";revision="";intent="";message="";lastNotice="";cards.Clear();blessings.Clear();Array.Clear(origins,0,origins.Length);}
        internal bool CanShowStory => !choices.HasPendingInput;
        internal void YieldToStory()
        {
            if(!visible.HasValue)return;
            visible=null;actions.Clear();if(panel!=null)views.Refresh(panel);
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
            key=owner;revision=form.Revision;intent="";message="";page=0;damaged=false;step=0;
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
            catch(Exception ex){damaged=true;message="个人草稿需要核对　"+ex.GetBaseException().Message;}
        }
        private ViewComponent Render(ViewContext context)
        {
            actions.Clear();if(!visible.Equals(context.Scope)||!world.WantsOpening(context.Scope))return Hidden();
            var rows=new List<ViewComponent>();
            void Label(string text)=>rows.Add(new ViewComponent("L"+rows.Count,ComponentKind.Text,text));
            void Button(string id,string text,Action click){actions[id]=click;rows.Add(new ViewComponent(id,ComponentKind.Button,text));}
            var read=api.GetOpening(context.Scope);
            if(!read.IsSuccess)Label(read.Error.Message);
            else
            {
                var form=read.Value;Restore(form);
                if(form.Detail.Length>0)Label(form.Detail);
                if(form.State==OpeningState.Editing&&!damaged)
                {
                    if(step==0&&!form.ChooseDeck)step++;
                    if(step==1&&!form.ChooseOrigins)step++;
                    if(step==2&&!form.ChooseBlessings)step++;
                    if(step==0||step==2)
                    {
                        bool deck=step==0;var picked=deck?cards:blessings;var pool=deck?form.Cards:form.Blessings;
                        int quota=deck?form.Rules.DeckSize:form.Rules.BlessingsPerTier.Values.Sum();
                        Label((deck?"开局牌组":"开局祝福")+"　"+picked.Count+" / "+quota);
                        if(!deck)Label(string.Join("　",form.Rules.BlessingsPerTier.OrderByDescending(q=>q.Key).Select(q=>
                            q.Key+"阶 "+picked.Count(id=>pool.Any(c=>c.Id==id&&c.Tier==q.Key))+"/"+q.Value)));
                        var available=deck?pool:pool.OrderByDescending(c=>c.Tier).ThenBy(c=>c.Name,StringComparer.Ordinal).ToArray();
                        int last=Math.Max(0,(available.Count-1)/PageSize);page=Math.Min(page,last);
                        int n=0;
                        foreach(var option in available.Skip(page*PageSize).Take(PageSize))
                        {
                            var current=option;string id=current.Id;int count=picked.Count(v=>v==id);
                            string title=current.Name+(deck?"":"　"+current.Tier+"阶")+(count>0?" ×"+count:"");
                            Button("Add"+n,"＋ "+title,()=>{
                                if(picked.Count>=quota||!deck&&picked.Count(v=>pool.Any(c=>c.Id==v&&c.Tier==current.Tier))>=form.Rules.BlessingsPerTier[current.Tier])
                                {message="当前配额已满，可先移除一项。";return;}
                                picked.Add(id);Edit();});
                            if(count>0)Button("Remove"+n,"－ "+current.Name,()=>{picked.Remove(id);Edit();});
                            n++;
                        }
                        if(page>0)Button("PreviousPage","上一页",()=>page--);
                        if(page<last)Button("NextPage","下一页",()=>page++);
                        if(picked.Count==quota)Button("Next","确认本页选择",()=>{step++;page=0;Edit();});
                    }
                    else if(step==1)
                    {
                        Label("分配本源　"+origins.Sum()+" / "+form.AvailablePoints);
                        for(int i=0;i<form.Origins.Count;i++)
                        {
                            int at=i;var o=form.Origins[i];
                            Label(OriginLabels[i]+"　"+o.Current+" + "+origins[i]+" / "+o.Maximum);
                            if(origins[i]>0)Button("Minus"+i,"－1 "+OriginLabels[i],()=>{origins[at]--;Edit();});
                            void Add(int amount){origins[at]+=Math.Min(amount,Math.Min(o.Room-origins[at],form.AvailablePoints-origins.Sum()));Edit();}
                            if(origins[i]<o.Room&&origins.Sum()<form.AvailablePoints)
                            {Button("Plus"+i,"＋1 "+OriginLabels[i],()=>Add(1));Button("More"+i,"＋5 "+OriginLabels[i],()=>Add(5));}
                        }
                        if(origins.Sum()==form.AvailablePoints)Button("Next","确认本源分配",()=>{step++;page=0;Edit();});
                    }
                    else
                    {
                        if(form.ChooseDeck)Label("牌组　"+Names(cards,form.Cards));
                        if(form.ChooseOrigins)Label("本源　"+string.Join("　",origins.Select((n,i)=>OriginLabels[i]+" +"+n)));
                        if(form.ChooseBlessings)Label("祝福　"+Names(blessings,form.Blessings));
                        Button("Submit",intent.Length==0?"提交本次角色整备":"按原意图再次查询并提交",()=>{
                            if(intent.Length==0)intent=Guid.NewGuid().ToString("N");Store();
                            var pick=new OpeningSelection(cards,OpeningBaseline.Names.Select((name,i)=>(name,i)).ToDictionary(x=>x.name,x=>origins[x.i]),blessings);
                            var result=api.SubmitOpening(context.Scope,revision,pick,intent);
                            message=result.IsSuccess?"已提交，等待原生角色对账。":result.Error.Message;
                        });
                    }
                    if(step>0)Button("Back","回到上一项",()=>{
                        int previous=step-1;
                        while(previous>=0&&(previous==0&&!form.ChooseDeck||previous==1&&!form.ChooseOrigins||previous==2&&!form.ChooseBlessings))previous--;
                        if(previous>=0){step=previous;page=0;Store();}
                    });
                }
                if(form.Intent!=null)Label("原操作 "+form.Intent);
                if(form.State==OpeningState.Editing)
                {
                    var invalid=cards.Except(form.Cards.Select(c=>c.Id)).Concat(blessings.Except(form.Blessings.Select(c=>c.Id))).Distinct().ToArray();
                    if(invalid.Length>0)Label("以下选项已不可用，可移除后重新选择。");
                    foreach(string id in invalid)Button("Discard"+actions.Count,"移除失效项　"+id,()=>{
                        cards.RemoveAll(c=>c==id);blessings.RemoveAll(c=>c==id);step=page=0;Edit();
                    });
                    if(damaged)Button("ResetDraft","重新填写个人草稿",()=>{
                        damaged=false;cards.Clear();blessings.Clear();Array.Clear(origins,0,origins.Length);step=page=0;Edit();
                    });
                }
            }
            if(message.Length>0)Label(message);
            Button("Refresh","重新读取状态",()=>{});
            Button("Close","收起",()=>visible=null);
            return new ViewComponent("Opening",ComponentKind.Scroll,children:rows);
        }
        private static string Names(IEnumerable<string> ids,IReadOnlyList<OpeningCandidate> pool)=>
            string.Join("、",ids.GroupBy(v=>v,StringComparer.Ordinal).Select(g=>(pool.FirstOrDefault(v=>v.Id==g.Key)?.Name??g.Key)+(g.Count()>1?" ×"+g.Count():"")));
        private void Edit(){intent="";message="";Store();}
        private Result<Unit> Click(ViewContext context,ViewAction action)
        {
            if(!visible.Equals(context.Scope)||!actions.TryGetValue(action.Key,out var apply))return AdventureModeService.No(CoreErrorCode.ScopeClosed,"原整备窗口已关闭。");
            try{apply();}catch(Exception ex){message=ex.GetBaseException().Message;}
            return panel==null?AdventureModeService.Ok():views.Refresh(panel);
        }
    }
}
