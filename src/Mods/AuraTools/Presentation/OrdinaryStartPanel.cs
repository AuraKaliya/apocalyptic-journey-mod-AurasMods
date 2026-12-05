using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using AuraTools.Storage;

namespace AuraTools.Presentation
{
    internal sealed class OrdinaryStartPanel:IDisposable
    {
        private const int PageSize=12;
        private readonly IOrdinaryStartApi setup;
        private readonly IViewApi views;
        private readonly IScopeLifecycle scopes;
        private readonly INetworkActionApi network;
        private readonly IChoiceApi choices;
        private readonly OrdinaryStartPresets presets;
        private readonly Dictionary<string,Action<string?>> commands=new Dictionary<string,Action<string?>>(StringComparer.Ordinal);
        private ViewRegistration? panel;
        private IDisposable? lifecycle,updates,receipt;
        private ScopeRef? opened;
        private OrdinaryStartForm? form;
        private StartSlot tab;
        private int page;
        private string search="",name="默认",notice="";
        private string? career,familiar,pending;
        private List<string>? deck,relics;
        private bool editing;
        private readonly ToolPreferences tools;
        private readonly Aura.Core.Api.Settings.ISettingsApi settings;
        internal OrdinaryStartPanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;settings=session.GetService<Aura.Core.Api.Settings.ISettingsApi>().Value;
            setup=session.GetService<IOrdinaryStartApi>().Value;views=session.GetService<IViewApi>().Value;scopes=session.GetService<IScopeLifecycle>().Value;
            network=session.GetService<INetworkActionApi>().Value;choices=session.GetService<IChoiceApi>().Value;presets=new OrdinaryStartPresets(session);
        }
        private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        internal Result<Unit> Register()
        {
            var window=views.RegisterView(new ViewDefinition("OrdinaryStart","1",ScopeKind.Lobby,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.11f,.06f,.89f,.94f)),capturesInput:true),Render,Click);
            if(!window.IsSuccess)return Result<Unit>.Failure(window.Error);panel=window.Value;
            var launcher=views.RegisterView(new ViewDefinition("OpenOrdinaryStart","1",ScopeKind.Lobby,new MountSpec(ViewSurface.Lobby,new ViewRect(.035f,.28f,.22f,.345f))),
                ctx=>setup.IsAvailable(ctx.Scope)?new ViewComponent("Open",ComponentKind.Button,"个人开局"):new ViewComponent("Hidden",ComponentKind.Hidden),
                (ctx,_)=>Open(ctx.Scope));
            if(!launcher.IsSuccess)return Result<Unit>.Failure(launcher.Error);
            var watch=scopes.Observe(change=>{if(change.Kind==ScopeChangeKind.Closed&&opened.Equals(change.Scope))Close();});
            if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);lifecycle=watch.Value;return Ok();
        }
        private Result<Unit> Open(ScopeRef scope)
        {
            Close();
            if(choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前玩家选择。");
            var current=setup.GetOwnStart(scope);if(!current.IsSuccess)return Result<Unit>.Failure(current.Error);
            opened=scope;form=current.Value;Load(form.Accepted);tab=StartSlot.Career;
            var watch=setup.Observe(scope,()=>{Reload();Refresh();});
            if(!watch.IsSuccess){Close();return Result<Unit>.Failure(watch.Error);}updates=watch.Value;return Refresh();
        }
        private void Reload()
        {
            if(!opened.HasValue)return;
            var current=setup.GetOwnStart(opened.Value);if(!current.IsSuccess){notice=current.Error.Message;return;}
            if(form?.Revision!=current.Value.Revision)
            {
                if(!editing||pending!=null)Load(current.Value.Accepted);
                else notice="房主已更新本人开局。可重新读取已受理方案。";
            }
            form=current.Value;
        }
        private void Load(OrdinaryStartChoice choice)
        {career=choice.Career;familiar=choice.Familiar;deck=choice.Deck?.ToList();relics=choice.Relics?.ToList();editing=false;}
        private OrdinaryStartChoice Draft()=>new OrdinaryStartChoice(career,familiar,deck,relics);
        private void Submit()
        {
            if(!opened.HasValue||form==null)return;
            string intent=Guid.NewGuid().ToString("N");
            var sent=setup.Submit(opened.Value,form.Save,form.Revision,Draft(),intent);
            if(!sent.IsSuccess){notice=sent.Error.Message;return;}
            if(sent.Value==null){editing=false;Reload();Load(form.Accepted);notice="本人的普通开局已确认。";return;}
            receipt?.Dispose();pending=intent;notice="等待房主受理。";
            var watch=network.ObserveNetworkResult(sent.Value,r=>
            {
                if(r.Status==OperationStatus.Accepted||!opened.HasValue||pending!=intent)return;
                notice=r.Status==OperationStatus.Committed?"房主已确认本次选择。":r.Error?.Message??r.Status.ToString();
                if(r.Status==OperationStatus.Committed)editing=false;
                Reload();pending=null;Refresh();
            });
            if(watch.IsSuccess)receipt=watch.Value;else{pending=null;notice=watch.Error.Message;}
        }
        private void Close(){updates?.Dispose();updates=null;receipt?.Dispose();receipt=null;opened=null;form=null;pending=null;notice=search="";page=0;commands.Clear();}
        public void Dispose(){Close();lifecycle?.Dispose();}
        private Result<Unit> Refresh()=>panel==null?Ok():views.Refresh(panel);
        private Result<Unit> Click(ViewContext ctx,ViewAction action)
        {
            if(!opened.Equals(ctx.Scope)||!commands.TryGetValue(action.Key,out var work))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原战备窗口已关闭。");
            try{work(action.Value);}catch(Exception ex){notice=ex.GetBaseException().Message;}return Refresh();
        }
        private static string Label(StartSlot slot)=>slot==StartSlot.Career?"角色":slot==StartSlot.Familiar?"使魔":slot==StartSlot.Deck?"卡组":"遗物";
        private ViewComponent Button(string key,string label,Action click,bool enabled=true)
        {if(enabled)commands[key]=_=>click();return new ViewComponent(key,ComponentKind.Button,label,enabled:enabled);}
        private ViewComponent Input(string key,string label,string value,Action<string> edit)
        {commands[key]=v=>edit(v??"");return new ViewComponent(key,ComponentKind.Input,value,accessibleName:label);}
        private ViewComponent Render(ViewContext context)
        {
            commands.Clear();if(!opened.Equals(context.Scope)||form==null)return new ViewComponent("Hidden",ComponentKind.Hidden);
            var model=form;bool edit=model.Editable&&pending==null&&!choices.HasPendingInput;
            var rows=new List<ViewComponent>{new ViewComponent("Title",ComponentKind.Text,"个人开局")};
            bool equipment=tools.On(context.Scope,"StarterDeck");
            if(!equipment && (tab==StartSlot.Deck||tab==StartSlot.Relics))tab=StartSlot.Career;
            var tabs=Enum.GetValues(typeof(StartSlot)).Cast<StartSlot>().Where(s=>equipment||s==StartSlot.Career||s==StartSlot.Familiar).Select(s=>Button("slot."+s,Label(s),()=>{tab=s;page=0;search="";})).ToArray();
            rows.Add(new ViewComponent("Tabs",ComponentKind.Row,children:tabs));
            var items=tab==StartSlot.Deck?deck:relics;
            bool multiple=tab==StartSlot.Deck||tab==StartSlot.Relics;
            var catalog=model.Catalog[tab];string? own=tab==StartSlot.Career?career:familiar;
            string Name(string? key)=>key==null?"沿用原生":key==OrdinaryStartChoice.Random?"随机":catalog.FirstOrDefault(i=>i.Id==key)?.Name??key;
            rows.Add(new ViewComponent("Current",ComponentKind.Text,Label(tab)+"　"+(multiple?(items==null?"沿用原生":items.Count+" 项"):Name(own))));
            rows.Add(Button("Original","沿用原生",()=>{if(tab==StartSlot.Career)career=null;else if(tab==StartSlot.Familiar)familiar=null;else if(tab==StartSlot.Deck)deck=null;else relics=null;editing=true;},edit));
            if(!multiple && (tab!=StartSlot.Career||tools.On(context.Scope,"RandomRole")))rows.Add(Button("Random","随机揭晓",()=>{if(tab==StartSlot.Career)career=OrdinaryStartChoice.Random;else familiar=OrdinaryStartChoice.Random;editing=true;},edit));
            else rows.Add(Button("Empty","清空此栏",()=>{if(tab==StartSlot.Deck)deck=new List<string>();else relics=new List<string>();editing=true;},edit));
            rows.Add(Input("Search","按名称或 ID 筛选",search,value=>{search=value;page=0;}));
            var filtered=catalog.Where(c=>c.Id.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0||c.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
            page=Math.Clamp(page,0,Math.Max(0,(filtered.Length-1)/PageSize));
            foreach(var candidate in filtered.Skip(page*PageSize).Take(PageSize))
            {
                string id=candidate.Id;
                if(!multiple)rows.Add(Button("pick."+id,candidate.Name,()=>{if(tab==StartSlot.Career)career=id;else familiar=id;editing=true;},edit));
                else
                {
                    int n=items?.Count(key=>key==id)??0;
                    rows.Add(new ViewComponent("line."+id,ComponentKind.Row,children:new[]{new ViewComponent("name."+id,ComponentKind.Text,candidate.Name+" ×"+n),
                        Button("add."+id,"增加",()=>{var list=tab==StartSlot.Deck?(deck??=new List<string>()):(relics??=new List<string>());list.Add(id);editing=true;},edit&&(items?.Count??0)<150),
                        Button("remove."+id,"移除",()=>{items!.RemoveAt(items.LastIndexOf(id));editing=true;},edit&&n>0)}));
                }
            }
            rows.Add(new ViewComponent("Pages",ComponentKind.Row,children:new[]{Button("Previous","上一页",()=>page--,page>0),Button("Next","下一页",()=>page++,(page+1)*PageSize<filtered.Length)}));
            if(equipment)rows.Add(Button("LegacyProfile","将旧预设的开局方案载入草稿",()=>{
                var selected=ImportedStartChoices.Read(settings,context.Scope,model,career,familiar);
                if(!selected.IsSuccess){notice=selected.Error.Message;return;}
                Load(selected.Value);editing=true;notice="已载入旧方案；确认本次开局后才会交给主机。";},edit));
            rows.Add(Input("PresetName","个人预设名称",name,v=>name=v.Trim()));
            rows.Add(new ViewComponent("Presets",ComponentKind.Row,children:new[]{Button("Save","保存个人预设",()=>{var r=presets.Save(context.Scope,name,Draft());notice=r.IsSuccess?"已保存至本人预设。":r.Error.Message;},name.Length>0),
                Button("Load","载入到草稿",()=>{var r=presets.Load(name);if(r.IsSuccess){Load(r.Value);editing=true;notice="已载入草稿。";}else notice=r.Error.Message;},edit&&name.Length>0)}));
            rows.Add(new ViewComponent("Actions",ComponentKind.Row,children:new[]{Button("Accepted","读取主机方案",()=>{Reload();if(form!=null)Load(form.Accepted);},pending==null),
                Button("Submit","提交本次开局",Submit,edit),Button("Close","关闭",Close)}));
            if(!model.Editable)rows.Add(new ViewComponent("Locked",ComponentKind.Text,"本角色的原生开局已确定。"));
            if(notice.Length>0)rows.Add(new ViewComponent("Notice",ComponentKind.Text,notice));
            return new ViewComponent("Body",ComponentKind.Scroll,children:rows);
        }
    }
}
