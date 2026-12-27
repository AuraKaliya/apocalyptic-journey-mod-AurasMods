using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Mark=Aura.Core.Api.GUI.ConversationSheet.Mark;
using Item=Aura.Core.Api.GUI.ConversationSheet.Item;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private enum ChatPage { Talk, Route, Options, Outcome, Log, Sources, More, Goal, Erase, Preview, Feedback, FeedbackNote }
    private sealed class ChatDraft
    {
        internal string Text="",Stamp="",Quote="";
        internal bool Deep;
        internal void Clear(){Text=Stamp=Quote="";}
    }
    private ChatDraft composer=new();
    private readonly Dictionary<string,Action> chatActions=new(StringComparer.Ordinal);
    private ScopeRef? chatBattle;
    private OwnerRef chatOwner;
    private ChatPage chatPage;
    private bool expanded;
    private string chatError="",note="";
    private int selected=-1,basis=-1;
    private string filterHand="";
    private int optionPage;
    private AdviceIssue issue;
    private string feedbackStamp="";
    private long feedbackPlan;
    private static readonly string[] IssueNames={"出牌顺序","目标选择","遗漏联动","数值试算","局面已变","误解意图","其他问题"};
    private bool comparisonDetails;
    private TacticalReport? chat;
    private TacticalOptions? profile;
    private void ResetChat()
    {
        chatBattle=null;composer=new ChatDraft();chatActions.Clear();chat=null;profile=null;expanded=false;
        chatPage=ChatPage.Talk;chatError=note=hint="";selected=basis=-1;
    }
    private string ChatRevision(Result<TacticalReport> read)
    {
        if(!read.IsSuccess)return read.Error.Message;
        var r=read.Value;
        return r.StateKey+"\n"+r.Pending+"\n"+r.Messages.Length+"\n"+r.Messages.LastOrDefault()+"\n"+
            r.Alert+"\n"+r.Activity+"\n"+r.Muted+"\n"+r.Usage+"\n"+r.PartialText+"\n"+r.Strategy+"\n"+
            r.PilotStatus+"\n"+r.Piloting+"\n"+r.IntentOffer+"\n"+r.AppliedIntent+"\n"+r.TraceStatus+"\n"+
            r.RouteOrigin+"\n"+r.PlanVersion+"\n"+r.ChangeReason+"\n"+r.Comparing+"\n"+r.Comparison?.Alternative+"\n"+r.Performance+"\n"+string.Join("\n",r.Route.Select(x=>x.Action+" "+x.Target+" "+x.HandInstance));
    }
    private bool Editing=>chatPage is ChatPage.Goal or ChatPage.FeedbackNote;
    private ViewComponent Hint(ViewContext c)
    {
        var cfg=api.Load();
        watchHud=cfg.IsSuccess&&cfg.Value.Advisor;
        if(!watchHud){ResetChat();return Hidden();}
        if(chatBattle?.Equals(c.Scope)!=true||!chatOwner.Equals(scopes.LocalPlayer))
        {
            ResetChat();chatBattle=c.Scope;chatOwner=scopes.LocalPlayer;
        }
        profile=cfg.Value;
        var read=api.Inspect(c.Scope);hint=ChatRevision(read);
        var old=chat;chat=read.IsSuccess?read.Value:null;
        if(old?.StateKey!=chat?.StateKey)selected=-1;
        if(chatPage is ChatPage.Options or ChatPage.Outcome&&
            (old?.StateKey!=chat?.StateKey||old?.PlanVersion!=chat?.PlanVersion))
        {PageTo(ChatPage.Route);chatError="战况已更新，请重新比较。";}
        if(basis>=0&&(chat==null||basis>=chat.Conversation.Length||old==null||basis>=old.Conversation.Length||
            old.Conversation[basis].Text!=chat.Conversation[basis].Text||old.Conversation[basis].Basis!=chat.Conversation[basis].Basis))basis=-1;
        var d=composer;
        int model=d.Deep?profile.DeepModel:profile.AdviceModel;
        string mode=model<0?"本地问答":(d.Deep?"深度模型 · ":"咨询模型 · ")+profile.Models[model].Name.Trim();
        string title="战术顾问",sub="本场问答 · "+mode,placeholder=model<0?"输入牌名，或点上方问法":"提问或说打法，可能计费";
        string submit="发送";
        var lines=new List<Item>();var tools=new List<Item>();
        chatActions.Clear();
        static string DisplayText(string s)=>s.Length<=17800?s:s.Substring(0,char.IsHighSurrogate(s[17799])?17799:17800)+"…（余下内容已省略）";
        void Tool(string key,string text,Action click,Mark icon=Mark.None)
        {
            tools.Add(new Item(text,key).WithIcon(icon));chatActions.Add(key,click);
        }
        void Choice(string key,string text,string action,Action click)
        {
            lines.Add(new Item(DisplayText(text),key,action));chatActions.Add(key,click);
        }
        void Preset(string question)
        {
            if(d.Text.Length!=0){chatError="请先处理输入框里的草稿。";return;}
            d.Text=question;PageTo(ChatPage.Talk);
        }
        var r=chat;
        if(r==null)
        {
            lines.Add(new Item("正在等待可读取的战局。暂时不会发送问题。"));
            Tool("Settings","战术设置",()=>Open(c.Scope));
        }
        else if(chatPage==ChatPage.Talk)
        {
            if(r.Conversation.Length==0)
            {
                sub=model<0?"本地速览":"本地速览 · 可问 "+profile.Models[model].Name.Trim();
                if(r.RouteOrigin=="本人选择")sub="本地速览 · 已采用你的首选";
                lines.Add(new Item(DisplayText(r.Hint)));
            }
            else if(r.Route.Length>0)sub="下一步 · "+r.Route[0].Action+(r.Route[0].Target==""?"":" → "+r.Route[0].Target);
            if(model>=0&&d.Text.Length>0)sub=mode+" · 发送可能计费";
            if(r.Piloting)sub=r.PilotStatus;
            for(int i=0;i<r.Conversation.Length;i++)
            {
                var entry=r.Conversation[i];int index=i;
                string value=DisplayText(entry.Text);
                if((model>=0||entry.FromModel)&&!entry.Player)
                    value=(entry.FromModel?"模型答复 · ":"本地 · ")+value;
                if(entry.Outdated&&!entry.Player)value="局面已变 · 当时的分析\n"+value;
                if(entry.Outdated&&entry.Question.Length>0)
                {
                    if(entry.Basis!="")chatActions.Add("Basis"+i,()=>basis=basis==index?-1:index);
                    lines.Add(entry.Basis==""?new Item(value,"Review"+i,"带回问题重看",dim:true):
                        new Item(value,"Basis"+i,basis==i?"收起依据":"查看依据",dim:true).WithObject("Review"+i,"带回问题重看","仅恢复原问题，请核对当前战局","带回重看"));
                    chatActions.Add("Review"+i,()=>
                    {
                        if(d.Text.Length!=0||d.Quote.Length!=0){chatError="请先处理输入框里的草稿。";return;}
                        var original=entry.Question;
                        int close=original.StartsWith("【",StringComparison.Ordinal)?original.IndexOf('】'):-1;
                        d.Text=close<0?original:original.Substring(close+1);d.Deep=entry.Deep;
                        if(close>=0){d.Quote=original.Substring(0,close+1);d.Stamp="";}
                        chatError="请按当前局面核对目标，确认后再发送。";
                    });
                }
                else if(entry.Basis.Length>0||!entry.Outdated&&entry.HandInstance!="")
                {
                    var card=entry.Outdated||entry.HandInstance==""?null:r.References.FirstOrDefault(x=>x.HandInstance==entry.HandInstance);
                    if(entry.Basis.Length>0)
                    {
                        lines.Add(new Item(value,"Basis"+i,basis==i?"收起详情":entry.Readings.Count>0?"逐步查看":"查看依据",dim:entry.Outdated));
                        chatActions.Add("Basis"+i,()=>basis=basis==index?-1:index);
                    }
                    else lines.Add(new Item(value));
                    if(card!=null)
                    {
                        lines[lines.Count-1]=lines.Last().WithObject("Find"+i,card.Label,card.Description);
                        chatActions.Add("Find"+i,()=>CheckChat(api.LocateCard(c.Scope,r.StateKey,card.HandInstance)));
                    }
                }
                else lines.Add(new Item(value,own:entry.Player,dim:entry.Outdated));
                if(entry.Readings.Count!=0)
                    lines[lines.Count-1]=lines.Last().WithReadings(entry.Readings.Select(x=>
                        new ConversationSheet.Reading(x.Name,x.Before,x.After,x.Resource switch
                        {
                            TacticalResource.Power=>Mark.Energy,TacticalResource.Shield=>Mark.Shield,TacticalResource.Health=>Mark.Heart,_=>Mark.None
                        })),"自身");
                if(basis==i&&entry.Basis!="")lines[lines.Count-1]=lines.Last().WithDetail(DisplayText(entry.Basis));
            }
            if(r.Pending)lines.Add(new Item(r.PartialText.Length!=0?"解释生成中 · 以本地计划为准\n"+r.PartialText:
                r.Activity.Length==0?"正在分析… 可以收起窗口继续行动。":r.Activity,dim:true));
            if(r.Automatic&&model>=0)lines.Add(new Item("发送问题会停止自动分析，已发请求可能计费。",dim:true));
            if(d.Quote!="")
            {
                bool stale=d.Stamp!=r.StateKey;
                Choice("Unquote",(stale?"局面已变，请重新引用\n":"准备引用 · ")+d.Quote,"移除引用",()=>d.Quote=d.Stamp="");
            }
            if(r.AppliedIntent!="")Choice("RevokeIntent","本场打法 · "+r.AppliedIntent,"撤回",()=>
                CheckChat(api.SetPreference(c.Scope,r.StateKey,r.PlanVersion,null)));
            if(r.IntentOffer!="")Choice("ApplyIntent","建议调整 · "+r.IntentOffer,"本场应用",()=>
                CheckChat(api.SetPreference(c.Scope,r.StateKey,r.PlanVersion,r.IntentOffer)));
            if(r.Candidates.Any(x=>x.Suggested&&!x.Current))
                Choice("ShowSuggestion","有一条已复核的备选路线","比较",()=>{filterHand="";optionPage=0;PageTo(ChatPage.Options);});
            if(!r.Piloting&&r.PilotStatus!="")lines.Add(new Item(r.PilotStatus,dim:true));
            if(r.TraceStatus!="")lines.Add(new Item(r.TraceStatus));
            Tool("Plan","计划",()=>PageTo(ChatPage.Route),Mark.Paths);
            if(r.Piloting)Tool("StopPilot","接管",()=>CheckChat(api.SetPilot(c.Scope,r.StateKey,r.PlanVersion,false)),Mark.Star);
            else Tool("Suggest","为什么",()=>Local(TacticalQuery.Advice),Mark.Star);
            Tool("Forecast","试算",()=>Local(TacticalQuery.Forecast),Mark.Steps);
            Tool("Refs","引用",()=>PageTo(ChatPage.Sources),Mark.Quote);
            if(r.Pending)Tool("Stop","取消",()=>CheckChat(api.Cancel(c.Scope,false)));
            else Tool("More","更多",()=>PageTo(ChatPage.More),Mark.More);
        }
        else
        {
            Tool("Return",chatPage==ChatPage.Route?"返回":"返回对话",()=>PageTo(ChatPage.Talk));
            sub="仅本人可见 · "+title;
            switch(chatPage)
            {
                case ChatPage.Route:
                    title="回合计划";
                    sub=r.Route.Length==0?"等待可行动的局面":r.RouteOrigin+" · 随出牌更新";
                    if(r.PilotStatus!="")lines.Add(new Item(r.PilotStatus,dim:!r.Piloting));
                    if(r.AppliedIntent!="")lines.Add(new Item("本场打法 · "+r.AppliedIntent));
                    lines.Add(new Item(DisplayText(r.Strategy)));
                    if(r.Risk.Length!=0)lines.Add(new Item(r.Risk));
                    if(r.ChangeReason.Length!=0)lines.Add(new Item(r.ChangeReason,dim:true));
                    if(r.Route.Length==0)lines.Add(new Item(r.Hint,dim:true));
                    for(int i=0;i<r.Route.Length;i++)
                    {
                        var step=r.Route[i];string key="Step"+i;
                        string text=(i+1)+"　"+step.Action+(step.Target==""?"":"  →  "+step.Target);
                        string detail=step.RemainingPower.HasValue?"剩余 "+step.RemainingPower+" 魔能":
                            step.Cost.HasValue&&step.Cost>0?"消耗 "+step.Cost+" 魔能":"";
                        if(step.Condition!="")detail+=(detail!=""?" · ":"")+step.Condition;
                        var row=new Item(text+(detail==""?"":"\n"+detail));
                        if(step.HandInstance.Length!=0)
                        {
                            row=row.WithObject(key,"定位手牌",step.Action);
                            chatActions.Add(key,()=>CheckChat(api.LocateCard(c.Scope,r.StateKey,step.HandInstance)));
                        }
                        lines.Add(row);
                    }
                    Tool("Compare","备选",()=>{filterHand="";optionPage=0;PageTo(ChatPage.Options);});
                    Tool("Log","记录",()=>PageTo(ChatPage.Log));
                    Tool("Feedback","反馈",()=>PageTo(ChatPage.Feedback));
                    if(profile.EnablePilot&&(r.Piloting||!r.Muted&&r.Route.Length!=0))
                        Tool(r.Piloting?"StopPilot":"StartPilot",r.Piloting?"接管":profile.PilotWholeBattle?"本场代理":"回合代理",()=>
                        {
                            if(CheckChat(api.SetPilot(c.Scope,r.StateKey,r.PlanVersion,!r.Piloting)))PageTo(ChatPage.Talk);
                        },Mark.Star);
                    break;
                case ChatPage.Options:
                    title=r.Candidates.Any(x=>x.Suggested)?"比较备选路线":"如果先打这张";
                    sub="本机比较 · 当前费用与目标";
                    Tool("Plan","回合计划",()=>PageTo(ChatPage.Route),Mark.Paths);
                    var primary=r.Candidates.FirstOrDefault(x=>x.Current);
                    if(primary!=null)lines.Add(new Item("当前首步\n"+primary.Title));
                    var alternatives=r.Candidates.Where(x=>!x.Current&&(filterHand==""||x.HandInstance==filterHand)).ToArray();
                    const int perPage=32;
                    optionPage=Math.Min(optionPage,Math.Max(0,(alternatives.Length-1)/perPage));
                    int no=0;
                    foreach(var option in alternatives.Skip(optionPage*perPage).Take(perPage))
                    {
                        Choice("Alternative"+no++,(option.Suggested?"模型线索 · ":"")+option.Title,"比较",()=>
                        {
                            if(CheckChat(api.ComparePlan(c.Scope,r.StateKey,r.PlanVersion,option))){comparisonDetails=false;PageTo(ChatPage.Outcome);}
                        });
                    }
                    if(no==0)lines.Add(new Item("当前没有其他已核实的首步。",dim:true));
                    if(filterHand!="")Tool("All","全部备选",()=>{filterHand="";optionPage=0;});
                    if(optionPage>0)Tool("Prior","上一页",()=>optionPage--);
                    if((optionPage+1)*perPage<alternatives.Length)Tool("Next","下一页",()=>optionPage++);
                    break;
                case ChatPage.Outcome:
                    title="路线对照";sub=r.Pending?"改用将停止分析 · 可能计费":"本地试算 · 只比较可核实的部分";
                    if(r.Comparing)lines.Add(new Item("正在核对费用、目标和后续行动…"));
                    else if(r.Comparison is {} comparison)
                    {
                        lines.Add(new Item(DisplayText("备选首步\n"+comparison.Alternative.Split('\n')[0]+"\n"+comparison.Difference)));
                        lines.Add(new Item(DisplayText("当前计划\n"+comparison.Current)));
                        lines.Add(new Item(DisplayText("如果改为\n"+comparison.Alternative)));
                        Choice("CompareDetails","消耗与结算",comparisonDetails?"收起详情":"逐步查看",()=>comparisonDetails=!comparisonDetails);
                        if(comparisonDetails)lines[lines.Count-1]=lines.Last().WithDetail(DisplayText(comparison.Detail));
                        Tool("Prefer","改用备选",()=>
                        {
                            if(CheckChat(api.PreferPlan(c.Scope,r.StateKey,r.PlanVersion,comparison)))
                            PageTo(ChatPage.Route);
                        },Mark.Star);
                    }
                    else lines.Add(new Item("本次比较未完成，原计划已保留。",dim:true));
                    Tool("Options","重选",()=>PageTo(ChatPage.Options));
                    Tool("Plan","回合计划",()=>PageTo(ChatPage.Route),Mark.Paths);
                    break;
                case ChatPage.Log:
                    title="战斗记录";sub="最近观察 · 从新到旧";
                    Tool("Plan","回合计划",()=>PageTo(ChatPage.Route));
                    if(r.Recent.Length==0)lines.Add(new Item("暂时没有记录。"));
                    foreach(var entry in r.Recent)lines.Add(new Item(entry));
                    break;
                case ChatPage.More:
                    title="对话选项";sub=model<0?"本地问答":mode+" · 发送可能计费";
                    if(model>=0)
                    {
                        Choice("Synergy","检查手牌、技能与遗物","寻找联动",()=>Preset("还有哪些值得考虑的联动？请和当前计划比较。"));
                        Choice("Adjust","填写想保留的牌或偏好","调整打法",()=>Preset("请调整本场打法，我想"));
                    }
                    Choice("Goal",r.Objective==""?"尚未设定":"已设定","冒险目标",()=>{PageTo(ChatPage.Goal);note=r.Objective;});
                    Choice("Mute",r.Muted?"本场已静默":profile.Chatter==TacticalChatter.Passive?"被动回复":"仅限本场",r.Muted?"恢复顾问":"暂停顾问",()=>CheckChat(api.SetMute(c.Scope,!r.Muted)));
                    Choice("Deep",mode,d.Deep?"普通咨询":"深度分析",()=>{d.Deep=!d.Deep;PageTo(ChatPage.Talk);});
                    Choice("Outbound","战况与用量","查看发送内容",()=>PageTo(ChatPage.Preview));
                    Choice("Settings","模型与知识库","顾问设置",()=>{PageTo(ChatPage.Talk);CheckChat(Open(c.Scope));});
                    Choice("Clear","含未发草稿","清空对话",()=>PageTo(ChatPage.Erase));
                    break;
                case ChatPage.Sources:
                    title="引用战场对象";
                    if(selected>=0&&selected<r.References.Length)
                    {
                        var item=r.References[selected];
                        Choice("List",item.Label,"重选",()=>selected=-1);
                        if(item.Description.Length!=0)lines.Add(new Item(item.Description));
                        Tool("PickRef","引用",()=>{d.Quote="【"+item.Label+"】";d.Stamp=r.StateKey;PageTo(ChatPage.Talk);});
                        Tool("AskRef","问规则",()=>Local(TacticalQuery.Reference,selected));
                        if(item.Slot>0&&r.Candidates.Any(x=>!x.Current&&x.HandInstance==item.HandInstance))
                            Choice("WhatIf","如果先打这张","比较",()=>{filterHand=item.HandInstance;optionPage=0;PageTo(ChatPage.Options);});
                        if(item.Slot>0)Tool("Locate","定位",()=>CheckChat(api.LocateCard(c.Scope,r.StateKey,item.HandInstance)));
                    }
                    else
                    {
                        for(int i=0;i<Math.Min(150,r.References.Length);i++)
                        {
                            int at=i;var item=r.References[i];
                            Choice("Ref"+i,item.Label,"查看与引用",()=>selected=at);
                        }
                    }
                    break;
                case ChatPage.Feedback:
                    title="反馈这条计划";sub="只保存在本机 · 不会发给模型";
                    if(r.Route.Length!=0)lines.Add(new Item(string.Join(" → ",r.Route.Take(3).Select(x=>x.Action))));
                    for(int j=0;j<IssueNames.Length;j++)
                    {
                        int index=j;
                        Choice("Issue"+j,IssueNames[j],"选择",()=>
                        {
                            issue=(AdviceIssue)index;feedbackStamp=r.StateKey;feedbackPlan=r.PlanVersion;
                            PageTo(ChatPage.FeedbackNote);
                        });
                    }
                    Tool("Plan","返回计划",()=>PageTo(ChatPage.Route));break;
                case ChatPage.FeedbackNote:
                    title=IssueNames[(int)issue];sub="仅保存在本机";placeholder="补充说明（限600字）";submit="保存";
                    lines.Add(new Item("保存问题类型、计划关联和补充说明。请勿填写隐私。"));
                    if(feedbackStamp!=r.StateKey||feedbackPlan!=r.PlanVersion)lines.Add(new Item("计划已更新，请重新选择要反馈的计划。"));
                    Tool("Plan","返回计划",()=>PageTo(ChatPage.Route));break;
                case ChatPage.Goal:
                    title="冒险目标";placeholder="本次目标，留空可删除";submit="保存";
                    lines.Add(new Item("本次目标用于战斗建议，最多 300 字。退出本次冒险后清除。"));
                    if(r.Journey.Length>0)lines.Add(new Item(r.Journey));
                    break;
                case ChatPage.Erase:
                    title="清空本场问答";
                    lines.Add(new Item("将停止当前分析，清除本场问答、引用和未发送的输入。已经产生的费用不会退回。"));
                    Tool("Erase","确认清空",()=>{if(CheckChat(api.Cancel(c.Scope,true)))ClearConversation();});
                    break;
                case ChatPage.Preview:
                    title="发送内容";
                    lines.Add(new Item(r.Usage+"\n"+r.Performance));
                    lines.Add(new Item(model<0?"本次问答使用本地建议，不发送给模型。":"发送至 "+profile.Models[model].Name+" · "+profile.Models[model].Endpoint+
                        "\n包含当前问题和引用、本人牌组、牌堆、遗物、手牌、公开战况、同模型近期问答、战术风格、候选、限制、知识索引及试算数量。个人经验随咨询和主动补充发送。所选资料、试算、本场记录和近期可见战况可按需查阅。"));
                    if(ReminderNotice(profile) is {Length:>0} reminder)lines.Add(new Item(reminder));
                    lines.Add(new Item(DisplayText(r.Preview)));
                    if(d.Text.Length+d.Quote.Length>0)lines.Add(new Item(d.Quote+d.Text,own:true));
                    break;
            }
        }
        if(chatError!=""){lines.Insert(chatPage==ChatPage.Talk?lines.Count:0,new Item(chatError));sub=chatError;}
        if(r==null||chatPage!=ChatPage.Talk&&!Editing)placeholder=submit="";
        string thread=chatPage+"/"+selected;
        if(chatPage is ChatPage.Route or ChatPage.Options or ChatPage.Outcome)thread+="/"+r?.PlanVersion;
        if(chatPage==ChatPage.Outcome)thread+=r?.Comparing==true?"/pending":"/result";
        if(chatPage==ChatPage.Options)thread+="/"+optionPage+(filterHand==""?"/all":"/card");
        var sheet=new ConversationSheet(thread,title,sub,r?.Alert??"",expanded,
            Editing?note:chatPage==ChatPage.Talk?d.Text:"",placeholder,submit,lines,tools,chatPage!=ChatPage.Talk,
            r!=null&&(chatPage==ChatPage.Talk||Editing));
        return ViewComponent.ConversationWindow(sheet);
    }
    private void ClearConversation()
    {
        composer.Clear();question=chatError="";basis=-1;history=historyPage=0;showHistory=false;
        PageTo(ChatPage.Talk);
    }
    private void PageTo(ChatPage p){chatPage=p;note="";selected=-1;}
    private bool CheckChat(Result<Unit> value)
    {
        if(!value.IsSuccess)chatError=value.Error.Message;
        return value.IsSuccess;
    }
    private void Local(TacticalQuery query,int index=-1,string question="")
    {
        var r=chat!;
        var response=query==TacticalQuery.Forecast&&r.Route.Length!=0?
            api.ForecastPlan(chatBattle!.Value,r.StateKey,r.PlanVersion):
            api.ConsultLocal(chatBattle!.Value,r.StateKey,query,index,question);
        if(CheckChat(response)){basis=-1;PageTo(ChatPage.Talk);}
    }
    private void SubmitChat(ScopeRef scope,string input)
    {
        if(chat==null||profile==null)return;
        if(chatPage==ChatPage.FeedbackNote)
        {
            note=input;
            if(CheckChat(api.ReportProblem(scope,feedbackStamp,feedbackPlan,issue,input)))
            {PageTo(ChatPage.Route);chatError="已保存到本机追踪目录。";}
            return;
        }
        if(Editing)
        {
            if(CheckChat(api.SetObjective(scope,input)))
                PageTo(ChatPage.Talk);
            return;
        }
        if(chatPage!=ChatPage.Talk)return;
        var d=composer;d.Text=input;
        if(d.Quote!=""&&chat.StateKey!=d.Stamp){chatError="局面已变，请重新引用。";return;}
        string text=(d.Quote+input).Trim();
        if(text.Length==0){chatError="请先输入问题，或点击上方问法。";return;}
        if((d.Deep?profile.DeepModel:profile.AdviceModel)<0)
        {
            var candidates=chat.References.Select((item,index)=>(item,index)).Where(x=>d.Quote.Length!=0?
                "【"+x.item.Label+"】"==d.Quote:text.Contains(x.item.Label.Split('·').Last().Trim())).ToList();
            if(candidates.Count==1)Local(TacticalQuery.Reference,candidates[0].index,text);
            else if(text=="建议"||text=="下一步")Local(TacticalQuery.Advice);
            else if(text=="试算")Local(TacticalQuery.Forecast);
            else if(text=="备选")Local(TacticalQuery.Compare);
            else{chatError="本地问答支持建议、备选、试算和对象查询。请引用具体对象，或在设置中绑定模型后自由追问。";return;}
        }
        else CheckChat(api.Ask(scope,text,d.Deep,stateKey:chat.StateKey));
        if(chatError.Length==0)d.Clear();
    }
    private Result<Unit> ChatInput(ViewContext c,ViewAction a)
    {
        if(chatBattle?.Equals(c.Scope)!=true||!scopes.HasLocalPlayer||!chatOwner.Equals(scopes.LocalPlayer)||edit!=null)
            return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"请返回本人战斗。");
        if(a.Key=="Draft")
        {
            if(Editing)note=a.Value??"";
            else if(chatPage==ChatPage.Talk)
            {
                bool empty=composer.Text.Length==0;composer.Text=a.Value??"";
                if(empty!=(composer.Text.Length==0)&&profile!=null&&(composer.Deep?profile.DeepModel:profile.AdviceModel)>=0)
                    return views.Refresh(hud!);
            }
            return Ok();
        }
        chatError="";
        if(a.Key=="Consult")expanded=!expanded;
        else if(a.Key=="Send")SubmitChat(c.Scope,a.Value??"");
        else if(chatActions.TryGetValue(a.Key,out var action))action();
        else return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择。");
        return views.Refresh(hud!);
    }
}
