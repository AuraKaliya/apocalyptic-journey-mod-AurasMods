using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private ScopeRef? schoolScope;
        private OwnerRef? schoolPlayer;
        private string query="";
        private bool warehouseOnly,placing;
        private int page;
        private const int PageSize=10;
        private static Result<Unit> Done()=>Result<Unit>.Success(Unit.Value);
        private static string Intent()=>Guid.NewGuid().ToString("N");
        private static string Name(CapturedIndividual c)=>c.OriginalForm?.Name??c.Definition;
        private void BeginSchool(ScopeRef scope)
        {
            if(!schoolScope.Equals(scope)||!schoolPlayer.Equals(scopes.LocalPlayer))
            {selected=null;query="";page=0;warehouseOnly=false;}
            schoolScope=scope;schoolPlayer=scopes.LocalPlayer;
            message="";artifacts.Close();buttons.Clear();placing=false;
        }
        private bool Owns(ScopeRef scope)=>schoolScope.Equals(scope)&&scopes.HasLocalPlayer&&schoolPlayer.Equals(scopes.LocalPlayer);
        private ViewComponent Render(ViewContext ctx)=>visible.Equals(ctx.Scope)&&Owns(ctx.Scope)?
            RenderSchool(ctx.Scope):new ViewComponent("Hidden",ComponentKind.Hidden);
        private Result<Unit> Click(ViewContext ctx,ViewAction action)=>SchoolClick(ctx.Scope,action);
        private Result<Unit> SchoolClick(ScopeRef scope,ViewAction action)
        {
            if(!Owns(scope)||!visible.Equals(scope)||choices.HasPendingInput)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前精灵窗口或选择已经改变。");
            message="";
            try
            {
            if(artifacts.Visible){if(!artifacts.Activate(action))return Result<Unit>.Success(Unit.Value);}
            else if(action.Key=="Close")
            {
                visible=null;artifacts.Close();buttons.Clear();
            }
            else if(action.Key=="Search"){query=(action.Value??"").Trim();page=0;}
            else if(buttons.TryGetValue(action.Key,out var run))
            {
                var result=run();if(!result.IsSuccess)message=result.Error.Message;
            }
            else return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择精灵。");
            }
            catch(Exception error){message=error.GetBaseException().Message;artifacts.Close();}
            return views.Refresh(window!);
        }

        private ViewComponent RenderSchool(ScopeRef scope)
        {
            if(!Owns(scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            buttons.Clear();
            if(artifacts.Visible)return artifacts.Render();
            var left=new List<ViewComponent>();var right=new List<ViewComponent>();int labels=0;
            ViewComponent Label(string value)=>new("Text"+labels++,ComponentKind.Text,value);
            ViewComponent Button(string key,string title,Func<Result<Unit>> run,bool allowed=true)
            {
                buttons.Add(key,run);
                return new ViewComponent(key,ComponentKind.Button,title,enabled:allowed);
            }
            ViewComponent Row(string key,IEnumerable<ViewComponent> children)=>new(key,ComponentKind.Row,children:children);
            Result<Unit> Pick(string id){selected=id;placing=false;return Done();}
            ScopeRef? rosterScope=scope;
            var roster=carry.GetRoster(Collection,rosterScope);
            var owned=collections.GetCollection(Collection);
            var deployment=dev.GetSelected(scope,Collection);
            var index=owned.IsSuccess?owned.Value.Individuals.Where(i=>i.IsSettled).ToDictionary(i=>i.Id,StringComparer.Ordinal):
                new Dictionary<string,CapturedIndividual>(StringComparer.Ordinal);
            var slots=roster.IsSuccess?roster.Value.Slots.ToArray():Array.Empty<string?>();
            string? next=deployment.IsSuccess?deployment.Value:null;
            if(selected==null||!index.ContainsKey(selected))
                selected=next!=null&&index.ContainsKey(next)?next:slots.FirstOrDefault(id=>id!=null&&index.ContainsKey(id))??index.Keys.FirstOrDefault();
            left.Add(Label("精灵　·　本局携带"));
            if(!roster.IsSuccess){left.Add(Label(roster.Error.Message));left.Add(Button("RetryRoster","重新读取本局携带队",Done));}
            if(!owned.IsSuccess)left.Add(Label(owned.Error.Message));
            var first=startup.GetStatus(Collection);if(!first.IsSuccess)left.Add(Label(first.Error.Message));
            if(placing)left.Add(Label("选择目标位置。已有成员时，两只精灵交换位置，仓库中的精灵会替换原成员。"));
            for(int start=0;start<slots.Length;start+=3)
            {
                var cells=new List<ViewComponent>();
                for(int i=start;i<Math.Min(start+3,slots.Length);i++)
                {
                    int position=i;var id=slots[i];var source=selected;
                    string name=id==null?"空位":index.TryGetValue(id,out var c)?Name(c):"资料不可用";
                    cells.Add(Button("Slot"+i,(i+1)+" "+(id!=null&&id==next?"★ ":"")+name,()=>{
                        if(!placing&&id!=null)return Pick(id);
                        if(source==null||!index.ContainsKey(source))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"请先选择精灵。");
                        var change=slots.ToArray();int from=Array.IndexOf(change,source);
                        if(from>=0)change[from]=id;
                        change[position]=source;
                        var result=AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,change,Intent()));
                        if(result.IsSuccess)placing=false;
                        return result;
                    },placing?source!=null&&source!=id:id!=null&&index.ContainsKey(id)));
                }
                left.Add(Row("Slots"+start,cells));
            }
            if(selected!=null&&roster.IsSuccess)
            {
                var source=selected;
                var actions=new List<ViewComponent>{Button("Place",placing?"取消换位":"选择携带位置",()=>{placing=!placing;return Done();})};
                if(slots.Contains(source))actions.Add(Button("Remove","移出携带队",()=>{
                    var change=slots.Select(id=>id==source?null:id).ToArray();
                    placing=false;return AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,change,Intent()));
                }));
                left.Add(Row("Team",actions));
            }
            left.Add(Row("Filter",new[]{Label("精灵仓库"),Button("Warehouse",warehouseOnly?"仅仓库 · 显示全部":"全部 · 仅看仓库",()=>{
                warehouseOnly=!warehouseOnly;page=0;return Done();
            })}));
            left.Add(new ViewComponent("Search",ComponentKind.Input,query,accessibleName:"按名称或个体编号检索"));
            var matches=index.Values.Where(c=>(!warehouseOnly||!slots.Contains(c.Id))&&
                (SpiritArchive.Match(Name(c),query)||SpiritArchive.Match(c.Id,query)||SpiritArchive.Match(c.Definition,query)))
                .OrderBy(c=>Name(c),StringComparer.CurrentCulture).ThenBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            int last=Math.Max(0,(matches.Length-1)/PageSize);page=Math.Min(page,last);
            foreach(var c in matches.Skip(page*PageSize).Take(PageSize))
                left.Add(Button("Pick"+c.Id,(selected==c.Id?"● ":"")+(slots.Contains(c.Id)?"携带　":"仓库　")+Name(c)+" · "+
                    c.Id.Substring(0,Math.Min(8,c.Id.Length)),()=>Pick(c.Id)));
            if(matches.Length==0)left.Add(Label("没有符合条件的精灵。"));
            if(owned.IsSuccess&&owned.Value.Individuals.Any(c=>!c.IsSettled))left.Add(Label("正在结算的精灵将在结算后开放操作。"));
            if(last>0)left.Add(Row("Pages",new[]{Button("Previous","上一页",()=>{page--;return Done();},page>0),
                Label((page+1)+" / "+(last+1)),Button("Next","下一页",()=>{page++;return Done();},page<last)}));
            if(message.Length!=0)right.Add(Label(message));
            if(!deployment.IsSuccess)right.Add(Label(deployment.Error.Message));
            if(selected!=null&&index.TryGetValue(selected,out var active))
            {
                right.Add(Label(Name(active)+(next==active.Id?"　·　下次出战":"")));
                if(active.OriginalForm is {} form)
                {
                    if(!string.IsNullOrWhiteSpace(form.Animation))
                        right.Add(new ViewComponent("Portrait",ComponentKind.NativePortrait,"暂无立绘",resource:form.Animation));
                    if(!string.IsNullOrWhiteSpace(form.Description))right.Add(Label(form.Description));
                }
                var preview=dev.PreviewLoadout(Collection,active.Id,Deployment);
                var progress=preview.IsSuccess?preview.Value.Growth:null;
                bool baseOnly=progress==null;
                if(baseOnly)
                {
                    var original=growth.GetGrowth(Collection,active.Id,Deployment);
                    if(original.IsSuccess)progress=original.Value;else right.Add(Label(original.Error.Message));
                }
                if(progress!=null)
                {
                    var g=progress;var o=g.Origins;
                    right.Add(Label("等级 "+g.Level+"　经验 "+(g.NextLevelExperience==0?"已满":g.Experience+" / "+g.NextLevelExperience)+"　资质 "+g.Aptitude));
                    right.Add(Label((baseOnly?"基础值　":"")+"魔力 "+o.Magic+"　精神 "+o.Spirit+"　幸运 "+o.Luck+"　感知 "+o.Perception));
                }
                if(preview.IsSuccess)
                {
                    var loadout=preview.Value;var effects=loadout.EquipmentStats;
                    right.Add(Label("下次出战　生命 "+loadout.Attributes.Health+"　攻击 "+loadout.Attributes.Attack+"　护甲 "+loadout.Attributes.Defense));
                    right.Add(Label("意图能量 "+((loadout.Growth?.IntentEnergy??0)+(effects?.IntentEnergy??0))+"　速度 "+((loadout.Abilities?.Speed??100)+(effects?.Initiative??0))));
                    if(loadout.Abilities is CompanionTrainingView skills)
                    {
                        right.Add(Label("元素　"+SpiritArchive.Element(skills.Element)));
                        foreach(var ability in skills.Abilities.Where(a=>a.Id==skills.Passive||skills.EquippedIntents.Contains(a.Id)))
                            right.Add(Label(ability.Name+"　"+ability.Description));
                    }
                    if(effects!=null)
                    {
                        foreach(var status in effects.OpeningStatuses)right.Add(Label("开场状态 "+status.Key+" × "+status.Value));
                        foreach(var bonus in effects.AppliedSets)right.Add(Label("已生效套装 "+bonus));
                    }
                }
                else right.Add(Label(preview.Error.Message));
                right.Add(Row("Deployment",new[]{
                        Button("Select","设为本局出战",()=>AsUnit(dev.SelectDeployment(scope,Collection,active.Id,Intent())),next!=active.Id&&slots.Contains(active.Id)),
                        Button("Deselect","清除出战选择",()=>AsUnit(dev.SelectDeployment(scope,Collection,null,Intent())),next!=null)}));
                right.Add(Label("圣遗物　·　选择部位更换"));
                var gear=dev.GetEquipment(Collection);var rules=dev.GetRules(Collection);
                if(!gear.IsSuccess)right.Add(Label(gear.Error.Message));
                if(!rules.IsSuccess)right.Add(Label(rules.Error.Message));
                for(int i=0;i<SpiritArchive.Slots.Length;i++)
                {
                    string slot=SpiritArchive.Slots[i],name="未装备";
                    if(active.Equipment.TryGetValue(slot,out var id))
                    {
                        var piece=gear.IsSuccess?gear.Value.FirstOrDefault(g=>g.Id==id):null;
                        name=piece==null?"装备资料不可用":(rules.IsSuccess?rules.Value.FirstOrDefault(r=>r.Id==piece.Rule)?.Rule.Name??piece.Rule:piece.Rule)+"　+"+piece.Level;
                    }
                    right.Add(Button("Gear"+i,SpiritArchive.Parts[i]+"　"+name,()=>{artifacts.Change(active,slot);return Done();}));
                }
                right.Add(Button("Abilities","意图、被动与元素",()=>{SpiritPages.Abilities(artifacts,training,active.Id);return Done();}));
            }
            else right.Add(Label("选择精灵后可查看属性、技能和装备。"));
            return GuiControls.SplitColumns("SpiritWindow",
                new ViewComponent("Roster",ComponentKind.Column,children:new[]{
                    new ViewComponent("List",ComponentKind.Scroll,children:left),
                    Button("Artifacts","换装、强化、分解与祈愿",()=>{artifacts.Open(selected??"");return Done();})}),
                new ViewComponent("Profile",ComponentKind.Column,children:new[]{
                    new ViewComponent("Details",ComponentKind.Scroll,children:right),
                    Button("Close","关闭",Done)}));
        }
    }
}
