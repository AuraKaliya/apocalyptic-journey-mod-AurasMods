using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private IViewApi? rosterViews;private ViewRegistration? rosterPanel;
    private (ScopeRef Scope,string Owner,string Profile,string Plan)? openedTraining;
    private string selectedBody="",enteredName="",legacyJson="",rosterMessage="",confirmation="",choice="";
    private Revision displayed;private bool importing;
    internal void ConfigureTrainingView(IViewApi views)
    {
        rosterViews=views;
        var panel=views.RegisterView(new ViewDefinition("FamiliarTrainingRoster","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,new ViewRect(.22f,.12f,.82f,.89f)),capturesInput:true),RenderRoster,HandleRoster);
        if(!panel.IsSuccess)throw new InvalidOperationException(panel.Error.Message);rosterPanel=panel.Value;
    }
    private Result<Unit> OpenTraining(SessionAccess owner,ScopeRef scope,string plan,string partner="")
    {
        var read=owner.CheckRead(scope);if(!read.IsSuccess)return read;
        if(rosterPanel==null||!owner.HasLocalPlayer||OwnProfile is not string profile||!PlanId(plan))return TrainingFail<Unit>(CoreErrorCode.SourceUnavailable,"本人资料或面板不可用。");
        if(partner.Length>0)
        {
            var roster=BindTraining(owner).GetOwnRoster(scope,plan);
            if(!roster.IsSuccess||!roster.Value.Members.Any(m=>m.Partner==partner))
                return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原使魔已不在名录中。");
        }
        openedTraining=(scope,owner.LocalPlayer.Id,profile,plan);selectedBody=partner;enteredName="";choice="";confirmation="";legacyJson="";rosterMessage="";importing=false;
        return rosterViews!.Refresh(rosterPanel);
    }
    private bool ValidWindow()=>openedTraining.HasValue&&host.HasLocalPlayer&&host.LocalPlayer.Id==openedTraining.Value.Owner&&OwnProfile==openedTraining.Value.Profile&&scopes.IsLive(openedTraining.Value.Scope);
    private static ViewComponent Box(string id,params ViewComponent[] nodes)=>new ViewComponent(id,ComponentKind.Row,children:nodes);
    private static ViewComponent Button(string id,string label,bool enabled=true)=>new ViewComponent(id,ComponentKind.Button,label,enabled:enabled);
    private static ViewComponent Label(string id,string value)=>new ViewComponent(id,ComponentKind.Text,value);
    private ViewComponent RenderRoster(ViewContext ctx)
    {
        if(!ValidWindow())return new ViewComponent("Hidden",ComponentKind.Hidden);
        var view=openedTraining!.Value;var result=BindTraining(host).GetOwnRoster(view.Scope,view.Plan);
        var rows=new List<ViewComponent>();
        if(!result.IsSuccess){rows.Add(Label("Issue",result.Error.Message));rows.Add(Button("Close","关闭"));return new ViewComponent("Roster",ComponentKind.Column,children:rows);}
        var roster=result.Value;var body=roster.Members.FirstOrDefault(x=>x.Partner==selectedBody)??roster.Members.FirstOrDefault();
        displayed=roster.Revision;
        if(body!=null)
        {
            selectedBody=body.Partner;choice=body.Pending?.Id??"";
            rows.Add(Box("Navigation",Button("Prev","上一只"),Label("Identity",body.Name+"　"+body.Partner),Button("Next","下一只")));
            rows.Add(Label("Stats","等级 "+body.Level+"　经验 "+body.Experience+"/"+body.ExperienceNeeded+"　资质 "+body.Aptitude+"　重生 "+body.Rebirths));
            foreach(var b in body.Blessings)rows.Add(Label("Bless."+rows.Count,b.Name+"　"+b.Description));
            if(body.Pending!=null)
            {
                rows.Add(Label("Pending","选择 "+body.Pending.AtLevel+" 级"+(body.Pending.IsFinal?"最终":"成长")+"祝福"));
                foreach(var b in body.Pending.Options)rows.Add(Button("Pick."+b.Id,b.Name+"　"+b.Description));
            }
            rows.Add(Box("RenameRow",new ViewComponent("Name",ComponentKind.Input,enteredName,accessibleName:"使魔昵称"),Button("Rename","保存昵称")));
            if(body.Level==10)rows.Add(Button("Rebirth",confirmation=="rebirth"?"确认重生，清除本轮等级和祝福":"重生",body.Pending==null));
            if(TrainingAdventure() is ScopeRef adventure)
            {
                var frozen=BindTraining(host).GetRunSnapshot(adventure,view.Plan);
                if(frozen.IsSuccess)rows.Add(Label("Run","本局出发时　"+frozen.Value.Name+"　等级 "+frozen.Value.Level+"　资质 "+frozen.Value.Aptitude));
            }
        }
        if(importing)
        {
            rows.Add(Label("LegacyLabel","粘贴属于本人的旧使魔 JSON，导入会保留原件与已存在的培养进度。"));
            rows.Add(new ViewComponent("LegacyJson",ComponentKind.Input,legacyJson,accessibleName:"本人旧使魔 JSON 正文"));
            rows.Add(Button("Import",confirmation=="import"?"确认导入本人的原件":"核对并导入",legacyJson.Length>0));
        }
        else rows.Add(Button("ShowImport","导入本人旧档"));
        if(rosterMessage!="")rows.Add(Label("Result",rosterMessage));
        return new ViewComponent("Roster",ComponentKind.Column,children:new[]{new ViewComponent("Rows",ComponentKind.Scroll,children:rows),Button("Close","关闭")});
    }
    private Result<Unit> HandleRoster(ViewContext ctx,ViewAction action)
    {
        if(!ValidWindow())return TrainingFail<Unit>(CoreErrorCode.ScopeClosed,"原使魔面板已关闭。");
        var view=openedTraining!.Value;var api=BindTraining(host);var key=action.Key;var state=Trained();
        if(key=="Close")openedTraining=null;
        else if(key=="Name"){enteredName=action.Value??"";confirmation="";return Trained();}
        else if(key=="LegacyJson"){legacyJson=action.Value??"";confirmation="";return Trained();}
        else if(key=="ShowImport"){importing=true;confirmation="";}
        else if(key=="Prev"||key=="Next")
        {
            var read=api.GetOwnRoster(view.Scope,view.Plan);if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
            var bodies=read.Value.Members.ToList();int index=bodies.FindIndex(v=>v.Partner==selectedBody);
            if(bodies.Count>0)selectedBody=bodies[(index+(key=="Next"?1:-1)+bodies.Count)%bodies.Count].Partner;
            enteredName="";confirmation="";rosterMessage="";
        }
        else
        {
            string intent=Guid.NewGuid().ToString("N");
            if(key.StartsWith("Pick.",StringComparison.Ordinal))state=api.ChooseBlessing(view.Scope,view.Plan,selectedBody,choice,key.Substring(5),displayed,intent);
            else if(key=="Rename")state=api.Rename(view.Scope,view.Plan,selectedBody,enteredName,displayed,intent);
            else if(key=="Rebirth"&&confirmation=="rebirth")state=api.Rebirth(view.Scope,view.Plan,selectedBody,displayed,intent);
            else if(key=="Import"&&confirmation=="import")state=api.ImportOwnLegacy(view.Scope,view.Plan,Encoding.UTF8.GetBytes(legacyJson),displayed,intent);
            else if(key=="Import"||key=="Rebirth"){confirmation=key=="Import"?"import":"rebirth";return rosterViews!.Refresh(rosterPanel!);}
            else return TrainingFail<Unit>(CoreErrorCode.InvalidInput,"未知使魔管理操作。");
            confirmation="";rosterMessage=state.IsSuccess?"本人培养记录已保存。":state.Error.Message;
            if(state.IsSuccess&&key=="Import"){importing=false;legacyJson="";}
        }
        return rosterViews!.Refresh(rosterPanel!);
    }
}
