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
        private readonly ICompanionDevelopmentApi dev;
        private readonly ICompanionCollectionApi owners;
        private readonly IScopeLifecycle scopes;
        private readonly IChoiceApi choices;
        private readonly IViewApi views;
        private readonly ICompanionEquipmentApi gear;
        private readonly ICompanionCarryApi carry;
        private readonly SpiritArtifactWishes wishes;
        private readonly ICompanionTrainingApi training;
        private readonly Dictionary<string,Action> commands=new(StringComparer.Ordinal);
        private ViewRegistration window=null!;
        private ScopeRef? visible;
        private OwnerRef player;
        private string? selected,scheduled;
        private bool lostSelection;
        private string message="",returnPath="",expanded="";
        private int tab,stat=-1,slot,page;
        private int? edit;
        private string? candidate;
        private EquipmentChange? quote;
        private CompanionCarryRoster? roster;
        private readonly Dictionary<string,CapturedIndividual> people=new(StringComparer.Ordinal);
        private readonly Dictionary<string,CompanionLoadout> profiles=new(StringComparer.Ordinal);
        private readonly Dictionary<string,string> names=new(StringComparer.Ordinal);
        private readonly Dictionary<string,CompanionLoadout> bases=new(StringComparer.Ordinal);
        private EquipmentInventory? inventory;
        private Dictionary<string,CompanionRule>? rules;
        private bool Comparing=>edit.HasValue||quote!=null;
        private bool Details=>Comparing||stat>=0||expanded.Length!=0;
        private IEquipmentChangeApi Changes=>dev as IEquipmentChangeApi??throw new InvalidOperationException("当前版本不支持换装预览。");
        private static string Intent()=>Guid.NewGuid().ToString("N");
        private static T Read<T>(Result<T> value)=>value.IsSuccess?value.Value:throw new InvalidOperationException(value.Error.Message);

        internal SpiritSchool(ICompanionDevelopmentApi dev,ICompanionCollectionApi owners,IScopeLifecycle scopes,
            IChoiceApi choices,IViewApi views,ICompanionEquipmentApi gear,ICompanionCarryApi carry,
            SpiritArtifactWishes wishes,ICompanionTrainingApi training)
        {
            this.dev=dev;this.owners=owners;this.scopes=scopes;this.choices=choices;this.views=views;
            this.gear=gear;this.carry=carry;this.wishes=wishes;this.training=training;
        }

        internal Result<Unit> Register()
        {
            var panel=views.RegisterView(new ViewDefinition("SpiritSchool","2",ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay,ViewRect.Fill),GuiControls.MapTheme,GuiWindowKind.MapWindow,"Back"),Render,Click);
            if(!panel.IsSuccess)return Result<Unit>.Failure(panel.Error);
            window=panel.Value;
            var entry=((IGuiSource)views).Gui.Register(new GuiMapEntry("OpenSpiritSchool","精灵背包","Terrias/Map.spirit",10,
                _=>new GuiEntryState("精灵背包 · 本局携带与出战")),ctx=>Open(ctx.Scope),_=>scopes.HasLocalPlayer);
            if(!entry.IsSuccess)return Result<Unit>.Failure(entry.Error);
            var observed=scopes.Observe(change=>{
                if(change.Kind==ScopeChangeKind.Closed&&visible.Equals(change.Scope))Close();
                if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle&&visible.HasValue)
                {Close();views.Refresh(window);}
            });
            return observed.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(observed.Error);
        }
        private Result<Unit> Open(ScopeRef scope)
        {
            if(!scopes.HasLocalPlayer||choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
            Close();
            visible=scope;player=scopes.LocalPlayer;
            return views.Refresh(window);
        }
        private bool Owns(ScopeRef scope)=>visible.Equals(scope)&&scopes.HasLocalPlayer&&player.Equals(scopes.LocalPlayer);
        private void Cancel()
        {
            candidate=null;quote=null;edit=null;stat=-1;expanded="";
        }
        private void ClearData()
        {
            roster=null;people.Clear();profiles.Clear();bases.Clear();names.Clear();inventory=null;rules=null;
            scheduled=null;lostSelection=false;jumpToSection=false;Cancel();
        }
        private void Close()
        {
            ClearData();visible=null;selected=null;commands.Clear();tab=slot=page=0;message=returnPath="";
        }
        private void Back()
        {
            if(!Details){Close();return;}
            Cancel();
        }
        private void Switch(string id,int target)
        {
            Cancel();selected=id;tab=target;page=0;returnPath="";
        }
        private void Commit(Func<Result<CompanionDevelopmentReceipt>> change,string success)
        {
            if(warehouse)
            {
                AssertSelection();
                Read(change());InvalidateWarehouse();message=success;return;
            }
            // An item can leave this adventure while the personal collection still owns it.
            var current=Read(carry.GetRoster(Collection,visible));
            if(roster==null||!current.Revision.Equals(roster.Revision)||selected==null||
                !current.Slots.SequenceEqual(roster.Slots)||!current.Slots.Contains(selected))
                throw new InvalidOperationException("本局携带或收藏已变化，请重新查看。");
            var live=Read(dev.PreviewLoadout(Collection,selected,Deployment));
            if(!profiles.TryGetValue(selected,out var original)||live.Fingerprint!=original.Fingerprint)
                throw new InvalidOperationException("出战资料已变化，请重新比较。");
            Read(change());
            ClearData();message=success;
        }
        private void Deselect(ScopeRef scope,string intent)
        {
            var current=Read(carry.GetRoster(Collection,scope));
            var actual=dev.GetSelected(scope,Collection);
            if(roster==null||!current.Revision.Equals(roster.Revision)||
                (lostSelection?actual.IsSuccess||actual.Error.Code!=CoreErrorCode.NeedsReconciliation:
                    !actual.IsSuccess||scheduled==null||actual.Value!=scheduled))
                throw new InvalidOperationException("原出战选择已变化，请刷新。");
            Read(dev.SelectDeployment(scope,Collection,null,intent));
            ClearData();message="已取消下次出战";
        }
        private Result<Unit> Click(ViewContext context,ViewAction action)
        {
            if(!Owns(context.Scope)||choices.HasPendingInput||!commands.TryGetValue(action.Key,out var run))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"精灵背包已变化，请重新选择。");
            commands.Clear();message="";
            try{run();}
            catch(InvalidOperationException e){message=e.Message;ClearData();}
            return views.Refresh(window);
        }

        // Keep only this adventure's settled members. A roster revision covers equipment, training and deployment too.
        private void Load(ScopeRef scope)
        {
            var current=Read(carry.GetRoster(Collection,scope));
            if(roster!=null&&roster.Revision.Equals(current.Revision)&&current.Slots.SequenceEqual(roster.Slots))return;
            if(Details)message="收藏已更新，请重新查看。";
            ClearData();
            var chosen=dev.GetSelected(scope,Collection);
            if(chosen.IsSuccess)scheduled=chosen.Value;
            else{lostSelection=chosen.Error.Code==CoreErrorCode.NeedsReconciliation;message=chosen.Error.Message;}
            if(current.Slots.Any(id=>id!=null))
            {
                var personal=Read(owners.GetCollection(Collection));
                if(!personal.Owner.Equals(player)||!personal.Revision.Equals(current.Revision))
                    throw new InvalidOperationException("个人收藏已变化，请刷新。");
                foreach(var c in personal.Individuals.Where(c=>c.IsSettled&&current.Slots.Contains(c.Id)))
                {
                    people.Add(c.Id,c);
                    var view=dev.PreviewLoadout(Collection,c.Id,Deployment);
                    if(view.IsSuccess&&view.Value.Abilities!=null&&view.Value.Growth!=null&&view.Value.IndividualRevision.Equals(c.Revision))
                        profiles.Add(c.Id,view.Value);
                    else message=view.IsSuccess?"部分精灵的成长资料暂不可用。":view.Error.Message;
                    var name=c.OriginalForm?.Name;
                    if(string.IsNullOrWhiteSpace(name)||name==c.Definition)name=view.IsSuccess?view.Value.Abilities?.DisplayName:null;
                    names[c.Id]=string.IsNullOrWhiteSpace(name)||name==c.Definition||view.IsSuccess&&name==view.Value.Abilities?.Species?"未命名精灵":name!;
                }
                foreach(var group in names.GroupBy(p=>p.Value).Where(g=>g.Count()>1).ToArray())
                {
                    int ordinal=0;
                    foreach(var item in group.OrderBy(p=>p.Key,StringComparer.Ordinal))names[item.Key]=group.Key+"（"+(++ordinal)+"）";
                }
            }
            if(selected==null||!profiles.ContainsKey(selected))
                selected=scheduled!=null&&profiles.ContainsKey(scheduled)?scheduled:current.Slots.FirstOrDefault(id=>id!=null&&profiles.ContainsKey(id));
            roster=current;
        }
        private ViewComponent Render(ViewContext ctx)
        {
            commands.Clear();
            if(!Owns(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
            try
            {
                Load(ctx.Scope);
                return Draw(ctx.Scope,selected==null?null:profiles[selected]);
            }
            catch(InvalidOperationException e)
            {
                commands.Clear();ClearData();message=e.Message;
                return Draw(ctx.Scope,null);
            }
        }
    }
}
