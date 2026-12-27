using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using G=Aura.Core.Api.GUI.GuiControls;

namespace AuraTools.Presentation;

internal sealed partial class TacticalAdvisor
{
    private ViewComponent Setting(string name,string hint,ViewComponent control)=>
        G.Preference("Setting"+sequence++,name,hint,control);
    private ViewComponent Note(string text)=>G.DetailNote("Hint"+sequence++,"detail.aside",text);
    private ViewComponent Link(string key,string text,Action open)
    {
        handlers.Add(key,_=>open());return G.DetailLink(key,text);
    }
    private ViewComponent Choices(string key,int selected,string[] values,Action<int> set)
    {
        return G.Segments(key,values.Select((text,i)=>
        {
            string id=key+i;
            handlers.Add(id,_=>{if(selected!=i)Edit(()=>set(i));});
            return G.Choice(id,text,selected==i);
        }).ToArray());
    }
    private void Navigate(Page target)
    {
        StopTest();
        page=target;ruleFilter="";rulePage=0;rule=-1;sharing=manage=local=false;
        selectors.Close();plan=Binding;status="";preview=showAlternatives=showForecast=showHistory=false;
        if(!seat&&battle.HasValue&&target==Page.Advice)ReadReport();
    }
    private bool Nested=>rule>=0||manage||local;
    private void Exit()
    {
        if(dirty)confirmation=("放弃尚未应用的设置并返回？",Close);else Close();
    }
    private void Back()
    {
        if(confirmation!=null){confirmation=null;return;}
        if(inWorkshop){WorkshopBack();return;}
        if(openChoice.Length!=0){selectors.Close();return;}
        if(invalid.Count>0){status=invalid.First().Value.label+" · 请输入有效整数";return;}
        if(rule>=0){rule=-1;return;}
        if(local||manage){Navigate(Page.Plans);return;}
        Exit();
    }
    private ViewComponent Render(ViewContext ctx)
    {
        if(edit==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))return Hidden();
        handlers.Clear();selectors.BeginFrame();sequence=0;
        string title=inWorkshop?"知识库工坊":seat?api.ProjectionProvider+" · 投影自动战斗":"战术顾问";
        if(confirmation is {} prompt)
        {
            var dialog=G.Preferences("Confirmation",new[]{Title("确认操作"),Text(prompt.text)});
            return G.Detail("TacticalConfirm",GuiDetailLayout.Form,G.Heading("ConfirmTitle",title),
                G.List("ConfirmList",new[]{dialog}),G.DetailLine("ConfirmFooter","detail.inventory-actions",Text(""),
                    Button("TacticBack","取消",Back),Button("ConfirmTactic","确认",()=>{confirmation=null;prompt.accept();},true,true)));
        }
        if(inWorkshop)return RenderWorkshop();
        var nav=new List<ViewComponent>{Title(seat?"投影设置":"顾问设置")};
        void Tab(Page target,string label)
        {
            string key="Tab"+target;
            handlers.Add(key,_=>{if(target!=page||Nested)Navigate(target);});
            nav.Add(G.Category(key,label,target==page));
        }
        Tab(Page.Home,seat?"自动战斗":"日常设置");
        if(seat)Tab(Page.Plans,"战术原则");
        Tab(Page.Models,"模型服务");
        Tab(Page.Knowledge,seat?"决策经验":"偏好与知识");
        if(!seat&&battle.HasValue&&Draft.Advisor)Tab(Page.Advice,"当前战局");
        var rows=new List<ViewComponent>();
        string section=page.ToString();
        switch(page)
        {
            case Page.Home:Home(rows);break;
            case Page.Plans:Plans(rows);section+=$"/{local}/{plan}/{manage}/{rule}";break;
            case Page.Models:Models(rows);break;
            case Page.Knowledge:Knowledge(rows);break;
            case Page.Advice:Advice(rows);break;
        }
        selectors.EndFrame();
        var header=G.DetailHeader("TacticHeader",G.Heading("TacticsTitle",title),
            Button(Nested?"ExitTactics":"TacticBack","关闭",openChoice.Length>0&&!Nested?Back:Exit),Nested?Button("TacticBack","返回",Back):null);
        string message=status.Length!=0?status:dirty?"有未应用的修改":seat?"只影响你拥有并控制的投影":Draft.EnablePilot?"仅限单人，在战斗计划中手动开始代理":"仅本人可见，出牌由你确认";
        var footer=G.DetailLine("TacticFooter","detail.inventory-actions",Text(message),
            Button("ApplyTactics","应用更改",Save,true,true));
        var panes=G.PreferencePanes("TacticSplit",nav,section,rows);
        return G.Detail(seat?"ProjectionWorkspace":"TacticWorkspace",GuiDetailLayout.Form,header,panes,footer,"TacticBack",openChoice.Length>0?"收起选项":Nested?"返回上一级":"返回妙妙工具");
    }
    private void Home(List<ViewComponent> rows)
    {
        var names=Library.Plans.Select(p=>p.Name).ToArray();
        void Bind(int i){plan=Binding=i;}
        ViewComponent Style()=>Pick("Style",Binding,names,Bind);
        if(seat)
        {
            var p=Auto;
            rows.Add(Title("投影行动"));
            rows.Add(Toggle("Projection","启用自定义策略",p.Projection,()=>p.Projection=!p.Projection));
            rows.Add(Setting("战术风格","依据投影自己的手牌和资源选择行动。",Style()));
            rows.Add(Setting("决策方式",p.Mode==TacticalMode.Offline?"每次行动由本地规则判断。":"超时或达到上限时使用本地规则。",
                Pick("Mode",(int)p.Mode,Modes,i=>p.Mode=(TacticalMode)i)));
            if(p.Mode!=TacticalMode.Offline)
            {
                rows.Add(Setting("自动分析",p.AutoModel<0?"未绑定模型，沿用本地规则。":BindingName(p.AutoModel),Link("AutoBinding","模型服务",()=>Navigate(Page.Models))));
                rows.Add(Note("模型会收到投影手牌和公开战况，调用可能计费。"));
            }
            if(battle is {} b)
            {
                var result=api.ProjectionStatus(b);
                liveState=result.IsSuccess?result.Value:result.Error.Message;
                rows.Add(Note("本场状态　"+liveState));
            }
            return;
        }
        var d=Draft;
        rows.Add(Title("日常设置"));
        rows.Add(Toggle("Advisor","启用战术顾问",d.Advisor,()=>d.Advisor=!d.Advisor));
        rows.Add(Setting("提醒方式",d.Chatter==TacticalChatter.Passive?"关闭风险提醒，回合分析单独设置。":"低生命或行动可能波及队友时提醒。",
            Choices("Chatter",(int)d.Chatter,new[]{"被动回复","主动回复"},i=>d.Chatter=(TacticalChatter)i)));
        Dropdown(rows,"Style","战术风格",Binding,names,i=>Edit(()=>Bind(i)));
        rows.Add(Setting("战场标记","按实牌标出下一步或前三步，悬停可看目标。",
            Choices("Highlights",(int)d.Highlights,new[]{"关闭","下一步","出牌顺序"},i=>d.Highlights=(GuidanceDisplay)i)));
        rows.Add(Title("自动代理"));
        rows.Add(Toggle("EnablePilot","允许单人战斗代理",d.EnablePilot,()=>d.EnablePilot=!d.EnablePilot));
        if(d.EnablePilot)
        {
            rows.Add(Setting("代理范围",(d.PilotWholeBattle?"每场":"每回合")+"在「计划」中手动开始。按键或点击即可接管。",
                Choices("PilotScope",d.PilotWholeBattle?1:0,new[]{"本回合","本场战斗"},i=>d.PilotWholeBattle=i==1)));
            rows.Add(Toggle("PilotSkills","允许使用已支持的职业技能",d.PilotSkills,()=>d.PilotSkills=!d.PilotSkills));
            rows.Add(Toggle("PilotSelection","允许自动选择可核对的检索牌",d.PilotSelection,()=>d.PilotSelection=!d.PilotSelection));
            rows.Add(Toggle("PilotEndTurn","允许自动结束回合",d.PilotEndTurn,()=>d.PilotEndTurn=!d.PilotEndTurn));
            rows.Add(Note("仅执行本地核对过的行动。遇到未知效果、需要确认或结算不符时暂停，需手动重新开始。"));
        }
        rows.Add(Title("决策追踪"));
        rows.Add(Toggle("EnableTrace","记录本机追踪",d.Trace!=DecisionTrace.Off,
            ()=>d.Trace=d.Trace==DecisionTrace.Off?DecisionTrace.Summary:DecisionTrace.Off));
        if(d.Trace!=DecisionTrace.Off)
        {
            rows.Add(Setting("记录范围","摘要记录流程、用量与耗时。保留最近 20 份，每份最多 8 MB。",
                Choices("TraceMode",d.Trace==DecisionTrace.Full?1:0,new[]{"摘要","完整内容"},i=>d.Trace=i==1?DecisionTrace.Full:DecisionTrace.Summary)));
            if(d.Trace==DecisionTrace.Full)
                rows.Add(G.DetailNote("TracePrivacy","detail.warning","完整追踪含手牌、问题、提示词、经验、查阅资料和答复。仅存本机，分享前请检查。"));
        }
        rows.Add(Setting("追踪与反馈","反馈独立保存在本机，关闭追踪会保留已有记录。",Link("OpenTraces","打开目录",()=>
        {
            var result=api.OpenTraceDirectory();status=result.IsSuccess?"已请求打开本机追踪目录。":result.Error.Message;
        })));
        var notice=ReminderNotice(d);
        if(notice.Length>0)rows.Add(G.DetailNote("ReminderPrivacy","detail.warning",notice+" 可能计费，可在「模型服务」调整。"));
        else if(d.Advisor)rows.Add(Note("当前不自动发送战况。手动模型咨询将单独发起。"));
    }
    private void Knowledge(List<ViewComponent> rows)
    {
        if(!seat)LibraryCards(rows);
        rows.Add(Title("个人经验"));
        rows.Add(Note(seat?"模型可按需查阅这段文字。":"这段文字会随咨询发给模型，请勿填写密钥或个人隐私。"));
        handlers.Add("InputNotes",v=>Edit(()=>Library.Notes=v??""));
        rows.Add(G.MultilineInput("InputNotes","个人经验",Library.Notes));
        if(seat)return;
        handlers.Add("TogglePrompt",_=>promptExpanded=!promptExpanded);
        rows.Add(G.Fold("TogglePrompt","提示词预览",promptExpanded,()=>{
            var prompt=api.PreviewPrompt(Draft);
            return new[]{Note("按当前草稿生成。咨询时另附可见战况、问题与相关对话。"),
                G.DetailNote("PromptPreview","detail.prompt",prompt.IsSuccess?prompt.Value:prompt.Error.Message)};
        }));
    }
}
