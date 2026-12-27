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
    private static readonly (TacticalProvider Provider,string Title,string Endpoint,string Model,string Key)[] Providers=
    {
        (TacticalProvider.DeepSeek,"DeepSeek","https://api.deepseek.com","deepseek-flash","DEEPSEEK_API_KEY"),
        (TacticalProvider.OpenAI,"OpenAI","https://api.openai.com/v1","gpt-5-mini","OPENAI_API_KEY"),
        (TacticalProvider.Google,"Google","https://generativelanguage.googleapis.com/v1beta/openai","gemini-2.5-flash","GEMINI_API_KEY"),
        (TacticalProvider.Qwen,"Qwen","https://dashscope.aliyuncs.com/compatible-mode/v1","qwen-plus","DASHSCOPE_API_KEY"),
        (TacticalProvider.Custom,"自定义","http://127.0.0.1:11434/v1","","")
    };
    private static void Preset(TacticalModel target,int index)
    {
        var source=Providers[index];
        if(string.IsNullOrWhiteSpace(target.Name)||Providers.Any(x=>x.Title==target.Name))target.Name=source.Title;
        target.Provider=source.Provider;target.Endpoint=source.Endpoint;target.Model=source.Model;target.KeyVariable=source.Key;
    }
    private void Dropdown(List<ViewComponent> rows,string key,string name,int selected,string[] labels,Action<int> select,string help="")=>
        rows.Add(Setting(name,help,Selector(key,selected,labels,select)));
    private ViewComponent Selector(string key,int selected,string[] labels,Action<int> select,Func<int,bool>? enabled=null)
    {
        return selectors.Field("Select"+key,labels[selected],()=>Enumerable.Range(0,labels.Length)
            .Where(i=>enabled?.Invoke(i)!=false).Select(i=>{
                string item=key+"Option"+i;
                handlers.Add(item,_=>{if(selected!=i)select(i);});
                return G.Choice(item,labels[i],selected==i);
            }));
    }
    private long probeGeneration;
    private void StopTest()
    {
        probeGeneration++;
        var handle=connectionTest;connectionTest=null;connectionStatus="";handle?.Dispose();
    }
    private void Probe(TacticalModel service,Action onConnected)
    {
        if(connectionTest!=null)return;
        var error=service.ValidationError();
        if(error!=""){status=error;return;}
        var snapshot=edit;long generation=++probeGeneration;
        var result=api.TestConnection(Library,service,answer=>
        {
            if(generation!=probeGeneration||edit!=snapshot||connectionTest==null)return;
            StopTest();
            if(answer.IsSuccess)onConnected();
            connectionStatus=answer.IsSuccess?answer.Value:answer.Error.Message;
            views.Refresh(panel!);
        });
        if(!result.IsSuccess){connectionStatus=result.Error.Message;return;}
        connectionTest=result.Value;connectionStatus="正在等待测试回复…";
    }
    private void Models(List<ViewComponent> rows)
    {
        var library=Library.Models;
        rows.Add(Title("模型服务商配置"));
        if(library.Count>0)
        {
            var all=library.Select(s=>s.Name).ToList();
            if(all.Count<12)all.Add("添加另一项服务");
            Dropdown(rows,"Service","当前服务",model<0?library.Count:model,all.ToArray(),i=>
            {
                StopTest();newService=null;
                if(i<library.Count){model=i;return;}
                Edit(()=>
                {
                    var added=new TacticalModel();Preset(added,0);
                    for(int n=2;library.Any(x=>string.Equals(x.Name,added.Name,StringComparison.OrdinalIgnoreCase));n++)
                        added.Name=Providers[0].Title+" "+n;
                    model=library.Count;library.Add(added);
                });
            });
        }
        if(model<0&&newService==null){newService=new TacticalModel();Preset(newService,0);}
        var m=model<0?newService!:library[model];
        int Adopt()
        {
            if(model>=0)return model;
            model=library.Count;library.Add(m);newService=null;
            return model;
        }
        void Update(Action change){Adopt();change();}
        Dropdown(rows,"Provider","模型服务商",Array.FindIndex(Providers,x=>x.Provider==m.Provider),
            Providers.Select(x=>x.Title).ToArray(),i=>Edit(()=>Update(()=>Preset(m,i))));
        rows.Add(Setting("服务名称","",Input("InputProfile","服务名称",m.Name,v=>Update(()=>m.Name=v.Trim()))));
        rows.Add(Setting("API 地址","",Input("InputEndpoint","兼容 Chat Completions 的根地址",m.Endpoint,v=>Update(()=>
        {
            string next=v.Trim().TrimEnd('/');
            if(next!=m.Endpoint.TrimEnd('/')){m.KeyVariable="";m.Provider=TacticalProvider.Custom;}
            m.Endpoint=next;
        }))));
        rows.Add(Setting("模型 ID","",Input("InputModel","模型 ID",m.Model,v=>Update(()=>m.Model=v.Trim()))));
        rows.Add(Setting("密钥变量名","填写环境变量全名，请勿粘贴密钥。",
            Input("InputCredential","环境变量名",m.KeyVariable,v=>Update(()=>m.KeyVariable=v.Trim()))));
        rows.Add(Setting(connectionStatus.Length==0?"连接检查":connectionStatus,"只发送测试短句，可能计费。",
            connectionTest is {} active?Button("CancelConnection","取消测试",()=>
            {
                if(!ReferenceEquals(active,connectionTest))return;
                StopTest();status="已取消测试。已发送的请求仍可能计费。";
            }):Button("TestConnection","测试连接",()=>Probe(m,()=>
            {
                if(model<0)Edit(()=>Adopt());
            }),openChoice.Length==0)));
        if(model>=0)
            rows.Add(Setting("移除此服务","同时解除本功能内关联。",Link("RemoveModel","移除",()=>
                confirmation=("移除「"+m.Name+"」并解除绑定？",()=>Edit(()=>
                {
                    int Remap(int n)=>n==model?-1:n>model?n-1:n;
                    if(seat)Auto.AutoModel=Remap(Auto.AutoModel);
                    else{Draft.AdviceModel=Remap(Draft.AdviceModel);Draft.DeepModel=Remap(Draft.DeepModel);}
                    library.RemoveAt(model);model=library.Count==0?-1:0;
                    foreach(var key in new[]{"Context","Limit","Tokens","Seconds","Tools"})invalid.Remove(key);
                })))));
        rows.Add(Title("模型调用配置"));
        if(seat?Auto.AutoModel<0:Draft.AdviceModel<0&&Draft.DeepModel<0)
            rows.Add(Note("当前使用本地决策。为下方用途选择模型并应用后生效。"));
        var bindings=Enumerable.Range(-1,library.Count+1).Select(BindingName).ToList();
        if(model<0)bindings.Add("模型 · "+m.Name);
        void Bind(string key,string title,int index,Action<int> assign)
        {
            Dropdown(rows,key,title,index+1,bindings.ToArray(),i=>Edit(()=>assign(i-1==library.Count?Adopt():i-1)));
        }
        if(seat)Bind("AutoBinding","自动分析",Auto.AutoModel,i=>Auto.AutoModel=i);
        else
        {
            Bind("AdviceBinding","主动咨询",Draft.AdviceModel,i=>Draft.AdviceModel=i);
            Bind("DeepBinding","深度分析",Draft.DeepModel,i=>Draft.DeepModel=i);
        }
        if(!seat)AnalysisPolicy(rows);
        handlers.Add("ToggleLimits",_=>limitsExpanded=!limitsExpanded);
        rows.Add(G.Fold("ToggleLimits",$"调用上限   ·   上下文 {m.Context:N0}    工具 {m.Tools} 轮    超时 {m.Seconds} 秒",limitsExpanded,Limits));
        IEnumerable<ViewComponent> Limits()
        {
            ViewComponent Limit(string key,string label,int value,Action<int> set)=>Number(key,label,value,v=>Update(()=>set(v)));
            var fields=new List<ViewComponent>{
                Limit("Context","总上下文",m.Context,v=>m.Context=v),
                Limit("Tools","工具调用轮数",m.Tools,v=>m.Tools=v),
                Limit("Limit","单轮输入上限",m.InputTokens,v=>m.InputTokens=v),
                Limit("Tokens","单轮输出上限",m.Tokens,v=>m.Tokens=v),
                Limit("Seconds","请求超时（秒）",m.Seconds,v=>m.Seconds=v)};
            if(seat)
            {
                fields.Add(Number("Auto","每场自动分析次数",Auto.AutomaticLimit,v=>Auto.AutomaticLimit=v));
                fields.Add(Number("Round","每轮自动分析次数",Auto.RoundLimit,v=>Auto.RoundLimit=v));
                fields.Add(Number("AutoSeconds","自动等待（秒）",Auto.AutoSeconds,v=>Auto.AutoSeconds=v));
            }
            else
            {
                fields.Add(Number("Manual","每场咨询次数",Draft.ManualLimit,v=>Draft.ManualLimit=v));
                fields.Add(Number("PromptLimit","每场主动补充次数",Draft.PromptLimit,v=>Draft.PromptLimit=v));
            }
            yield return G.DetailGrid("InvocationLimits",fields,2,338);
            yield return Note("输入和输出共用上下文，单位为词元。模型可能有更低的限制。工具轮数设为 0 可禁用工具。");
            if(!seat)yield return Note("主动补充默认关闭。设为 1 至 8 时，主动回复可自动发送战况和个人经验，可能计费。");
        }
    }
    private void AnalysisPolicy(List<ViewComponent> rows)
    {
        var d=Draft;
        rows.Add(Setting("分析时机","回合顾问每回合一次，持续顾问在战况明显变化后可再分析。",
            Choices("Guidance",(int)d.Guidance,new[]{"手动咨询","回合顾问","持续顾问"},i=>d.Guidance=(AdvisorMode)i)));
        if(d.Guidance!=AdvisorMode.Manual)
        {
            if(d.AdviceModel<0)rows.Add(Note("未绑定主动咨询模型，仅在本地推荐。"));
            rows.Add(Number("BattleLimit","每场顾问分析次数",d.BattleLimit,v=>d.BattleLimit=v));
            if(d.Guidance==AdvisorMode.Continuous)
                rows.Add(Number("TurnLimit","每回合分析次数（1 至 8）",d.TurnLimit,v=>d.TurnLimit=v));
        }
        if(ReminderNotice(d) is {Length:>0} warning)
            rows.Add(G.DetailNote("AutomaticNotice","detail.warning",warning+" 可能计费。本场暂停可停止后续分析。"));
    }
}
