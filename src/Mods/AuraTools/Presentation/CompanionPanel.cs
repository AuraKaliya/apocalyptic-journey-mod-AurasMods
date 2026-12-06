using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation
{
    internal static class CompanionPanel
    {
        internal static Result<Unit> Register(ICoreSession session)
        {
            var views=session.GetService<IViewApi>();var projections=session.GetService<ICompanionProjectionApi>();var battle=session.GetService<ICompanionBattleApi>();
            if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
            if(!projections.IsSuccess)return Result<Unit>.Failure(projections.Error);
            if(!battle.IsSuccess)return Result<Unit>.Failure(battle.Error);
            ScopeRef? visible=null;ViewRegistration? panel=null;
            ViewComponent Render(ViewContext ctx)
            {
                if(!visible.Equals(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
                var rows=new List<ViewComponent>();
                void Label(string text)=>rows.Add(new ViewComponent("Row"+rows.Count,ComponentKind.Text,text));
                var units=projections.Value.GetUnits(ctx.Scope);
                if(!units.IsSuccess)Label(units.Error.Message);
                else foreach(var u in units.Value)
                {
                    var intent=battle.Value.GetUnitIntent(u.Unit);
                    Label(u.Definition+" · "+u.Unit.InstanceId+"　主人 "+(u.Owner?.Id??"无")+"　控制者 "+(u.Controller?.Id??"无"));
                    if(intent.IsSuccess){var i=intent.Value;Label("阵营 "+i.ActingTeam+"　行动 "+string.Join("、",i.Cards)+"　目标 "+string.Join("、",i.Targets));}
                }
                var facts=battle.Value.GetActionHistory(ctx.Scope);
                if(facts.IsSuccess)foreach(var f in facts.Value.Reverse().Take(12))
                    Label(f.CardDefinition+"　"+(f.OriginalOwner?.Id??"无主人")+" / "+(f.Controller?.Id??"无控制者")+"　"+(f.Skipped?"已跳过":"→ "+f.Target));
                if(rows.Count==0)Label("本场暂无伙伴行动。");
                return new ViewComponent("Panel",ComponentKind.Column,children:new[]{new ViewComponent("Rows",ComponentKind.Scroll,children:rows),
                    new ViewComponent("Refresh",ComponentKind.Button,"刷新"),new ViewComponent("Close",ComponentKind.Button,"关闭")});
            }
            var view=views.Value.RegisterView(new ViewDefinition("CompanionStatus","1",ScopeKind.Battle,new MountSpec(ViewSurface.Overlay,new ViewRect(.22f,.16f,.81f,.84f)),capturesInput:true),Render,
                (ctx,a)=>{if(a.Key=="Close")visible=null;return views.Value.Refresh(panel!);});
            if(!view.IsSuccess)return Result<Unit>.Failure(view.Error);panel=view.Value;
            var open=views.Value.RegisterView(new ViewDefinition("OpenCompanionStatus","1",ScopeKind.Battle,
                new MountSpec(ViewSurface.BattleHud,BattleHudButtons.Ownership),BattleHudButtons.Theme),
                _=>BattleHudButtons.Button("归属","伙伴与归属"),(ctx,_)=>{visible=ctx.Scope;return views.Value.Refresh(panel);});
            return open.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(open.Error);
        }
    }
}
