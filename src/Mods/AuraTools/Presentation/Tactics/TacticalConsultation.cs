using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private bool preview;
    private int history,historyPage;
    private void Lines(List<ViewComponent> items,string text,int width=41)
    {
        foreach(var line in text.Replace("\r","").Replace("<","＜").Replace(">","＞").Split('\n'))
        {
            for(int start=0;start<line.Length;)
            {
                int end=start,space=0,split=-1;
                while(end<line.Length)
                {
                    int size=line[end]<128?1:2;
                    if(space+size>width*2)break;
                    space+=size;
                    if("。！？、，·".Contains(line[end])&&space>width)split=end+1;
                    end++;
                }
                if(end<line.Length&&split>start)end=split;
                if(char.IsHighSurrogate(line[end-1])&&end<line.Length)end++;
                items.Add(Text(line.Substring(start,end-start)));
                start=end;
            }
        }
    }
    private static string ReminderNotice(TacticalOptions options)
    {
        if(!options.Advisor||options.AdviceModel<0)return "";
        var model=options.Models[options.AdviceModel];
        bool notify=options.Chatter==TacticalChatter.Active&&options.PromptLimit>0;
        bool guide=options.Guidance!=AdvisorMode.Manual&&options.BattleLimit>0;
        if(!notify&&!guide)return "";
        return (guide?$"回合分析每场最多 {options.BattleLimit} 次":"回合分析关闭")+" · "+
            (notify?$"提醒补充每场最多 {options.PromptLimit} 次":"提醒补充关闭")+
            $"。自动发送本人牌组、牌堆、遗物、公开战况、对局记录、目标和个人经验至 {model.Name} · {model.Endpoint}。一次分析可多次请求。";
    }
    private void Advice(List<ViewComponent> r)
    {
        var d=Draft;
        r.Add(Title("本人的下一步"));
        if(report==null)
        {
            r.Add(Text(!d.Advisor?"顾问已关闭。":battle.HasValue?error:"进入战斗后可查看即时建议。"));
            r.Add(Text("在日常设置中开启顾问，选择战术风格并应用。配置模型后可以连续追问。"));return;
        }
        var current=report;
        Lines(r,current.Hint);
        Lines(r,current.Usage);
        r.Add(Setting("分析深度","本地试算，不发起咨询",Link("Depth",deep?"返回即时建议":"深度分析",()=>{deep=!deep;ReadReport();})));
        if(current.Pending)r.Add(Text("正在分析… 可以返回战斗。战局变化时会丢弃过期建议。"));
        int index=deep?d.DeepModel:d.AdviceModel;
        if(index<0)
            r.Add(Setting("本地建议","在模型服务中选择模型后可以追问。",Link("OpenServices","模型服务",()=>Navigate(Page.Models))));
        else
        {
            Lines(r,"发送至 "+d.Models[index].Name+" · "+d.Models[index].Endpoint);
            r.Add(Note("将提供问题、本人牌组与牌堆、遗物、公开战况、本场记录、个人经验和近期问答。"));
            r.Add(Input("InputQuestion","输入问题",question,v=>question=v,false));
        }
        void Ask()
        {
            if(dirty){status="请先应用草稿，再发起咨询。";return;}
            var result=api.Ask(battle!.Value,question,deep,current.StateKey);
            if(result.IsSuccess){question="";history=historyPage=0;status="已发起分析";}else status=result.Error.Message;
            ReadReport();
        }
        if(index>=0)r.Add(Button("Ask","咨询",Ask,!current.Pending,true));
        if(current.Pending)r.Add(Link("CancelAsk","取消分析",()=>{api.Cancel(battle!.Value,false);ReadReport();}));
        if(current.Alternatives.Length>0)
        {
            r.Add(Setting("备选与风险","",Link("Alternatives",showAlternatives?"收起":"查看备选",()=>showAlternatives=!showAlternatives)));
            if(showAlternatives)
            {
                int n=1;
                foreach(var item in current.Alternatives.Take(24))Lines(r,"备选 "+n+++"　"+item);
            }
        }
        if(current.Forecasts.Length>0)
        {
            r.Add(Setting("分支试算与牌面估算","",Link("Forecast",showForecast?"收起":"查看试算",()=>showForecast=!showForecast)));
            if(showForecast)foreach(var item in current.Forecasts)Lines(r,item);
        }
        r.Add(Setting("可见战况","",Link("Preview",preview?"收起预览":"查看战况摘要",()=>preview=!preview)));
        if(preview)
        {
            Lines(r,current.Preview);
            if(api.Load() is {IsSuccess:true} active)Lines(r,ReminderNotice(active.Value));
            if(index<0)r.Add(Text("本次问答使用本地建议，不发送给模型。"));
            else
            {
                r.Add(Text("还会发送候选评分、匹配的原则名称、知识索引和试算数量。"));
                r.Add(Text("个人经验随咨询和主动补充发送。所选资料、最近六次可见战况、试算和随机分支可按需查阅。"));
            }
        }
        if(current.Messages.Length==0)return;
        r.Add(Setting("本场对话","共 "+current.Messages.Length+" 条，仅本人可见。",Link("ShowHistory",showHistory?"收起":"查看记录",()=>showHistory=!showHistory)));
        if(!showHistory)return;
        history=Math.Min(history,current.Messages.Length-1);
        string message=current.Messages[current.Messages.Length-history-1];
        var pageStarts=new List<int>{0};
        int newlines=0;
        for(int i=0;i<message.Length-1;i++)
        {
            if(message[i]=='\n')newlines++;
            if(i-pageStarts.Last()<1199&&newlines<32||char.IsHighSurrogate(message[i]))continue;
            pageStarts.Add(i+1);newlines=0;
        }
        historyPage=Math.Min(historyPage,pageStarts.Count-1);
        r.Add(Row(Button("Earlier","上一条",()=>{history++;historyPage=0;},history+1<current.Messages.Length),
            Text($"对话 {current.Messages.Length-history} / {current.Messages.Length}"),
            Button("Later","下一条",()=>{history--;historyPage=0;},history>0)));
        int start=pageStarts[historyPage],end=historyPage+1<pageStarts.Count?pageStarts[historyPage+1]:message.Length;
        Lines(r,message.Substring(start,end-start));
        r.Add(Setting("摘录这一条","仅在本机建立草稿，保存前可删去不想保留的内容。",Link("ExtractNote","写入笔记",()=>
        {
            StartWorkshop(false);LoadBook(Workshop.Excerpt(message));
            if(bookDraft==null)return;
            editArticle=bookDraft.Library.Entries[0];
            if(bookDraft.Library.Entries.Count>1)status="长文已按顺序分为 "+bookDraft.Library.Entries.Count+" 条，完成编辑后可查看全部。";
        })));
        if(!current.Pending)r.Add(Setting("清空本场问答","同时清除当前输入和引用。",Link("CancelAsk","清空",()=>
            confirmation=("清除本场问答、引用和未发送的输入？",()=>
            {
                var cleared=api.Cancel(battle!.Value,true);
                if(!cleared.IsSuccess){status=cleared.Error.Message;return;}
                ClearConversation();ReadReport();
                if(hud!=null)views.Refresh(hud);
            }))));
        if(pageStarts.Count>1)r.Add(Row(Button("PreviousPart","上一页",()=>historyPage--,historyPage>0),
            Text($"{historyPage+1} / {pageStarts.Count}"),Button("NextPart","下一页",()=>historyPage++,end<message.Length)));
    }
    private string BindingName(int index)=>index<0?"不调用模型":"模型 · "+Library.Models[index].Name.Trim();
}
