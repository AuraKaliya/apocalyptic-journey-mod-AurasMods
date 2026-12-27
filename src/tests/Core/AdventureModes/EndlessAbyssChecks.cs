using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Registration;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace Aura.Adventure.Tests;

internal static class EndlessAbyssChecks
{
    private static void Check(bool value,string reason){if(!value)throw new InvalidDataException(reason);}
    private static void MountPanel(ViewComponent model,bool map,bool allowed=true)
    {
        var scopes=new ScopeCatalog("abyss-ui",1,Console.WriteLine);
        var owner=new SessionAccess(scopes,"Terrias","EndlessAbyss",Console.WriteLine);
        var scope=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"abyss");
        var host=new ViewHost(scopes,Console.WriteLine);
        try
        {
            var spec=ExpeditionChoicePanel.PanelDefinition("EndlessAbyss",map);
            var registration=host.Bind(owner).RegisterView(spec,_=>model,(_,_)=>AdventureModeService.Ok());
            Check(registration.IsSuccess,"Cannot register the map or its decision window");
            var view=host.Visible(spec.Mount.Surface).Single();
            var mounted=host.Mount(view,scope);
            if(!allowed)
            {
                Check(!mounted.IsSuccess&&mounted.Error.Code==CoreErrorCode.InvalidInput,"An overlay without a close action was accepted");
                return;
            }
            Check(mounted.IsSuccess,mounted.IsSuccess?"":spec.Id+" "+mounted.Error.Message);
            host.Unmount(mounted.Value,true);
            var reopened=host.Mount(view,scope);
            Check(reopened.IsSuccess&&!host.IsCurrent(mounted.Value)&&host.IsCurrent(reopened.Value),
                "A temporary map cover must not lose the panel or keep stale input");
        }
        finally{owner.Close();host.Close();}
    }
    private static void WindowTransitions()
    {
        var window=new ExpeditionWindow();
        window.Present(ExpeditionPage.Opening,null);
        window.Present(ExpeditionPage.Shock,"first");
        Check(window.Expanded,"The opening shock must open");
        foreach(var gap in new[]{ExpeditionPage.Opening,ExpeditionPage.Map,ExpeditionPage.Waiting})
        {
            window.Present(gap,null);window.Present(ExpeditionPage.Shock,"first");
            Check(window.Expanded,"A transient "+gap+" consumed the first shock");
        }
        window.Collapse("first");
        foreach(var gap in new[]{ExpeditionPage.Waiting,ExpeditionPage.Map,ExpeditionPage.Opening})
        {
            window.Present(gap,null);window.Present(ExpeditionPage.Shock,"first");
            Check(!window.Expanded,"A refresh reopened a deliberately collapsed decision after "+gap);
        }
        window.Resume();window.Present(ExpeditionPage.Shock,"first");
        Check(window.Expanded&&!window.Departing,"The evacuation gate must resume a pending decision without departing");
        window.Collapse("first");window.Present(ExpeditionPage.Milestone,"second");
        Check(window.Expanded,"A previous collapse suppressed a new milestone");
        window.Present(ExpeditionPage.Map,null);
        Check(!window.Expanded,"Completed decisions must release the map");
        int exits=0;
        window.BeginDeparture(()=>exits++);
        window.Present(ExpeditionPage.Departure,null);
        Check(window.Departing&&window.Expanded,"A refresh discarded the active confirmation");
        window.Present(ExpeditionPage.Milestone,"late");
        Check(window.Expanded&&!window.Departing&&window.Collapse("late")==null,
            "A new milestone retained a stale evacuation callback");
        window.BeginDeparture(()=>exits++);
        window.Collapse("")?.Invoke();window.Collapse("")?.Invoke();
        Check(exits==1,"A confirmation was applied twice");
        window.Collapse("first");
        window.Reset();window.Present(ExpeditionPage.Shock,"first");
        Check(window.Expanded,"A new run inherited another run's choice");
    }
    private static void Decisions(ExpeditionChoices policy)
    {
        string[] members={"host","guest","third"};
        Check(NativeModes.IsReduction(members,new[]{"host","third"})&&NativeModes.IsReduction(members,Array.Empty<string>())&&
            !NativeModes.IsReduction(members,new[]{"fourth"})&&!NativeModes.IsReduction(members,new[]{"guest","host"})&&
            !NativeModes.IsReduction(members,new[]{"host","host"}),"Personal offers can only lose eligibility");
        var f=new ExpeditionFloor{Save="s",Mode="m",Run="r",Floor=2};
        var book=ExpeditionChoiceBook.Empty(f);
        string Stage()=>ExpeditionProgress.Read(book,f,members,true,7,2).Stage;
        var shock=ExpeditionDecision.Create(f,"floor","",policy.Hazards,2,0,new string('s',64),-1);
        book.Rows.Add(shock.Id,shock);
        Check(ExpeditionProgress.Read(book,f,members,false,7,2).Stage=="opening"&&Stage()=="shock","Opening precedes floor shock");
        shock.Offers=new[]{"sacrifice","crack-cards","evolution"};
        string Change(string action,int i)=>shock.Change(action,i,"",members,_=>true);
        Check(Change("pick",1)==""&&Change("pick",0)==""&&Change("confirm",0)==""&&
            shock.Picks.SequenceEqual(shock.Offers.Take(2)),"Click order must not influence costs or draws");
        Check(shock.TeamPenalty(members,(m,o)=>o.Id=="sacrifice"&&m!="host"?1:0)==1&&
            shock.TeamPenalty(members,(m,o)=>o.Id=="sacrifice"&&m!="host"||o.Id=="crack-cards"&&m=="host"?1:0)==2,
            "Count each missing cost once per team");
        shock.TeamMissing=2;shock.Proofs["host"]="h";
        Check(!shock.CanComplete(members)&&Stage()=="shock","Unpaid participant must hold travel");
        foreach(var id in members)shock.Proofs[id]="done";
        shock.SharedApplied=true;
        Check(Stage()=="milestone","No travel before creating personal offers");
        var options=members.Select(id=>ExpeditionDecision.Create(f,"milestone",id,policy.Milestones,1,0,new string('s',64),-1)).ToArray();
        foreach(var row in options)book.Rows.Add(row.Id,row);
        var guest=options[1];
        guest.AwaitingPackOffer=true;
        Check(!guest.CanSkip(_=>false)&&!guest.VisibleTo("host"),"Unavailable data is not an empty pool");
        guest.AwaitingPackOffer=false;
        var original=guest.Offers.ToArray();
        Check(guest.Change("refresh",0,"",members,_=>false)!=""&&!guest.Refreshed[0]&&guest.Offers.SequenceEqual(original),"Failed refresh cost");
        Check(!guest.CanSkip(id=>!original.Contains(id))&&guest.Change("refresh",1,"",members,_=>true)==""&&guest.Refreshed[1]&&
            guest.Offers[1]!=original[1]&&guest.Offers.Distinct().Count()==3,"Replacement must be distinct, not skippable");
        Check(guest.Change("skip",0,"",members,_=>false)==""&&guest.SharedApplied&&guest.Skipped,"Exhausted personal reward exit");
        options[0].SharedApplied=true;
        Check(Stage()=="milestone"&&ExpeditionProgress.Read(book,f,members,true,7,2).Ready==2,"An unaccepted personal row holds the party");
        options[2].SharedApplied=true;
        Check(Stage()=="map"&&ExpeditionChoiceBook.Read(book.Encode(),f).Rows[guest.Id].Skipped,"Map and departure may resume after all receipts");
        f.Floor=8;
        var prior=ExpeditionDecision.Create(new ExpeditionFloor{Save="s",Mode="m",Run="r",Floor=7},"victory","",policy.Hazards,2,1,new string('s',64),5);
        book.Rows.Add(prior.Id,prior);
        Check(Stage()=="shock","Previous boss before next milestone");
        prior.SharedApplied=true;
        Check(Stage()=="milestone","No new arrival shock in the endless phase");
        var live=ExpeditionDecision.Create(f,"milestone","guest",policy.Milestones,1,0,new string('s',64),-1);
        live.Refreshed[2]=true;
        var offers=live.Offers.ToArray();
        Check(live.Change("pick",1,"",members,_=>true)==""&&live.Change("confirm",0,"physical",members,_=>true)==""&&live.CanReselect,"Preapproval");
        live.ReturnUnapproved();
        Check(!live.Accepted&&live.Reselect&&live.Target==""&&live.Refreshed[2]&&live.Offers.SequenceEqual(offers),"Loss of eligibility must preserve all offers and refresh counts");
        live.Change("pick",1,"",members,_=>true);live.Change("confirm",0,"physical",members,_=>true);
        live.OriginalRoles["guest"]="frozen";
        Check(!live.CanReselect,"Never reroll an approved physical grant");
        book.Rows.Add(live.Id,live);
        var copy=book.ForEdit();
        copy.Rows[live.Id].Picks.Clear();
        Check(live.Picks.Count==1&&copy.Rows[prior.Id].Change("pick",0,"",members,_=>true)!=""&&prior.Picks.Count==0,
            "Trial edits must isolate pending choices and reject changes to completed rows");
        var status=new ExpeditionProgress{Run=f.Run,Rows=new[]{live},Stage="milestone"};
        live.Pool[0].Relics=Enumerable.Range(0,1500).Select(i=>"test.relic."+i).ToArray();
        var fields=new Dictionary<string,string>();
        ExpeditionProjection.Write(status,fields);
        var parts=fields.ToDictionary(p=>p.Key,p=>(string?)p.Value);
        string header=fields[ExpeditionProjection.Header];
        Check(fields.Count>2&&fields.Values.All(x=>System.Text.Encoding.UTF8.GetByteCount(x)<=16384)&&
            ExpeditionProjection.Read(header,parts)?.Rows.Single().Pool[0].Relics?.Length==1500,"Overflowed or truncated a member projection");
        parts.Remove(parts.Keys.First(k=>k!=ExpeditionProjection.Header));
        Check(ExpeditionProjection.Read(header,parts)==null,"Accepted partial projection");
    }
    private static void Physical()
    {
        DataConfig Card(string id,string tag="")
        {
            var card=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
            card.data=new Dictionary<string,string>{{"Id","healcard_1"}};
            card.Vars=new Dictionary<string,string>{{"InstanceID",id},{"Tag",tag}};
            return card;
        }
        var role=(RoleTable)FormatterServices.GetUninitializedObject(typeof(RoleTable));
        role.Id="guest";role.relicList=new ObservableCollection<DataConfig>();
        role.WithoutArmedRelicList=new ObservableCollection<DataConfig>();
        role.cardList=new ObservableCollection<DataConfig>{Card("main","Crack")};
        role.UnCardList=new ObservableCollection<DataConfig>{Card("reserve","Burnout")};
        var term=new ExpeditionTerm{Kind=ExpeditionEffect.MarkRandomCards,Count=2,Definition="Crack",MissingPressure=1};
        Check(ExpeditionGrant.PhysicalCards(role).Length==2&&ExpeditionGrant.MainCards(role).Single().InstanceID=="main"&&
            ExpeditionGrant.MissingFor(role,new[]{term})==1,"Reserve is owned but cannot pay for a crack");
        role.cardList.Add(Card("second"));
        Check(ExpeditionGrant.MissingFor(role,new[]{term})==0,"One main-deck candidate pays for a crack");
        var row=new ExpeditionDecision{Picks={"gain","mark"},Pool=new[]{
            new ExpeditionOffer{Id="gain",Terms=new[]{new ExpeditionTerm{Kind=ExpeditionEffect.GiveGold,Count=300}}},
            new ExpeditionOffer{Id="mark",Terms=new[]{term}}}};
        var before=ExpeditionGrant.InventoryKey(role);
        var plan=ExpeditionGrant.Plan(row,role,(_,_)=>"");
        Check(plan.Steps.Count==2&&plan.Steps[0].Instance=="second"&&plan.Steps[1].Kind==ExpeditionEffect.GiveGold,"Costs must precede gains and exclude reserve");
        role.cardList.RemoveAt(1);
        Check(ExpeditionGrant.InventoryKey(role)!=before&&ExpeditionGrant.Identified(role),"Stale or invalid role marker");
        role.UnCardList.Add(Card("main"));
        Check(!ExpeditionGrant.Identified(role),"A duplicate physical ID is unresolved, not a missing target");
    }
    internal static void Run(string repository,string runtime,string testRoot)
    {
        var assembly=Assembly.LoadFrom(runtime);
        Type TypeOf(string name)=>assembly.GetType("Terrias.Adventure."+name,true)!;
        var spec=(ModeSpec)TypeOf("EndlessAbyssModule").GetMethod("Definition",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,null)!;
        var raw=RegistrationData.Freeze(new AdventureModePoints.Declaration("Abyss",spec));
        var mode=((AdventureModePoints.Declaration)RegistrationData.Thaw(raw,typeof(AdventureModePoints.Declaration))!).Spec;
        var validation=(Result<Unit>)typeof(AdventureModeService).GetMethod("ValidateSpec",BindingFlags.Static|BindingFlags.NonPublic)!
            .Invoke(null,new object[]{mode,"Terrias"})!;
        Check(validation.IsSuccess,validation.IsSuccess?"":validation.Error.Message);
        var expedition=mode.Expedition!;
        var rules=mode.Preparation!;
        var themes=expedition.Themes;
        Check(!mode.StartFields.Any()&&rules.DeckSize==15&&themes.Count==11&&themes.All(t=>t.Cards.Count==15)&&
            expedition.MinimumOriginCap==50&&expedition.Choices!.Milestones.SelectMany(o=>o.Effects).Single(e=>e.Kind==ExpeditionEffect.GivePackCard).IndependentPack,
            "The installed declaration did not retain the theme and pack policy");
        Check(OpeningPool.AllowedTheme(themes,Array.Empty<string>(),themes[0].Cards)&&
            !OpeningPool.AllowedTheme(themes,Array.Empty<string>(),themes[1].Cards)&&
            !OpeningPool.AllowedTheme(themes,Array.Empty<string>(),themes[0].Cards.Reverse())&&
            !OpeningPool.AllowedTheme(themes,Array.Empty<string>(),themes[0].Cards.Distinct()),"Theme eligibility, ordering or copies");
        Decisions(expedition.Choices!);Physical();WindowTransitions();
        ExpeditionSettlementChecks.Run(expedition.Choices!,testRoot);
        var opening=(IOpeningPanel)Activator.CreateInstance(TypeOf("AbyssOpening"),true)!;
        var editor=(IExpeditionPanel)Activator.CreateInstance(TypeOf("AbyssJourney"),true)!;
        var data=JObject.Parse(File.ReadAllText(Path.Combine(repository,"src/resource/UnityProject/Assets/Preview/EndlessAbyss/Examples.json")));
        var cards=data["cards"]!.Select(c=>new OpeningCandidate((string)c["key"]!,(string)c["name"]!,0,(string)c["text"]!,"","","",
            (string)c["kind"]!,(string)c["tag"]!,(string)c["cost"]!,(int)c["rank"]!)).ToArray();
        var stats=OpeningBaseline.Names.Select(n=>new OpeningOrigin(n,5,50)).ToArray();
        var form=new OpeningForm("Abyss","s","local","r",null,"",rules,OpeningState.Editing,true,false,false,
            themes.Skip(1).Select(t=>t.RequiredPack!),cards,Array.Empty<OpeningCandidate>(),stats,"","",Array.Empty<string>(),
            new Dictionary<string,IReadOnlyList<OpeningCandidate>>(),null);
        var draft=new OpeningSelection(Array.Empty<string>(),OpeningBaseline.Additions(new int[4]),Array.Empty<string>());
        var frames=new JArray();
        ViewComponent Frame(string name,ViewComponent model)
        {
            var parts=model.Panel!.Parts;
            Check(model.Children.Select(c=>c.Key).Distinct().Count()==model.Children.Count,"Duplicate controls "+name);
            MountPanel(model,name=="Map");
            frames.Add(new JObject{["name"]=name,["prefab"]=model.Panel.Prefab,["parts"]=JArray.FromObject(parts)});
            return model;
        }
        const string stage="Journey/Stage/",book=stage+"Opening/Book/",choice=stage+"Milestone/Confirm",slot=stage+"TargetPicker/Page/Slot";
        bool Enabled(ViewComponent view,string path)=>view.Children.Any(c=>c.Key==path&&c.Enabled);
        ViewComponent Open(int step=0)=>opening.Render(new OpeningPanelState(form,draft,step,false,""));
        Check(!Enabled(Frame("Opening",Open()),stage+"Opening/Confirm"),"Preview should not authorize the default");
        Check(opening.Input(new ViewAction("Preview/"+book+"Theme1",(string?)null)).Command==OpeningPanelCommand.Refresh,"Hover must not edit");
        Check(Open().Panel!.Parts.Any(p=>p.Value.Contains(themes[1].Title)&&p.Path.EndsWith("Caption")),"Incorrect theme preview");
        var edit=opening.Input(new ViewAction(book+"Theme0",(string?)null));draft=edit.Draft!;
        Check(edit.Step==3&&draft.Cards.SequenceEqual(themes[0].Cards)&&draft.Cards.Count(c=>c=="healcard_1")==2&&
            Enabled(Frame("Selected",Open(3)),stage+"Opening/Confirm"),"Selected preset");
        opening.Input(new ViewAction(book+"Slot2",(string?)null));Frame("CardDetail",Open(3));
        Check(opening.Input(new ViewAction("Close",(string?)null)).Command==OpeningPanelCommand.Refresh,"Back from details");
        Open(3);Check(opening.Input(new ViewAction(stage+"Opening/Confirm",(string?)null)).Command==OpeningPanelCommand.Submit,"Submit theme");
        var state=new ExpeditionPanelState{Floor=8,SourceFloor=7,Endless=true,Nodes=2,Pressure=5,NextPressure=7,NextEvolution=1,
            Host=true,CanAct=true,Required=2,Passive=1,Victory=true,Decision="a",Page=ExpeditionPage.Shock,Total=3,Ready=2};
        ExpeditionPanelSlot Option(string id,bool selected=false,bool available=true)=>new(id,selected,available,false,true,false,false);
        state.Slots=new[]{Option("sacrifice",true),Option("crack-cards"),Option("evolution",true)};
        var crown=Frame("Map",editor.RenderMap(state));
        Check(crown.Children.Single(c=>c.Key=="Resume").Text=="深渊震荡","Host shock entry");
        MountPanel(crown,false,false);
        state.Page=ExpeditionPage.Map;
        var empty=editor.RenderMap(state);
        Check(!empty.Children.Any(),"A map without a task still has an action");
        MountPanel(empty,true);
        state.Page=ExpeditionPage.Shock;
        var shockView=Frame("Shock",editor.Render(state));
        var sacrifice=data["strategies"]!.Single(s=>(string?)s["sprite"]=="Sacrifice");
        const string deferredHint="满仓保留，腾位后补领";
        Check(((string)sacrifice["reward"]!).Contains(deferredHint)&&shockView.Panel!.Parts.Any(p=>p.Value.Contains(deferredHint)),
            "Sacrifice must describe deferred delivery in the editable preview and live panel");
        state.Host=state.CanAct=false;
        Check(editor.RenderMap(state).Children.Single(c=>c.Key=="Resume").Text=="深渊震荡","Guest shock entry");
        Check(!Enabled(Frame("Guest",editor.Render(state)),"Shock/Body/Footer/Confirm"),"Guest cannot confirm shock");
        state.Host=state.CanAct=true;state.Page=ExpeditionPage.Milestone;state.Decision="b";
        var same=cards.Single(c=>c.Id=="healcard_1");
        state.Targets=data["deck"]!.Select((copy,i)=>(copy,n:i+1)).Where(p=>(bool)p.copy["burn"]!&&(bool?)p.copy["reserve"]!=true).Select(p=>{
            var card=cards.Single(c=>c.Id==(string)p.copy["key"]!);
            return new ExpeditionTarget(card,"copy"+p.n,p.n,card.Cost,(bool)p.copy["crack"]!?"焚毁 裂痕":"焚毁",(string)p.copy["seal"]!);
        }).ToArray();
        state.Slots=new[]{Option("relic"),Option("remove-burnout",true),Option("other-dimension-card")};
        Frame("Milestone",editor.Render(state));
        ExpeditionPanelChange Press(string key)=>editor.Input(new ViewAction(key,(string?)null));
        Press(choice);Frame("Purify",editor.Render(state));Press(slot+"1/Choose");editor.Render(state);
        Check(Press(stage+"TargetPicker/Confirm").Target=="copy2"&&state.Targets[1].Item.Id==state.Targets[2].Item.Id,
            "Duplicate definitions must resolve to separate originals");
        Press(slot+"1/Inspect");Frame("PhysicalDetail",editor.Render(state));Press("Close");
        state.Targets=state.Targets.Where(t=>t.Instance!="copy2").ToArray();
        Check(!Enabled(Frame("Lost",editor.Render(state)),stage+"TargetPicker/Confirm"),"Moved target must be cleared");
        Press("Close");state.Slots=new[]{Option("relic",true),Option("add-extinction"),Option("other-dimension-card",false,false)};
        state.Targets=Array.Empty<ExpeditionTarget>();
        Check(!Enabled(editor.Render(state),choice),"An empty personal list cannot open a missing relic tier");
        state.Targets=data["relics"]!.Select((r,i)=>new ExpeditionTarget(new OpeningCandidate("r"+i,(string)r["name"]!,0,(string)r["text"]!,
            "","","","","","",(int)r["tier"]!),"r"+i,0,"","","")).ToArray();
        editor.Render(state);Press(choice);Frame("Relic",editor.Render(state));Press(slot+"0/Inspect");Frame("RelicDetail",editor.Render(state));
        editor.Reset();state.Slots=new[]{Option("relic"),Option("add-extinction"),Option("other-dimension-card",true)};
        state.Targets=Array.Empty<ExpeditionTarget>();
        Check(Enabled(Frame("Visitor",editor.Render(state)),choice),"Dedicated visitor must be available without targets");
        var visitor=Press(choice);
        Check(visitor.Command==ExpeditionPanelCommand.Confirm&&visitor.Target=="","Dedicated visitor needs no secondary choice");
        editor.Reset();state.Slots=new[]{Option("relic"),Option("add-extinction",true),Option("other-dimension-card")};
        state.Targets=new[]{new ExpeditionTarget(same,"copy5",5,"1","焚毁","")};
        editor.Render(state);Press(choice);Frame("Etch",editor.Render(state));Press(slot+"0/Choose");editor.Render(state);
        Check(Press(stage+"TargetPicker/Confirm").Target=="copy5","Etching must identify an original");
        editor.Reset();state.CanSkip=true;state.Slots=state.Slots.Select(s=>new ExpeditionPanelSlot(s.Option,false,false,false,false,false,false)).ToArray();
        Frame("Exhausted",editor.Render(state));Check(Press(choice).Command==ExpeditionPanelCommand.Skip,"Explicit skip");
        var maps=new JArray();
        ViewComponent OverMap(string name)
        {
            var map=editor.RenderMap(state);
            MountPanel(map,true);
            Check(Enabled(map,"Resume")==(state.Page==ExpeditionPage.Waiting),"Wrong map task under "+name);
            maps.Add(new JObject{["name"]=name,["prefab"]=map.Panel!.Prefab,["parts"]=JArray.FromObject(map.Panel.Parts)});
            return Frame(name,editor.Render(state));
        }
        state.Page=ExpeditionPage.Waiting;state.Notice="等待队友领取本层里程碑。";OverMap("Progress");
        state.Page=ExpeditionPage.Departure;OverMap("Departure");
        state.Host=false;Check(!Enabled(OverMap("GuestExit"),stage+"Departure/Dialog/Confirm"),"Guest read-only departure");
        var folder=Directory.CreateDirectory(Path.Combine(repository,"build/gui/EndlessAbyssLive")).FullName;
        File.WriteAllText(Path.Combine(folder,"views.json"),new JObject{["frames"]=frames,["maps"]=maps}.ToString(Formatting.None));
    }
}
