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
        private bool warehouseOnly,placing,showGear,browsing;
        private int destination=-1;
        private string? returnMember;
        private void LeaveStorage(bool restore)
        {
            if(restore&&browsing)selected=returnMember;
            destination=-1;returnMember=null;browsing=placing=showGear=false;
        }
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
            message="";artifacts.Close();buttons.Clear();LeaveStorage(false);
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
                if(placing)placing=false;
                else if(browsing)LeaveStorage(true);
                else{visible=null;artifacts.Close();buttons.Clear();}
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
            var commands=new List<ViewComponent>();var right=new List<ViewComponent>();int labels=0;
            ViewComponent Label(string value)=>new("Text"+labels++,ComponentKind.Text,value);
            ViewComponent Button(string key,string title,Func<Result<Unit>> run,bool allowed=true)
            {
                buttons.Add(key,run);
                return GuiControls.Action(key,title,allowed).WithAction(GuiActionRole.Standard,size:GuiControlSize.Compact);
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
                selected=next!=null&&index.ContainsKey(next)?next:slots.FirstOrDefault(id=>id!=null&&index.ContainsKey(id))??(browsing?index.Keys.FirstOrDefault():null);
            var names=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var group in index.Values.GroupBy(Name,StringComparer.CurrentCulture))
            {
                int ordinal=0;bool duplicate=group.Skip(1).Any();
                foreach(var member in group.OrderBy(c=>c.Id,StringComparer.Ordinal))
                    names[member.Id]=duplicate?group.Key+"（"+(++ordinal)+"）":group.Key;
            }
            Result<Unit> Browse(int position)
            {
                if(!browsing)returnMember=selected;
                destination=position;browsing=true;placing=showGear=false;
                return Done();
            }
            Result<Unit> Place(string source,int position)
            {
                // A selection never writes the roster. Only commit the exact revision offered on screen.
                if(!roster.IsSuccess||!index.ContainsKey(source)||(uint)position>=(uint)slots.Length)
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"携带队伍已变化。");
                var change=slots.ToArray();
                int from=Array.IndexOf(change,source);
                if(from>=0)change[from]=change[position];
                change[position]=source;
                var saved=AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,change,Intent()));
                if(saved.IsSuccess){LeaveStorage(false);selected=source;}
                return saved;
            }

            var carriedIds=slots.OfType<string>().Where(index.ContainsKey).ToArray();
            if(!roster.IsSuccess){right.Add(Label(roster.Error.Message));right.Add(Button("RetryRoster","重新读取本局携带队",Done));}
            if(!owned.IsSuccess)right.Add(Label(owned.Error.Message));
            var first=startup.GetStatus(Collection);if(!first.IsSuccess)right.Add(Label(first.Error.Message));
            if(!browsing&&selected!=null&&!carriedIds.Contains(selected))selected=carriedIds.FirstOrDefault();
            if(selected==null)placing=false;
            if(destination>=slots.Length||destination>=0&&slots[destination]!=null)destination=-1;
            var cells=new List<ViewComponent>();
            for(int i=0;i<slots.Length;i++)
            {
                int position=i;var id=slots[i];var source=selected;
                string name=id==null?"空位":names.TryGetValue(id,out var display)?display:"资料不可用";
                string marker=id!=null&&id==next?"出战":(i+1).ToString();
                cells.Add(Button("Slot"+i,marker+"\n"+name,()=>{
                    if(placing&&source!=null)return Place(source,position);
                    if(id==null)return Browse(position);
                    LeaveStorage(false);return Pick(id);
                },placing?source!=null&&source!=id:id==null||index.ContainsKey(id))
                    .WithAction(GuiActionRole.Choice,id==null?position==destination:id==selected));
            }
            if(browsing)
            {
                ViewComponent Filter(string key,string title,bool onlyWarehouse)=>
                    Button(key,title,()=>{warehouseOnly=onlyWarehouse;page=0;return Done();})
                        .WithAction(GuiActionRole.Choice,warehouseOnly==onlyWarehouse);
                left.Add(GuiControls.Search("Search",query,"搜索精灵名称"));
                left.Add(GuiControls.Segments("Filter",Filter("AllSpirits","全部",false),Filter("Warehouse","仅仓库",true)));
                var matches=index.Values.Where(c=>(!warehouseOnly||!slots.Contains(c.Id))&&SpiritArchive.Match(names[c.Id],query))
                    .OrderByDescending(c=>c.Id==next).ThenBy(c=>Name(c),StringComparer.CurrentCulture).ThenBy(c=>c.Id,StringComparer.Ordinal).ToArray();
                int last=Math.Max(0,(matches.Length-1)/PageSize);page=Math.Clamp(page,0,last);
                foreach(var c in matches.Skip(page*PageSize).Take(PageSize))
                    entries.Add(Button("Pick"+c.Id,(c.Id==next?"出战　":slots.Contains(c.Id)?"携带　":"仓库　")+names[c.Id],()=>Pick(c.Id))
                        .WithAction(GuiActionRole.Choice,selected==c.Id,size:GuiControlSize.Compact));
                if(matches.Length==0)entries.Add(Label("没有符合条件的精灵。"));
                if(owned.IsSuccess&&owned.Value.Individuals.Any(c=>!c.IsSettled))entries.Add(Label("正在结算的精灵将在结算后开放操作。"));
                left.Add(GuiControls.List("List",entries));
                if(last>0)left.Add(Row("Pages",new[]{Button("Previous","上一页",()=>{page--;return Done();},page>0),
                    Label((page+1)+" / "+(last+1)),Button("Next","下一页",()=>{page++;return Done();},page<last)}));
            }
            else
            {
                int at=Array.IndexOf(carriedIds,selected);
                Result<Unit> Step(int delta)=>Pick(carriedIds[(at+delta+carriedIds.Length)%carriedIds.Length]);
                left.Add(GuiControls.Section("CarriedCount","本局携带　"+carriedIds.Length+" / "+slots.Length));
                if(selected!=null&&index[selected].OriginalForm is {} hero)
                    left.Add(ViewComponent.NativePortrait("Portrait",new CharacterAppearance(index[selected].Definition,
                        ResourceUse.SpiritPortrait,form:hero.Variant,animation:hero.Animation),"暂无立绘",names[selected]));
                else left.Add(Label(carriedIds.Length==0?"从精灵仓库选择本局伙伴。":"暂无立绘"));
                if(carriedIds.Length>1)left.Add(Row("Cycle",new[]{
                    Button("PrevMember","上一只",()=>Step(-1)),Button("NextMember","下一只",()=>Step(1))}));
                commands.Add(Button("Browse","精灵仓库",()=>Browse(-1)));
            }
            commands.Add(Button("Artifacts","圣遗物与祈愿",()=>{artifacts.Open(selected??"");return Done();}));
            if(message.Length!=0)right.Add(Label(message));
            if(!deployment.IsSuccess)right.Add(Label(deployment.Error.Message));
            if(selected!=null&&index.TryGetValue(selected,out var active))
            {
                bool carried=slots.Contains(active.Id);
                right.Add(GuiControls.Heading("ProfileTitle",names[active.Id]+"　·　"+(next==active.Id?"下次出战":carried?"已携带":"仓库")));
                right.Add(Row("Tabs",new[]{
                    Button("Summary","出战详情",()=>{showGear=false;return Done();},showGear),
                    Button("Equipment","更换圣遗物",()=>{showGear=true;return Done();},!showGear),
                    Button("Abilities","意图与被动",()=>{SpiritPages.Abilities(artifacts,training,active.Id);return Done();})}));
                if(!showGear)
                {
                    if(browsing&&active.OriginalForm is {} form)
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
                if(carried)
                {
                    commands.Add(Button("Remove","移出队伍",()=>{
                        var change=slots.Select(id=>id==active.Id?null:id).ToArray();
                        var saved=AsUnit(carry.SetRoster(Collection,rosterScope,roster.Value.Revision,change,Intent()));
                        if(saved.IsSuccess){placing=false;selected=null;}
                        return saved;
                    },roster.IsSuccess&&!placing));
                    commands.Add(next==active.Id
                        ?Button("Deselect","取消出战",()=>AsUnit(dev.SelectDeployment(scope,Collection,null,Intent())),deployment.IsSuccess&&!placing)
                        :Button("Select","设为出战",()=>AsUnit(dev.SelectDeployment(scope,Collection,active.Id,Intent())),deployment.IsSuccess&&roster.IsSuccess&&!placing));
                }
                if(destination>=0&&!carried)
                    commands.Add(Button("Assign","加入 "+(destination+1)+" 号位",()=>Place(active.Id,destination)));
                else
                    commands.Add(Button("Place",placing?"取消换位":carried?"调整位置":"加入队伍",()=>{placing=!placing;return Done();},roster.IsSuccess));
            }
            else if(browsing)right.Add(Label("选择精灵查看出战属性、意图和圣遗物。"));
            else right.Add(GuiControls.Section("NoTeam","本局尚未携带精灵"));
            commands.Add(Button("Close",browsing||placing?"返回":"关闭",Done));
            var footer=new List<ViewComponent>();
            if(cells.Count!=0)footer.Add(GuiControls.TableRow("CarriedSlots",cells.ToArray()));
            footer.Add(Row("Commands",commands));
            string title=placing?"选择目标位置　·　已有成员会交换或回到仓库":browsing?
                destination>=0?"精灵仓库　·　第 "+(destination+1)+" 位":"精灵仓库":"精灵伙伴";
            return GuiControls.Workspace("SpiritWindow",GuiControls.Heading("RosterTitle",title),
                GuiControls.SplitColumns("SpiritPanes",new ViewComponent(browsing?"Storage":"Roster",ComponentKind.Column,children:left),
                    GuiControls.List("Details",right)),new ViewComponent("Team",ComponentKind.Column,children:footer));
        }
    }
}
