using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static class SpiritPanelText
{
    // Native monster notes use their own title/main grammar. Map panels use
    // plain-text controls, so turn each heading and its body into one paragraph.
    internal static string Description(string? source)
    {
        if(string.IsNullOrWhiteSpace(source))return "";
        string plain=Regex.Replace(source,@"<title>|<br\s*/?>","\n",RegexOptions.IgnoreCase);
        plain=Regex.Replace(plain,"</title>","　",RegexOptions.IgnoreCase);
        plain=Regex.Replace(plain,@"</?[a-zA-Z][^<>]*>","");
        return string.Join("\n",plain.Split('\n').Select(line=>line.Trim()).Where(line=>line.Length!=0&&!line.Contains("{")));
    }
}

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private ScopeRef? schoolScope;
        private OwnerRef? schoolPlayer;
        private string query="";
        private bool warehouseOnly,placing,showGear;
        private int page;
        private const int PageSize=10;
        private static Result<Unit> Done()=>Result<Unit>.Success(Unit.Value);
        private static string Intent()=>Guid.NewGuid().ToString("N");
        private static string Name(CapturedIndividual c)=>c.OriginalForm is {} form&&!string.IsNullOrWhiteSpace(form.Name)&&form.Name!=c.Definition?form.Name:"未命名精灵";
        private void BeginSchool(ScopeRef scope)
        {
            if(!schoolScope.Equals(scope)||!schoolPlayer.Equals(scopes.LocalPlayer))
            {selected=null;query="";page=0;warehouseOnly=false;}
            schoolScope=scope;schoolPlayer=scopes.LocalPlayer;
            message="";artifacts.Close();buttons.Clear();placing=false;showGear=false;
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
            var left=new List<ViewComponent>();var entries=new List<ViewComponent>();
            var profile=new List<ViewComponent>();var right=new List<ViewComponent>();int labels=0;
            ViewComponent Label(string value)=>new("Text"+labels++,ComponentKind.Text,value);
            ViewComponent Button(string key,string title,Func<Result<Unit>> run,bool allowed=true)
            {
                buttons.Add(key,run);
                return new ViewComponent(key,ComponentKind.Button,title,enabled:allowed);
            }
            ViewComponent Row(string key,IEnumerable<ViewComponent> children)=>new(key,ComponentKind.Row,children:children);
            Result<Unit> Pick(string id){selected=id;placing=false;showGear=false;return Done();}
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
            var names=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var group in index.Values.GroupBy(Name,StringComparer.CurrentCulture))
            {
                int ordinal=0;bool duplicate=group.Skip(1).Any();
                foreach(var member in group.OrderBy(c=>c.Id,StringComparer.Ordinal))
                    names[member.Id]=duplicate?group.Key+"（"+(++ordinal)+"）":group.Key;
            }
            left.Add(GuiControls.Heading("RosterTitle","携带队伍　"+slots.Count(s=>s!=null)+" / "+slots.Length));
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
                    string name=id==null?"空位":names.TryGetValue(id,out var display)?display:"资料不可用";
                    cells.Add(Button("Slot"+i,(id!=null&&id==next?"★ ":id==null?(i+1)+" ":"")+name,()=>{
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
                var actions=new List<ViewComponent>{Button("Place",placing?"取消选择":slots.Contains(source)?"调整位置":"加入携带队",()=>{placing=!placing;return Done();})};
                if(slots.Contains(source))actions.Add(Button("Remove","移出携带队",()=>{
                    var change=slots.Select(id=>id==source?null:id).ToArray();
                    placing=false;return AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,change,Intent()));
                }));
                left.Add(Row("Team",actions));
            }
            ViewComponent Filter(string key,string title,bool onlyWarehouse)=>
                Button(key,title,()=>{warehouseOnly=onlyWarehouse;page=0;return Done();})
                    .WithAction(GuiActionRole.Choice,warehouseOnly==onlyWarehouse);
            left.Add(GuiControls.Search("Search",query,"搜索精灵名称"));
            left.Add(GuiControls.Segments("Filter",Filter("AllSpirits","全部",false),Filter("Warehouse","仅仓库",true)));
            var matches=index.Values.Where(c=>(!warehouseOnly||!slots.Contains(c.Id))&&SpiritArchive.Match(names[c.Id],query))
                .OrderByDescending(c=>c.Id==next).ThenBy(c=>Name(c),StringComparer.CurrentCulture).ThenBy(c=>c.Id,StringComparer.Ordinal).ToArray();
            int last=Math.Max(0,(matches.Length-1)/PageSize);page=Math.Clamp(page,0,last);
            foreach(var c in matches.Skip(page*PageSize).Take(PageSize))
                entries.Add(Button("Pick"+c.Id,(selected==c.Id?"● ":"")+(c.Id==next?"出战　":slots.Contains(c.Id)?"携带　":"仓库　")+names[c.Id],()=>Pick(c.Id)));
            if(matches.Length==0)entries.Add(Label("没有符合条件的精灵。"));
            if(owned.IsSuccess&&owned.Value.Individuals.Any(c=>!c.IsSettled))entries.Add(Label("正在结算的精灵将在结算后开放操作。"));
            left.Add(new ViewComponent("List",ComponentKind.Scroll,children:entries));
            if(last>0)left.Add(Row("Pages",new[]{Button("Previous","上一页",()=>{page--;return Done();},page>0),
                Label((page+1)+" / "+(last+1)),Button("Next","下一页",()=>{page++;return Done();},page<last)}));
            left.Add(Button("Artifacts","圣遗物仓库与祈愿",()=>{artifacts.Open(selected??"");return Done();}));
            if(message.Length!=0)right.Add(Label(message));
            if(!deployment.IsSuccess)right.Add(Label(deployment.Error.Message));
            if(selected!=null&&index.TryGetValue(selected,out var active))
            {
                bool carried=slots.Contains(active.Id);
                profile.Add(GuiControls.Heading("ProfileTitle",names[active.Id]+"　·　"+(next==active.Id?"下次出战":carried?"已携带":"仓库")));
                profile.Add(Row("Tabs",new[]{
                    Button("Summary","出战详情",()=>{showGear=false;return Done();},showGear),
                    Button("Equipment","更换圣遗物",()=>{showGear=true;return Done();},!showGear),
                    Button("Abilities","意图与被动",()=>{SpiritPages.Abilities(artifacts,training,active.Id);return Done();})}));
                if(!showGear)
                {
                    if(active.OriginalForm is {} form)
                        right.Add(ViewComponent.NativePortrait("Portrait",new CharacterAppearance(active.Definition,
                            ResourceUse.SpiritPortrait,form:form.Variant,animation:form.Animation),"暂无立绘",names[active.Id]));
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
                        right.Add(GuiControls.Section("BattleStats","出战属性"));
                        right.Add(Label("生命 "+loadout.Attributes.Health+"　攻击 "+loadout.Attributes.Attack+"　护甲 "+loadout.Attributes.Defense));
                        right.Add(Label("意图能量 "+((loadout.Growth?.IntentEnergy??0)+(effects?.IntentEnergy??0))+"　速度 "+((loadout.Abilities?.Speed??100)+(effects?.Initiative??0))));
                        if(loadout.Abilities is CompanionTrainingView skills)
                        {
                            right.Add(Label("元素　"+SpiritArchive.Element(skills.Element)));
                            foreach(var ability in skills.Abilities.Where(a=>a.Id==skills.Passive||skills.EquippedIntents.Contains(a.Id)))
                            {
                                string suffix=ability.Id==skills.Passive?"被动":"能量 "+ability.Cost+(ability.Cooldown>0?"　冷却 "+ability.Cooldown+" 回合":"");
                                right.Add(GuiControls.Section("Skill"+labels++,ability.Name+"　·　"+suffix));
                                string description=SpiritPanelText.Description(ability.Description);
                                if(description.Length!=0)right.Add(Label(description));
                            }
                        }
                        if(effects!=null)
                        {
                            if(effects.OpeningStatuses.Count>0||effects.AppliedSets.Count>0)
                                right.Add(Label("开场状态 "+effects.OpeningStatuses.Count+" 种　套装效果 "+effects.AppliedSets.Count+" 项"));
                        }
                    }
                    else right.Add(Label(preview.Error.Message));
                    string lore=SpiritPanelText.Description(active.OriginalForm?.Description);
                    if(lore.Length!=0){right.Add(GuiControls.Section("Lore","精灵介绍"));right.Add(Label(lore));}
                }
                else
                {
                    right.Add(GuiControls.Section("GearTitle","选择部位更换圣遗物"));
                    var gear=dev.GetEquipment(Collection);var rules=dev.GetRules(Collection);
                    if(!gear.IsSuccess)right.Add(Label(gear.Error.Message));
                    if(!rules.IsSuccess)right.Add(Label(rules.Error.Message));
                    for(int i=0;i<SpiritArchive.Slots.Length;i++)
                    {
                        string slot=SpiritArchive.Slots[i],name="未装备";
                        if(active.Equipment.TryGetValue(slot,out var id))
                        {
                            var piece=gear.IsSuccess?gear.Value.FirstOrDefault(g=>g.Id==id):null;
                            name=piece==null?"装备资料不可用":(rules.IsSuccess?rules.Value.FirstOrDefault(r=>r.Id==piece.Rule)?.Rule.Name??"圣遗物":"圣遗物")+"　+"+piece.Level;
                        }
                        right.Add(Button("Gear"+i,SpiritArchive.Parts[i]+"　"+name,()=>{artifacts.Change(active,slot);return Done();}));
                    }
                }
                profile.Add(new ViewComponent("Details",ComponentKind.Scroll,children:right));
                profile.Add(Row("Deployment",new[]{
                    next==active.Id?Button("Deselect","取消出战",()=>AsUnit(dev.SelectDeployment(scope,Collection,null,Intent()))):
                        Button("Select",carried?"设为本局出战":placing?"请在左侧选择位置":"加入携带队",()=>{
                            if(carried)return AsUnit(dev.SelectDeployment(scope,Collection,active.Id,Intent()));
                            placing=true;return Done();
                        },deployment.IsSuccess&&roster.IsSuccess&&(carried||!placing)),
                    Button("Close","关闭",Done)}));
            }
            else
            {
                right.Add(Label("选择精灵后可查看出战属性、意图和圣遗物。"));
                profile.Add(new ViewComponent("Details",ComponentKind.Scroll,children:right));
                profile.Add(Button("Close","关闭",Done));
            }
            return new ViewComponent("SpiritWindow",ComponentKind.SplitColumns,resource:"roster.panel",children:new[]{
                new ViewComponent("Roster",ComponentKind.Column,children:left),
                new ViewComponent("Profile",ComponentKind.Column,children:profile)});
        }
    }
}
