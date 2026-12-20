using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private sealed partial class SpiritSchool
    {
        private const string WarehouseBundle="spiritwarehouse.bundle",WarehouseDir="Assets/Terrias/GUI/SpiritWarehouse/",Palette="Assets/SpiritWarehousePalette.asset";
        private bool warehouse,opening;
        private ICompanionAscensionApi ranks=null!;
        private ICompanionProfileIndexApi index=null!;
        private readonly Dictionary<string,CompanionIndexEntry> records=new(StringComparer.Ordinal);
        private readonly Dictionary<string,CharacterAppearance> portraits=new(StringComparer.Ordinal);
        private readonly Dictionary<string,Action<string>> fields=new(StringComparer.Ordinal);
        private int chapter,lesson,seat=-1;
        private string search="";
        private int ordering;
        private readonly Dictionary<int,string> filters=new();
        private string[] shown=Array.Empty<string>();
        private Action? dialog,dialogBack;
        private string input="";
        private int[]? allocation;
        private readonly HashSet<string> donors=new(StringComparer.Ordinal);
        private int donorPage;
        private string? commandValue;
        private static string DisplayName(CompanionIndexEntry row)=>string.IsNullOrWhiteSpace(row.Name)||row.Name==row.Species?"未命名精灵":row.Name;

        internal Result<Unit> RegisterWarehouse(ICoreSession session,ScopeRef runtime,ICompanionIndexApi source,ICompanionAscensionApi progression)
        {
            if(source is not ICompanionProfileIndexApi profilesIndex)
                return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"当前版本不支持精灵收藏索引。");
            warehouse=true;index=profilesIndex;ranks=progression;
            var assets=session.GetService<IResourceApi>();
            if(!assets.IsSuccess)return Result<Unit>.Failure(assets.Error);
            var movie=assets.Value.RegisterResource(new ResourceDescriptor("Warehouse.Opening",ResourceKind.Video,new Version(1,0,0),
                "Resources/GUI/WishOpening.mp4","d9a9dea3762c6a7032d99e822d5ab5e42f8f30075802196ea3c0f8e04d76e644",ResourceSyncPolicy.SyncFromHost));
            // A missing optional clip must not disable collection access or affect the receipt.
            opening=movie.IsSuccess;
            var registration=views.RegisterView(new ViewDefinition("SpiritWarehouse","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.MapTheme,GuiWindowKind.Modal,"Back"),WarehouseView,WarehouseInput);
            if(!registration.IsSuccess)return Result<Unit>.Failure(registration.Error);
            window=registration.Value;
            var watch=scopes.Observe(change=>{
                if(visible.HasValue&&((change.Kind==ScopeChangeKind.Closed&&change.Scope.Equals(runtime))||
                    (change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind is ScopeKind.Adventure or ScopeKind.Battle)))DismissWarehouse();
            });
            if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);
            return SpiritArchive.Register(session,dev,wishes,()=>{
                ResetWarehouse();
                var result=Open(runtime);
                if(!result.IsSuccess)ResetWarehouse();
                return result;
            },()=>visible.HasValue,DismissWarehouse);
        }
        private void DismissWarehouse(){ResetWarehouse();views.Refresh(window);}
        private void ResetWarehouse()
        {
            Close();records.Clear();fields.Clear();filters.Clear();portraits.Clear();
            chapter=lesson=ordering=0;search="";shown=Array.Empty<string>();
            dialog=dialogBack=null;input="";ClearDraft();ResetInventory();
        }
        private void ClearDraft()
        {
            allocation=null;donors.Clear();donorPage=0;seat=-1;
        }
        private void InvalidateWarehouse()
        {
            ClearData();records.Clear();fields.Clear();dialog=dialogBack=null;input="";ClearDraft();
            batch=0;marked.Clear();
        }
        private void AssertRevision()
        {
            var next=Read(carry.GetRoster(Collection,null));
            if(roster==null||!next.Revision.Equals(roster.Revision)||!next.Slots.SequenceEqual(roster.Slots))
                throw new InvalidOperationException("收藏已更新，请重新确认。");
        }
        private void AssertSelection()
        {
            AssertRevision();
            if(selected==null||!profiles.TryGetValue(selected,out var old)||Read(dev.PreviewLoadout(Collection,selected,Deployment)).Fingerprint!=old.Fingerprint)
                throw new InvalidOperationException("该精灵的资料已变化，请重新比较。");
        }
        private void Save<T>(Func<Result<T>> apply,string notice)
        {
            AssertRevision();Read(apply());InvalidateWarehouse();message=notice;
        }
        private void Navigate(int area,int sub=0)
        {
            chapter=area;lesson=area==1?sub:0;slot=0;
            if(selected!=null)Switch(selected,area==0?sub:0);
            else{tab=page=0;Cancel();}
            ClearDraft();dialog=dialogBack=null;marked.Clear();batch=0;
        }
        private void HouseBack()
        {
            if(reception!=null){AdvanceWish();return;}
            if(dialog!=null)
            {
                var parent=dialogBack;dialog=dialogBack=null;
                parent?.Invoke();return;
            }
            if(batch!=0){marked.Clear();batch=0;return;}
            if(seat>=0){seat=-1;return;}
            if(Details){Cancel();return;}
            ResetWarehouse();
        }
        private Result<Unit> WarehouseInput(ViewContext context,ViewAction action)
        {
            if(!Owns(context.Scope)||choices.HasPendingInput)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"精灵仓库已关闭或正在等待选择。");
            commands.TryGetValue(action.Key,out var run);
            fields.TryGetValue(action.Key,out var field);
            if(run==null&&(action.Value==null||field==null))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"请重新选择当前操作。");
            commands.Clear();fields.Clear();message="";commandValue=action.Value;
            try
            {
                if(field!=null)field(action.Value!);
                else run!();
            }
            catch(InvalidOperationException e){message=e.Message;InvalidateWarehouse();}
            finally{commandValue=null;}
            return views.Refresh(window);
        }
        private void LoadWarehouse()
        {
            var current=Read(carry.GetRoster(Collection,null));
            if(roster!=null&&current.Revision.Equals(roster.Revision)&&current.Slots.SequenceEqual(roster.Slots))return;
            if(roster!=null){InvalidateWarehouse();message="收藏已更新，请重新确认。";}
            var rows=Read(index.ReadProfiles(Collection,Deployment));
            var registered=Read(dev.GetRules(Collection));
            rules=registered.ToDictionary(r=>r.Id,r=>r.Rule,StringComparer.Ordinal);
            records.Clear();names.Clear();
            foreach(var row in rows)records.Add(row.Id,row);
            foreach(var group in rows.GroupBy(DisplayName))
            {
                int n=0;bool multiple=group.Count()>1;
                foreach(var item in group.OrderBy(r=>r.Id,StringComparer.Ordinal))names[item.Id]=group.Key+(multiple?" #"+(++n):"");
            }
            roster=current;
            if(selected==null||!records.ContainsKey(selected))selected=current.Slots.OfType<string>().FirstOrDefault(records.ContainsKey)??rows.FirstOrDefault()?.Id;
        }
        private CompanionLoadout? Profile(string id)
        {
            if(profiles.TryGetValue(id,out var old))return old;
            var requested=dev.PreviewLoadout(Collection,id,Deployment);
            if(!requested.IsSuccess||requested.Value.Abilities==null||requested.Value.Growth==null)return null;
            return profiles[id]=requested.Value;
        }
        private ViewComponent WarehouseView(ViewContext ctx)
        {
            commands.Clear();fields.Clear();portraits.Clear();
            if(!Owns(ctx.Scope)){ResetWarehouse();return new ViewComponent("Hidden",ComponentKind.Hidden);}
            try
            {
                LoadWarehouse();
                if(inventory==null&&(chapter==2||chapter==0&&tab==2||chapter==1&&lesson==2))
                {
                    var store=gear.GetInventory(Collection);
                    if(!store.IsSuccess||!store.Value.Owner.Equals(player)||!store.Value.Revision.Equals(roster!.Revision))
                    {
                        reception=null;playing=false;Navigate(0);
                        message=store.IsSuccess?"个人收藏已变化，请重试。":"装备资料暂不可用。"+store.Error.Message;
                    }
                    else inventory=store.Value;
                }
                if(reception!=null)return WishPresentation();
                panel=new PanelSheet(WarehouseBundle,WarehouseDir+"SpiritWarehouse.prefab",Palette);
                Button("Title/Close","Close","关闭",ResetWarehouse);
                panel.Image("Title/Icon","Bag");
                for(int i=0;i<4;i++)
                {
                    int area=i;string key="Title/Section"+area;
                    panel.Image(key+"/Icon","Mark"+i);Command(key,chapter==i);
                    Button(key,"Section"+i,new[]{"精灵收藏","个体培养","圣遗物","默认编队"}[i],()=>Navigate(area));
                }
                panel.Visible("Collection",chapter!=2);panel.Visible("Inventory",chapter==2);
                if(chapter!=2)CollectionGrid();
                bool member=chapter!=2&&shown.Length>0&&selected!=null;
                var current=member?Profile(selected!):null;
                bool valid=current!=null;
                panel.Visible("Empty",chapter!=2&&!valid);panel.Visible("Stage",valid);panel.Visible("Separator",valid);
                panel.Visible("Pages",valid&&chapter==0);panel.Visible("Training",valid&&chapter==1);panel.Visible("Formation",valid&&chapter==3);
                panel.Text("Footer/Keys",(valid?"←  →　切换精灵　　 "+(chapter<2?"Q  E　切换分页　　 ":""):"")+"Esc　"+
                    (Details||dialog!=null||seat>=0||batch!=0?"返回":"关闭"));
                string hint=chapter switch{
                    1=>new[]{"能力随等级解锁，归元升星可获得本源点","调整的本源点数在保存后生效","归元将永久消耗材料精灵，穿戴的装备会返还"}[lesson],
                    2=>batch==1?"选择要分解的装备，再核对明细":batch==2?"每个部位可选一件装备，应用时将卸下未包含的部位":"圣遗物由本人收藏中的精灵共用",
                    3=>"默认编队只用于新冒险，已有冒险的携带队不变",
                    _=>"精灵收藏"};
                if(chapter==2)Vault();
                else if(current==null)
                {
                    panel.Image("Empty/Icon","Bag");
                    panel.Text("Empty/Title",member?"精灵资料暂不可用":records.Count==0?"精灵仓库还是空的":"没有找到精灵");
                    panel.Text("Empty/Hint",member?"请选择其他精灵，或检查原内容是否可用。":records.Count==0?"在冒险中捕获精灵后，可在这里查看和培养。":"修改搜索词或清空筛选条件。");
                }
                else
                {
                    DisplayMember(current);
                    if(chapter==0)
                    {
                        if(tab!=1&&!bases.ContainsKey(current.Individual))
                            bases[current.Individual]=Read(Changes.PreviewUnequipped(Collection,Deployment,current.Individual));
                        Detail(current);
                    }
                    else if(chapter==1)Training(current);
                    else Formation();
                }
                if(chapter!=0||!valid)panel.Text("Footer/Hint",message.Length==0?hint:message,message.Length==0?Muted:Gold);
                bool modal=dialog!=null;
                foreach(var region in new[]{"Title","Collection","Inventory","Stage","Pages","Formation","Training"})panel.Group(region,!modal);
                panel.Visible("Sheet",modal);
                if(modal)
                {
                    commands.Clear();fields.Clear();
                    dialog!();
                    commands["Close"]=ResetWarehouse;
                }
                Short("Back",modal?"返回":"关闭",HouseBack);
                return ViewComponent.PanelWindow(panel,portraits,ResetWarehouse);
            }
            catch(InvalidOperationException e)
            {
                InvalidateWarehouse();commands.Clear();fields.Clear();portraits.Clear();
                panel=new PanelSheet(WarehouseBundle,WarehouseDir+"SpiritWarehouse.prefab",Palette);
                foreach(var part in new[]{"Collection","Inventory","Stage","Pages","Training","Formation","Sheet","Separator"})panel.Visible(part,false);
                panel.Visible("Empty",true);panel.Image("Empty/Icon","Bag");panel.Image("Title/Icon","Bag");
                panel.Text("Empty/Title","精灵仓库暂不可用");panel.Text("Empty/Hint",e.Message);
                Button("Title/Close","Close","关闭",ResetWarehouse);Short("Back","关闭",ResetWarehouse);
                panel.Text("Footer/Hint","请检查收藏来源后重新打开。");
                return ViewComponent.PanelWindow(panel,portraits,ResetWarehouse);
            }
        }
    }
}
