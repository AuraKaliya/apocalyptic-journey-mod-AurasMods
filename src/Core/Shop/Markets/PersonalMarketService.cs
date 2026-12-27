using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.State.Transactions;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Shop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Witch;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService : IDisposable
{
    private sealed class Declaration
    {
        internal PersonalMarket Spec=null!;
        internal long Revision;
        internal readonly HashSet<SessionAccess> Owners=new HashSet<SessionAccess>();
    }
    internal sealed class Visit
    {
        internal ScopeRef Scope;
        internal MapManager Map=null!;
        internal NormalMapManager Manager=null!;
        internal string Key="",Node="",Player="",Room="";
        internal long Membership;
        internal int Level;
        internal string Save="",Lease=Guid.NewGuid().ToString("N");
        internal bool Left,HiddenOffline;
        internal bool Dismissed=>Left||HiddenOffline;
        // The curtain belongs to this map entry, independently of changes to the room roster.
        private readonly object entry=new();
        internal bool CurtainFinished {get;private set;}
        internal bool EntryReady;
        internal bool FinishCurtain(Visit origin)
        {
            if(CurtainFinished||!ReferenceEquals(entry,origin.entry))return false;
            CurtainFinished=true;
            return true;
        }
        internal string Ticket(string save)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{save,Key,Node,Level}));
        internal Visit Rebind(long generation)
        {
            var copy=(Visit)MemberwiseClone();copy.Membership=generation;copy.Lease=Guid.NewGuid().ToString("N");
            // Hiding a disconnected panel never submitted ReadyToChangeMap.
            copy.HiddenOffline=false;
            return copy;
        }
    }
    private sealed class Offer
    {
        public string Room="",Visit="",Player="",Save="";
        public long Membership;
        public MarketCatalog Catalog=null!;
        public MarketShelf Shelf=null!;
    }
    private readonly Dictionary<string,Declaration> markets=new Dictionary<string,Declaration>(StringComparer.Ordinal);
    private readonly Dictionary<string,PersonalMarket> placed=new Dictionary<string,PersonalMarket>(StringComparer.Ordinal);
    private readonly ScopeCatalog scopes;
    private readonly NetworkActionService network;
    private readonly SessionAccess host;
    private readonly IViewApi views;
    private readonly IChoiceApi choices;
    private readonly Func<string> saveIdentity;
    private readonly Func<DataType,string,string> marketSource;
    private readonly Action<string> log;
    private readonly IDisposable projection;
    private const string ShelfChannel="Shop.PersonalMarket.v1";
    private NativeMarketRoute? route;
    private ViewRegistration? panel;
    private Visit? local,authority;
    private Offer? replica;
    private long revision;
    private string detail="",receiptIntent="";
    internal PersonalMarketService(ScopeCatalog scopes,NetworkActionService network,SessionAccess host,IViewApi views,IChoiceApi choices,Func<string> saveIdentity,Func<DataType,string,string> marketSource,OperationCoordinator operations,Action<string> log,string dataRoot)
    {
        this.scopes=scopes;this.network=network;this.host=host;this.views=views;this.choices=choices;this.saveIdentity=saveIdentity;this.marketSource=marketSource;this.log=log;
        projection=network.RegisterMemberProjection(ShelfChannel,Project,Receive);
        AttachTrades(operations);AttachSales(dataRoot,operations);
        scopes.Released+=Release;network.MembershipChanged+=Membership;network.Ticked+=PrepareArrivals;
    }
    internal void AttachNative()
    {
        route=new NativeMarketRoute(this);
        var registered=views.RegisterView(new ViewDefinition("PersonalMarket","1",ScopeKind.Adventure,
            new MountSpec(ViewSurface.Overlay,ViewRect.Fill),capturesInput:true),Render,Click);
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        panel=registered.Value;
    }
    internal bool MarketRow(string id)=>markets.Values.Any(r=>r.Spec.MapRow==id) || placed.Values.Any(r=>r.MapRow==id);
    private void Membership(NetworkMembership room)
    {
        Visit? Rebind(Visit? visit)
        {
            if(visit==null || !room.Connected || visit.Room!=room.RoomId || visit.Player!=room.LocalMember ||
                !SameNode(visit))return null;
            return visit.Rebind(room.Generation);
        }
        var original=pendingReceipt;
        StopWatching();
        displayed.Clear();saleButtons.Clear();replica=null;settledSale=null;detail="";
        arrival.Reset();
        if(!room.Connected)
        {
            // Keep the visit identity only. No stale remote inventory or command survives.
            if(!SameScene(local))local=null;
            if(!SameScene(authority))authority=null;
        }
        else
        {
            authority=Rebind(authority);local=Rebind(local);
            if(local==null)receiptIntent="";
            else
            {
                if(original!=null&&CurrentReceipt(original,receiptIntent))pendingReceipt=original;
                CloseEntryMap();
            }
            // The membership directory is sent before this callback rebinds the host visit.
            if(authority!=null)network.ProjectionChanged(ShelfChannel);
        }
        Changed();
    }
    private TimeSpan nextArrivals;
    private void PrepareArrivals()
    {
        if(!NetworkServer.active || authority==null || RuntimeClock.Elapsed<nextArrivals || !Current(authority))return;
        nextArrivals=RuntimeClock.AfterSeconds(1);
        try
        {
            var save=GameSaveManager.GetNowSave();if(save?.roleTable==null)return;
            var catalog=Catalog(save,authority.Key);
            bool changed=false;
            foreach(var pair in save.roleTable)
            {
                if(pair.Key!=pair.Value?.Id)continue;
                var key=new MarketShelf{Key=catalog.Key,Player=pair.Key}.Storage;
                if(save.GameVars.ContainsKey(key))continue;
                Shelf(catalog,WalletNative.HostRole(pair.Key)??pair.Value,save,true);
                changed=true;
            }
            if(changed){network.ProjectionsChanged();Changed();}
        }
        catch(Exception error){Log(error);}
    }
    private void Changed(){if(panel!=null)views.Refresh(panel);}
    private void Release(ScopeRef scope)
    {
        if(local?.Scope.Equals(scope)==true){StopWatching();local=null;replica=null;detail="";Changed();}
        if(authority?.Scope.Equals(scope)==true){authority=null;network.ProjectionsChanged();}
        if(scope.Kind==ScopeKind.Adventure)placed.Clear();
    }
    internal IPersonalMarketApi Bind(SessionAccess owner)=>new Bound(this,owner);
    private static bool ValidId(string id)=>!string.IsNullOrWhiteSpace(id) && id.Length<=180 && !id.Any(char.IsControl);
    private Result<Revision> Store(SessionAccess owner,PersonalMarket spec,Revision? expected)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(spec==null || !ValidId(spec.Id) || !ValidId(spec.MapRow) || !ValidId(spec.Destination) ||
            spec.CardPacks.Any(id=>!ValidId(id)) || spec.RelicRarities.Any(n=>n<0) || spec.Slots<1 || spec.Slots>24 ||
            spec.CardPrice<0 || spec.RelicPrice<0 || spec.RefreshPrice<0||spec.Buyback is { } buy&&(buy.CardGold<0||buy.RelicGold<0))
            return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"商店原节点、来源或报价无效。");
        string key=owner.Provider.Value+"/"+spec.Id;
        if(markets.Any(p=>p.Key!=key && (p.Value.Spec.Destination==spec.Destination || p.Value.Spec.MapRow==spec.MapRow)))
            return Result<Revision>.Failure(CoreErrorCode.Conflict,"原建筑已登记为其他商店。");
        if(markets.TryGetValue(key,out var existing))
        {
            if(expected.HasValue && expected.Value.Value!=existing.Revision)return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"商店声明已改版。");
            if(JsonConvert.SerializeObject(existing.Spec)!=JsonConvert.SerializeObject(spec))
            {
                if(!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"同一商店已登记另一项声明。");
                existing.Spec=spec;existing.Revision=++revision;
            }
        }
        else
        {
            if(expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.SourceUnavailable,"原商店声明已撤回。");
            existing=new Declaration{Spec=spec,Revision=++revision};markets.Add(key,existing);
        }
        if(existing.Owners.Add(owner))owner.OnClose(()=>{
            if(markets.TryGetValue(key,out var live) && ReferenceEquals(live,existing) && live.Owners.Remove(owner) && live.Owners.Count==0)markets.Remove(key);
        });
        return Result<Revision>.Success(new Revision(existing.Revision));
    }
    private sealed class Bound : IPersonalMarketApi
    {
        private readonly PersonalMarketService service;private readonly SessionAccess owner;
        internal Bound(PersonalMarketService service,SessionAccess owner){this.service=service;this.owner=owner;}
        public Result<Revision> Register(PersonalMarket spec)=>service.Store(owner,spec,null);
        public Result<Revision> Update(PersonalMarket spec,Revision expected)=>service.Store(owner,spec,expected);
        public Result<Unit> Withdraw(string id,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            string key=owner.Provider.Value+"/"+id;
            if(!service.markets.TryGetValue(key,out var entry))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"原商店声明已撤回。");
            if(entry.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原商店声明已改版。");
            service.markets.Remove(key);return Result<Unit>.Success(Unit.Value);
        }
    }
    private static bool Ordinary(MapManager map)=>map!=null && map.ModeMapManager is NormalMapManager &&
        (!NetworkServer.active || GameSaveManager.GetNowSave() is SaveInfo save && save.modeType=="Normal" && NativeModes.Attr(save)==null);
    private ScopeRef Adventure=>scopes.OfKind(ScopeKind.Adventure).LastOrDefault();
    internal IEnumerable<KeyValuePair<string,PersonalMarket>> Candidates(NormalMapManager manager)
    {
        var map=MapManager.Instance;
        if(!NetworkServer.active || !Ordinary(map) || !ReferenceEquals(manager,map.ModeMapManager) || map.Level<0 || map.Level>=6 || Adventure.Kind!=ScopeKind.Adventure)
            return Array.Empty<KeyValuePair<string,PersonalMarket>>();
        return markets.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new KeyValuePair<string,PersonalMarket>(p.Key,p.Value.Spec)).ToArray();
    }
    internal void EnsureCatalog(string key,PersonalMarket rules)
    {
        var save=GameSaveManager.GetNowSave();
        if(save?.GameVars==null)throw new InvalidDataException("原冒险存档尚未就绪。");
        NativeWriteReceipt.Check(save);
        string field="Aura.Market.Catalog/1/"+key;
        placed[key]=rules;
        if(save.GameVars.ContainsKey(field))return;
        var catalog=MarketCatalog.Freeze(rules,key,save,WalletNative.SaveId(save));
        Write(save,field,JsonConvert.SerializeObject(catalog));
    }
    private static void Write(SaveInfo save,string field,string value)
    {
        NativeWriteReceipt.Commit(save,()=>{},()=>{},(field,value));
    }
    private MarketCatalog Catalog(SaveInfo save,string key)
    {
        NativeWriteReceipt.Check(save);
        string field="Aura.Market.Catalog/1/"+key;
        save.GameVars.TryGetValue(field,out var raw);
        var c=raw==null?null:JsonConvert.DeserializeObject<MarketCatalog>(raw);
        if(c==null || c.Schema!=1 || c.Key!=key || c.Save!=WalletNative.SaveId(save) || c.Slots<1 || c.Slots>24 ||
            c.Cards==null || c.Relics==null || c.Seed.Length==0)throw new InvalidDataException("原冒险的商店目录无法核对。");
        return c;
    }
    private MarketShelf Shelf(MarketCatalog catalog,RoleTable role,SaveInfo save,bool create=false)
    {
        var probe=new MarketShelf{Key=catalog.Key,Player=role.Id};
        if(!save.GameVars.TryGetValue(probe.Storage,out var raw))
        {
            if(!create)throw new InvalidDataException("等待房主准备本人货架。");
            var first=MarketShelf.First(catalog,role);Write(save,first.Storage,JsonConvert.SerializeObject(first));return first;
        }
        var shelf=JsonConvert.DeserializeObject<MarketShelf>(raw);
        if(shelf==null || shelf.Schema!=1 || shelf.Player!=role.Id || shelf.Save!=catalog.Save || shelf.Key!=catalog.Key ||
            shelf.Cards?.Length!=catalog.Slots || shelf.Relics?.Length!=catalog.Slots || shelf.Sold?.Length!=catalog.Slots ||
            shelf.Refreshes<0 || shelf.Revision<1)throw new InvalidDataException("原玩家的货架无法核对。");
        return shelf;
    }
    private Visit? NewVisit(NormalMapManager manager,string type,string node)
    {
        var map=MapManager.Instance;var scope=Adventure;
        if(!Ordinary(map) || !ReferenceEquals(manager,map.ModeMapManager) || scope.Kind!=ScopeKind.Adventure || type!="build")return null;
        var match=placed.FirstOrDefault(p=>p.Value.Destination==node);
        if(match.Key==null)
        {
            var original=markets.FirstOrDefault(p=>p.Value.Spec.Destination==node);
            if(original.Key==null)return null;
            match=new KeyValuePair<string,PersonalMarket>(original.Key,original.Value.Spec);
            placed[match.Key]=match.Value;
        }
        var room=network.CurrentMembership;
        return new Visit{Scope=scope,Key=match.Key,Node=node,Manager=manager,Map=map,Player=host.LocalPlayer.Id,
            Room=room.RoomId,Membership=room.Generation,Level=map.Level,Save=saveIdentity()};
    }
    private bool SameScene(Visit? visit)=>visit!=null&&scopes.IsLive(visit.Scope)&&visit.Map!=null&&
        ReferenceEquals(MapManager.Instance,visit.Map)&&ReferenceEquals(visit.Map.ModeMapManager,visit.Manager)&&
        (visit.Map.Level==visit.Level||visit.Map.Level==visit.Level+1);
    private bool Interrupted=>!network.CurrentMembership.Connected&&SameScene(local);
    private bool SameNode(Visit visit)=>SameScene(visit)&&host.HasLocalPlayer&&host.LocalPlayer.Id==visit.Player&&
        Ordinary(visit.Map)&&(visit.Save.Length==0||visit.Save==saveIdentity());
    // A sale or purchase can finish after leaving its node. Its projected order
    // still belongs to exactly one active room generation and adventure.
    private bool CurrentOrderView(string roomId,long generation,string adventureKey)
    {
        var room=network.CurrentMembership;
        return room.Connected && room.RoomId==roomId && room.Generation==generation &&
            !string.IsNullOrEmpty(adventureKey) && adventureKey==saveIdentity();
    }

    private static bool CurrentCustomer(Visit visit,string profile)=>
        RoleTable.Instance?.Id==visit.Player && !string.IsNullOrEmpty(profile) && GameRuntimeData.Instance?.PlayerId==profile;

    private bool Current(Visit? visit)
    {
        var room=network.CurrentMembership;
        if(visit==null||!room.Connected||!SameNode(visit))return false;
        return visit.Room==room.RoomId && visit.Membership==room.Generation;
    }
    internal void HostRoute(MapManager map,string type,string node)
    {
        authority=null;
        if(NetworkServer.active && ReferenceEquals(map,MapManager.Instance) && map.ModeMapManager is NormalMapManager manager)
        {
            var v=NewVisit(manager,type,node);
            var row=manager.MapTree?.currentNode?.data;
            if(v!=null && row!=null && MarketCatalog.Read(row,"Id")==placed[v.Key].MapRow && MarketCatalog.Read(row,"NodeId")==node)
            {
                authority=v;EnsureCatalog(v.Key,placed[v.Key]);
                nextArrivals=TimeSpan.MinValue;PrepareArrivals();
            }
        }
        network.ProjectionsChanged();
    }
    internal bool OpenLocal(NormalMapManager manager,string type,string node,Action<Action> curtain)
    {
        var next=NewVisit(manager,type,node);
        if(next==null){StopWatching();local=null;replica=null;Changed();return false;}
        if(Current(local) && local!.Key==next.Key && local.Level==next.Level && local.Membership==next.Membership)return true;
        StopWatching();
        local=next;detail=selectedSale=receiptIntent="";stockPage=0;
        curtain(()=>{
            if(local==null||!local.FinishCurtain(next))return;
            CloseEntryMap();Changed();
        });
        return true;
    }
    private void CloseEntryMap()
    {
        if(local is not {CurtainFinished:true,EntryReady:false,Left:false} visit||!Current(visit))return;
        visit.EntryReady=true;
        try{visit.Map.CloseMapUI();}
        catch(Exception error){Log(error);} // Keep the shop's exit available even if map teardown failed.
    }
    private Offer? Own(Visit visit,string member)
    {
        var save=GameSaveManager.GetNowSave();
        if(!Current(authority) || authority!.Key!=visit.Key || save?.roleTable==null || !save.roleTable.ContainsKey(member))return null;
        var role=WalletNative.HostRole(member);
        if(role==null)return null;
        var catalog=Catalog(save,visit.Key);
        return new Offer{Catalog=catalog,Shelf=Shelf(catalog,role,save),Visit=visit.Ticket(visit.Save),Save=visit.Save,Room=visit.Room,Membership=visit.Membership,Player=member};
    }
    private IReadOnlyDictionary<string,string> Project(ScopeRef scope,string member)
    {
        var data=new Dictionary<string,string>();
        if(!NetworkServer.active || authority==null || !authority.Scope.Equals(scope))return data;
        try{var offer=Own(authority,member);if(offer!=null)data["own"]=JsonConvert.SerializeObject(offer);}
        catch(Exception error){Diag.For(log, "market.offer-pending")?.Write(("player", member), ("reason", error.GetBaseException()));}
        return data;
    }
    private void Receive(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(NetworkServer.active || scope.Kind!=ScopeKind.Adventure || !scopes.IsLive(scope) || !delta.TryGetValue("own",out var json))return;
        var room=network.CurrentMembership;Offer? next=json==null?null:JsonConvert.DeserializeObject<Offer>(json);
        if(next!=null && (next.Room!=room.RoomId || next.Membership!=room.Generation || next.Player!=host.LocalPlayer.Id ||
            next.Shelf.Player!=next.Player || next.Shelf.Save!=next.Catalog.Save || next.Catalog.Key!=next.Shelf.Key))return;
        replica=next;Changed();
    }
    private Offer? Visible(Visit visit)=>NetworkServer.active?Own(visit,host.LocalPlayer.Id):
        replica!=null && saveIdentity().Length!=0 && replica.Save==saveIdentity() && replica.Visit==visit.Ticket(replica.Save) &&
        replica.Catalog.Key==visit.Key && replica.Room==visit.Room && replica.Membership==visit.Membership?replica:null;
    private ViewComponent Render(ViewContext context)
    {
        if(local!=null&&!local.Dismissed&&local.Scope.Equals(context.Scope)&&Interrupted)
            return new MarketPage{MarketKey=local.Key,Status="连接中断，重新连接后继续核对原单。",Busy=true}.Publish();
        if(local==null || !local.EntryReady || !local.Scope.Equals(context.Scope) || !Current(local) || local.Dismissed)
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        displayed.Clear();saleButtons.Clear();
        WatchInventory();
        var page=new MarketPage{Visit=local.Lease,MarketKey=local.Key};
        try
        {
            var offer=watched==null?null:Visible(local);
            if(offer==null)page.Status="正在同步货架…";
            else
            {
                page.Title=Title(DataType.Map,offer.Catalog.Map);
                page.Payment.Name="真理";page.Payment.Amount=GameRuntimeData.Instance.Truth;
                page.Payment.Icon="Icon/UI_Icons/Native/Icon/真理之晶";page.Payment.Alternative="Icon/成就/真理之晶";
                page.Proceeds.Name="金币";page.Proceeds.Amount=RoleTable.Instance.Money;
                var pay=CurrentPayment(local.Player);
                if(pay?.Order.Intent==receiptIntent)pendingReceipt=null;
                page.Busy=pay!=null&&pay.Order.State!="Observed"&&pay.Order.State!="Cancelled";
                ShowSales(local,offer,page);
                ShowTrades(local,offer,pay,page);
                if(detail.Length!=0)
                {
                    if(page.Busy||page.Status.Length==0)page.Status=detail;
                    else detail="";
                }
                if(selectedSale!=""&&page.Confirm==null&&!page.Busy)
                {page.Status="物品或报价已变化，请重新选择。";page.ClearPin=true;}
            }
        }
        catch(Exception error)
        {
            Log(error);displayed.Clear();saleButtons.Clear();
            page=new MarketPage{MarketKey=local.Key,Status="货架暂时不可用，请稍后再试。"};
        }
        if(page.Confirm==null)selectedSale="";
        return page.Publish();
    }
    private static string Title(DataType type,string id)
    {
        if(string.IsNullOrEmpty(id))return "空";
        var row=GameConfigManager.Instance.AllowedRow(type,id);
        if(row==null)return "暂不可用";
        var title=row.Localize("Name");return string.IsNullOrEmpty(title)?"未命名":title;
    }
    private MarketPage.Lot Lot(DataType type,string id,DataConfig? item=null)
    {
        var lot=new MarketPage.Lot{Name="空位"};
        if(id.Length==0)return lot;
        var manager=GameConfigManager.Instance;
        var row=item?.data??manager.AllowedRow(type,id);
        if(row==null||!HostContentAccess.Allows(manager.Dlc,id,row as IReadOnlyDictionary<string,string>)){lot.Name="已下架";return lot;}
        lot.Name=row.Localize(item?.FaceKey("Name")??"Name")??"未命名";
        lot.Icon=MarketCatalog.Read(row,item?.FaceKey("Icon")??"Icon");
        lot.Rarity=MarketCatalog.Read(row,"Rarity");lot.Cost=MarketCatalog.Read(row,"Expend");
        if(type==DataType.Card&&item?.Vars!=null)lot.Cost=HeldCost(lot.Cost,item.Vars);
        lot.Type=type==DataType.Card?row.Localize("Type")??"卡牌":"遗物";
        if(type==DataType.Card){lot.Card=id;lot.Back=item?.FaceKey("Icon")=="BackIcon";}
        // ICard.SetCardMsg executes InitScript. A price preview must never run a purchased card.
        string localized=row.Localize(item?.FaceKey("Description")??"Description");
        if(!string.IsNullOrEmpty(localized))
        {
            try
            {
                IDataConfig? data=item;
                if(data==null&&manager.DataConfigCache.TryGetValue(id,out var cached)&&cached?.data!=null&&cached.Type==type&&
                    !cached.isCompiling&&cached.data.Count==row.Count&&row.All(field=>
                        cached.data.TryGetValue(field.Key,out var value)&&value==field.Value))data=cached;
                lot.Description=data!=null&&row.ContainsKey("Description")?data.Description():localized.Description();
                if(type==DataType.Card)
                {
                    var tags=(data?.Vars?.GetValueOrDefault("Tag",MarketCatalog.Read(row,"Tag"))??MarketCatalog.Read(row,"Tag"))
                        .Split(new[]{',',';','|'},StringSplitOptions.RemoveEmptyEntries);
                    lot.Curse=tags.Contains("Curse")||MarketCatalog.Read(row,"Type")=="诅咒";
                    lot.Tags=string.Join(" ",tags.Select(t=>t.Trim().Localize("Glossary")));
                    string brief=lot.Back?"":MarketCatalog.Read(row,Globals.Language=="zh-CN"?"Summary":"Summary_"+Globals.Language);
                    lot.Summary=brief!=""?brief.Replace("<br>","\n"):data!=null?
                        data.Description(item?.FaceKey("Description")??"Description",appendTags:false):lot.Description;
                    if(MarketCatalog.Read(row,"BackIcon")!=""&&MarketCatalog.Read(row,"BackName")!="")
                    {
                        string prefix=lot.Back?"":"Back";
                        string body=data!=null?data.Description(prefix+"Description",appendTags:false):
                            (row.Localize(prefix+"Description")??"").Description();
                        lot.Other=new MarketPage.Lot{Card=id,Type=lot.Type,Cost=lot.Cost,Rarity=lot.Rarity,Curse=lot.Curse,
                            Tags=lot.Tags,Name=row.Localize(prefix+"Name")??lot.Name,Back=!lot.Back,
                            Icon=MarketCatalog.Read(row,prefix+"Icon"),Summary=body,Description=body};
                    }
                    lot.Keywords=ExplainTerms(lot.Description,tags);
                    if(lot.Other!=null)lot.Other.Keywords=ExplainTerms(lot.Other.Description,tags);
                }
            }
            catch(Exception error){Log(error);lot.Description="暂时无法查看效果。";}
        }
        return lot;
    }
    private Result<Unit> Click(ViewContext context,ViewAction action)
    {
        if(action.Key=="Close"&&local!=null&&local.Scope.Equals(context.Scope)&&Interrupted&&!choices.HasPendingInput)
        {
            local.HiddenOffline=true;Changed();return Result<Unit>.Success(Unit.Value);
        }
        if(local==null || !Current(local) || !local.Scope.Equals(context.Scope) || local.Dismissed || choices.HasPendingInput)
            return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"原玩家商店已经关闭。");
        if(action.Key=="Close")
        {
            if(selectedSale.Length>0){selectedSale="";Changed();return Result<Unit>.Success(Unit.Value);}
            StopWatching();
            local.Left=true;local.Map.TryChange();Changed();return Result<Unit>.Success(Unit.Value);
        }
        if(selectedSale.Length>0&&!action.Key.StartsWith("SaleYes",StringComparison.Ordinal))
            return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先确认或取消当前交易。");
        if(action.Key=="PrevStock"||action.Key=="NextStock")
        {
            stockPage=Math.Max(0,stockPage+(action.Key=="NextStock"?1:-1));Changed();
            return Result<Unit>.Success(Unit.Value);
        }
        return action.Key.StartsWith("Sale",StringComparison.Ordinal)?ClickSale(local,action.Key):ClickTrade(local,action.Key);
    }
    internal bool Waiting=>local is {Dismissed:false} visit&&Current(visit);
    internal void Log(Exception error)=>Diag.For(log, "market.native-pending")?.Write(("reason", error.GetBaseException()));
    public void Dispose()
    {
        StopWatching();CloseSales();CloseTrades();scopes.Released-=Release;network.MembershipChanged-=Membership;network.Ticked-=PrepareArrivals;projection.Dispose();route?.Dispose();route=null;markets.Clear();local=authority=null;replica=null;
    }
}
