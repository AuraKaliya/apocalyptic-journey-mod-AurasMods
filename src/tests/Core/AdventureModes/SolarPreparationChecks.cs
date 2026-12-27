using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Catalog;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests;

internal static class SolarPreparationChecks
{
    private static void Check(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
    private static void CheckDialogue()
    {
        const string page="Terrias_terrias_solar_memory_opening_4";
        var body=(DataConfig)FormatterServices.GetUninitializedObject(typeof(DataConfig));
        typeof(DataConfig).GetField("_data",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(body,
            new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(new Dictionary<string,string>{{"Id",page}}));
        typeof(DataConfig).GetProperty("Type")!.SetValue(body,DataType.Dialogue);
        var executor=body.CreateExecutor();
        typeof(DataConfig).GetProperty("scriptExecutor")!.SetValue(body,executor);
        Check(executor is VisualScriptExecutor&&NativeModes.OwnsDialogue(executor,body,page),"Native dialogue's executor was refused");
        Check(!NativeModes.OwnsDialogue(executor,body,page+"x")&&!NativeModes.OwnsDialogue(body.CreateExecutor(),body,page),
            "Wrong page or a replacement executor was accepted");
    }
    private sealed class BrokenPanel:IOpeningPanel
    {
        public ViewComponent Render(OpeningPanelState state)=>throw new InvalidOperationException("broken");
        public OpeningPanelChange Input(ViewAction action)=>throw new NotSupportedException();
        public void Reset(){}
    }
    private static void CheckRecovery(OpeningForm form,OpeningSelection draft,IOpeningPanel editor)
    {
        var state=new OpeningPanelState(form,draft,3,false,"");
        int fallback=0;
        Check(OpeningPreparationPanel.TryRenderEditor(new BrokenPanel(),state,e=>{if(e?.Message=="broken")fallback++;})==null&&fallback==1,
            "A failing provider prevented the standard view from taking over");
        var panel=OpeningPreparationPanel.TryRenderEditor(editor,state,e=>{if(e==null)fallback++;});
        panel?.PanelUnavailable?.Invoke();
        Check(fallback==2,"A missing bundle cannot switch to the standard view");
        editor.Reset();

        var ticket=new NetworkTicket("original");int local=0,remote=0;
        Result<NetworkActionReceipt> Receipt(NetworkTicket key,OperationStatus status)=>Result<NetworkActionReceipt>.Success(
            new NetworkActionReceipt(key,status,null,null,1,null,null));
        Result<NetworkActionReceipt> Read(NetworkTicket key){local++;return Receipt(key,OperationStatus.Accepted);}
        foreach(OperationStatus status in Enum.GetValues(typeof(OperationStatus)))
        {
            Result<NetworkActionReceipt> Refresh(NetworkTicket key){remote++;Check(key==ticket,"Unrelated ticket");return Receipt(key,status);}
            Check(AdventureModeService.OpeningRejection(ticket,false,Read,Refresh)==null&&local==remote+1,"Poll retransmitted a command");
            var error=AdventureModeService.OpeningRejection(ticket,true,Read,Refresh);
            Check(remote==local&&(error!=null)==(status==OperationStatus.Rejected),"Early edit after "+status);
        }
        Check(AdventureModeService.OpeningRejection(ticket,true,Read,_=>Receipt(new NetworkTicket("other"),OperationStatus.Rejected))==null,
            "An unrelated rejection released the submitted draft");
        var before=new OpeningBaseline{Caps=form.Origins.Select(o=>o.Maximum).ToArray(),OriginValues=form.Origins.Select(o=>o.Current).ToArray()};
        var request=OpeningDraft.From(form,draft,"submission");
        var row=OpeningOrder.Authorize(request,form.Player,before,form.Rules,(_,id)=>id);
        CheckAdmission(OpeningOrder.Authorize(new OpeningDraft{Save=AtomicFileStore.Key("original\ncreated"),Mode=request.Mode,
            Cards=request.Cards,Blessings=request.Blessings,OriginAdds=request.OriginAdds,Intent=request.Intent},form.Player,before,form.Rules,(_,id)=>id));
        var encoded=Convert.ToBase64String(AtomicFileStore.Utf8(OpeningOrder.Encode(row)));
        var parts=new Dictionary<string,string>{{"header",new JArray(row.Save,row.Mode,row.Player,2,AtomicFileStore.Key(encoded)).ToString()},
            {"part/0",encoded.Substring(0,40)}};
        OpeningOrder? ReadOrder(string signature)=>AdventureModeService.ReadProjectedOrder(parts,row.Save,row.Mode,row.Player,signature);
        Check(ReadOrder(row.Signature)==null,"Truncated order accepted");
        parts["part/1"]=encoded.Substring(40);
        Check(ReadOrder("other")==null&&AdventureModeService.ReadProjectedOrder(parts,"other",row.Mode,row.Player,row.Signature)==null&&
            AdventureModeService.ReadProjectedOrder(parts,row.Save,row.Mode,"other",row.Signature)==null,"Wrong order released the draft");
        Check(ReadOrder(row.Signature)?.Cards.Select(c=>c.Definition).SequenceEqual(draft.Cards)==true,"Late order lost the original selection");
    }
    private static void CheckAdmission(OpeningOrder row)
    {
        Data.Save.SaveInfo FileCopy()=>new Data.Save.SaveInfo{Name="original",CreatedTime="created",GameVars=new Dictionary<string,string>()};
        void Interrupted(Action action)
        {
            try{action();}
            catch(IOException){return;}
            catch(InvalidDataException){return;}
            throw new Exception("Uncertain admission published");
        }
        foreach(bool written in new[]{false,true})
        {
            var admission=new AdventureModeService.OpeningAdmission(row);
            var live=FileCopy();var disk=FileCopy();int writes=0;
            void Write(Data.Save.SaveInfo save)
            {
                writes++;
                if(written||writes>1)disk.GameVars=new Dictionary<string,string>(save.GameVars);
                if(writes==1)throw new IOException(written?"read back":"before write");
            }
            Interrupted(()=>admission.Persist(live,_=>throw new IOException("first read lost"),Write));
            Interrupted(()=>admission.Persist(live,_=>throw new IOException("still inaccessible"),Write));
            Interrupted(()=>admission.Persist(live,_=>null,Write));
            long tick=System.Diagnostics.Stopwatch.Frequency;
            foreach(int seconds in new[]{1,2,4,8,8})
            {
                admission.Postpone(100);
                Check(!admission.Due(99+tick*seconds)&&admission.Due(100+tick*seconds),"Admission retry schedule drifted");
            }
            disk.CreatedTime="another";
            Interrupted(()=>admission.Persist(live,_=>disk,Write));
            Check(admission.Conflict&&!admission.Due(long.MaxValue),"A different save allowed an automatic retry");
            admission.Recheck();
            Check(admission.Due(0),"The host could not request a new read");
            disk.CreatedTime="created";
            string key="Aura.Core.Opening."+OpeningOrder.Hash(new[]{row.Mode,row.Player});
            var other=FileCopy();other.GameVars[key]="another-intent";
            Interrupted(()=>admission.Persist(live,_=>other,Write));
            Check(live.GameVars.Count==1&&writes==1,"Uncertain order was discarded or written twice");
            Check(!NativeWriteReceipt.CanSave(live,_=>other,out var conflict)&&conflict is InvalidDataException&&
                !NativeWriteReceipt.CanSave(live,_=>null,out var unreadable)&&unreadable is IOException,
                "Native exit save could overwrite an unresolved original");
            Interrupted(()=>NativeWriteReceipt.Commit(live,()=>{},()=>{},Write,_=>null,("another-player","B")));
            Check(!live.GameVars.ContainsKey("another-player")&&writes==1,"A second player replaced the first player's uncertain order");
            Check(NativeWriteReceipt.CanSave(live,_=>disk,out _)&&live.GameVars.ContainsKey(key)==written,"Unexpected native save decision");
            void OtherWrite(Data.Save.SaveInfo save)=>disk.GameVars=new Dictionary<string,string>(save.GameVars);
            NativeWriteReceipt.Commit(live,()=>{},()=>{},OtherWrite,_=>disk,("another-player","B"));
            Check(disk.GameVars.ContainsKey(key)==written&&disk.GameVars["another-player"]=="B","Second player overwrote first player's order");
            admission.Recheck();
            admission.Persist(live,_=>disk,Write);
            admission.Persist(live,_=>throw new Exception("confirmed row was read again"),Write);
            var recovered=OpeningOrder.Decode(live.GameVars[key],row.Save,row.Mode,row.Player);
            Check(writes==(written?1:2)&&disk.GameVars["another-player"]=="B"&&disk.GameVars[key]==live.GameVars[key]&&recovered.Signature==row.Signature&&
                recovered.Cards.Select(c=>c.Instance).SequenceEqual(row.Cards.Select(c=>c.Instance)),"Recovery changed the frozen draft or wrote it twice");
        }
        // Native writes can fail before replacing the file or after replacing it while reading back.
        foreach(bool written in new[]{false,true})
        foreach(bool lostRead in new[]{false,true})
        {
            var live=FileCopy();var disk=FileCopy();int applied=0,undone=0,restored=0;
            live.GameVars["order"]=disk.GameVars["order"]="paid";
            void Write(Data.Save.SaveInfo original)
            {
                if(written)disk.GameVars=new Dictionary<string,string>(original.GameVars);
                throw new IOException("interrupted");
            }
            void Submit()=>NativeWriteReceipt.Commit(live,()=>applied++,()=>undone++,Write,
                _=>lostRead?throw new IOException("unreadable"):disk,()=>restored++,("order","delivered"),("proof","original"));
            if(written&&!lostRead)Submit();else Interrupted(Submit);
            if(lostRead)
            {
                var inconsistent=FileCopy();inconsistent.GameVars["order"]="delivered";
                Interrupted(()=>NativeWriteReceipt.Check(live,_=>inconsistent));
                Interrupted(()=>NativeWriteReceipt.Check(live,_=>null));
                Check(undone==0&&applied==1,"An ambiguous, partial or unreadable write was rolled back");
                Interrupted(Submit);
                Check(applied==1,"A second action ran before its predecessor could be reconciled");
            }
            NativeWriteReceipt.Check(live,_=>disk);
            NativeWriteReceipt.Check(live,_=>throw new Exception("Repeated settlement"));
            Check(restored==(written&&lostRead?1:0),"A deferred native binding was lost, repeated or applied before confirmation");
            Check(applied==1&&undone==(written?0:1)&&live.GameVars["order"]==disk.GameVars["order"]&&
                live.GameVars.ContainsKey("proof")==written,"Admission or sale failed to retain the original receipt");
        }
    }
    internal static void Run(string repository,string runtime)
    {
        CheckDialogue();
        Check(!AdventureModeService.OpeningNotice("The native adventure lacks the original role and card collections.").Contains("native")&&
            AdventureModeService.OpeningNotice("请按阶选择祝福。")=="请按阶选择祝福。","Diagnostic text leaked or actionable feedback lost");
        var assembly=Assembly.LoadFrom(runtime);
        var editor=(IOpeningPanel)Activator.CreateInstance(assembly.GetType("Terrias.Adventure.SolarPanel",true)!,true)!;
        var rules=(OpeningPreparation)assembly.GetType("Terrias.Adventure.SolarPreparation",true)!
            .GetField("Rules",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        SolarChapterChecks.Run(repository,assembly,rules);
        const string solar="Terrias_terrias_cardpack_solar_ember_crown_canopy";
        Check(rules.AdditionalCardPacks.SequenceEqual(new[]{solar}),"Missing solar card pack");
        var allowed=new[]{"cardpack_1",solar,"cardpack_3"};
        var active=new[]{"cardpack_1","missing"};
        Check(OpeningPool.Sources(allowed,active,rules.AdditionalCardPacks).SequenceEqual(new[]{solar,"cardpack_1"}),"Wrong card union");
        Check(OpeningPool.Sources(allowed,active,Array.Empty<string>()).SequenceEqual(new[]{"cardpack_1"}),"Blessing leak");
        Check(OpeningPool.Sources(allowed,active.Append(solar.ToUpperInvariant()),rules.AdditionalCardPacks).Length==2,"Duplicate pack");
        Check(OpeningPool.Sources(new[]{"cardpack_1"},active,rules.AdditionalCardPacks).SequenceEqual(new[]{"cardpack_1"}),"Locked pack");
        var selected=GameContentBoundary.MergePacks(new[]{"cardpack_3","cardpack_21"},new[]{"cardpack_1","cardpack_3"},new[]{"cardpack_1"},true);
        Check(selected.SetEquals(new[]{"cardpack_1","cardpack_13","cardpack_21"}),"Lobby choices were not merged with hidden packs");
        var peer=OpeningPool.PeerPacks(selected.ToArray(),false,id=>selected.Contains(id));
        Check(peer.SequenceEqual(new[]{"cardpack_1","cardpack_21"})&&OpeningPool.Sources(allowed,peer,rules.AdditionalCardPacks)
            .SequenceEqual(new[]{solar,"cardpack_1"}),"Unused DLC rejected, granted, or online pack retained after departure");
        Check(OpeningBaseline.Milestone("Perceive",0)=="blessing_104"&&OpeningBaseline.Milestone("Wisdom",2)=="blessing_111","Origin order");
        var data=JObject.Parse(File.ReadAllText(Path.Combine(repository,"src/resource/UnityProject/Assets/Preview/SolarPreparation/Samples.json")));
        var packages=data["packs"]!.ToDictionary(t=>(string)t["id"]!,t=>(string)t["name"]!);
        var cards=data["cards"]!.Select(c=>{
            string pack=(string)c["pack"]!,id=(string)c["id"]!;
            return new OpeningCandidate(pack==solar?"Terrias_terrias_"+id:id,(string)c["name"]!,0,(string?)c["extra"]??(string)c["text"]!,pack,packages[pack],
                pack==solar?"Terrias":"","",(string)c["tag"]!,(string)c["cost"]!,(int)c["tier"]!,(string)c["text"]!);
        }).ToArray();
        var gifts=data["blessings"]!.Select(c=>new OpeningCandidate((string)c["name"]!,(string)c["name"]!,(int)c["tier"]!,
            (string?)c["extra"]??(string)c["text"]!,"","","","","","",0,(string)c["text"]!)).ToArray();
        var stats=data["origins"]!.Select((o,i)=>new OpeningOrigin(OpeningBaseline.Names[i],(int)o["value"]!,(int)o["max"]!)).ToArray();
        var milestones=data["origins"]!.Select((o,i)=>(o,i)).ToDictionary(k=>stats[k.i].Name,k=>
            (IReadOnlyList<OpeningCandidate>)k.o["milestones"]!.Select(t=>new OpeningCandidate((string)t!,(string)t!,0)).ToArray());
        var form=new OpeningForm("AuraMode.Terrias.SolarMemory","run","local","r",null,"",rules,OpeningState.Editing,true,true,true,
            data["preparedPacks"]!.Values<string>().Select(x=>x!),cards,gifts,stats,"Terrias_wuna_wuna","乌娜",new[]{"Strength","Perceive"},milestones,null);
        var paid=OpeningBaseline.Additions(data["origins"]!.Select(o=>(int)o["add"]!).ToArray());
        var full=new OpeningSelection(data["cards"]!.SelectMany((c,i)=>Enumerable.Repeat(cards[i].Id,(int?)c["copies"]??0)),
            paid,data["blessings"]!.SelectMany((c,i)=>Enumerable.Repeat(gifts[i].Id,(int?)c["copies"]??0)));
        var draft=new OpeningSelection(Array.Empty<string>(),OpeningBaseline.Additions(new int[4]),Array.Empty<string>());
        CheckRecovery(form,full,editor);
        int step=0;bool waiting=false,canQuery=false;
        var frames=new JArray();
        ViewComponent model=null!;
        void Render(string name="")
        {
            model=editor.Render(new OpeningPanelState(form,draft,step,waiting,"",canQuery));
            var parts=model.Panel!.Parts;
            Check(parts.Count<1024&&model.Children.Select(c=>c.Key).Distinct().Count()==model.Children.Count&&
                model.Children.Any(c=>c.Key=="Close"&&c.Enabled),"Panel contract "+name);
            if(name.Length>0)frames.Add(new JObject{["name"]=name,["prefab"]=model.Panel.Prefab,["parts"]=JArray.FromObject(parts)});
        }
        bool Enabled(string key)=>model.Children.Any(c=>c.Key==key&&c.Enabled);
        string Text(string path)=>model.Panel!.Parts.Single(p=>p.Type==PanelSheet.Kind.Text&&p.Path==path).Value;
        OpeningPanelCommand Press(string key,string? value=null)
        {
            Check(Enabled(key),"Disabled "+key);
            var change=editor.Input(new ViewAction(key,value));
            if(change.Command==OpeningPanelCommand.Edit){step=change.Step;draft=change.Draft!;}
            Render();return change.Command;
        }
        const string next="Footer/Next",source="Deck/Pack",picker="PackPicker/Dialog/",slot="Deck/Card0";
        Render("Empty");Check(!Enabled(next)&&!Enabled("Header/Step3"),"Skipped empty deck");
        Press("Search","圣疗术");Press(slot);
        Press("Deck/Search/Clear");Press(source);Press(picker+"Item1");
        Check(Text("Deck/Pages/Total")=="共 20 种卡牌"&&draft.Cards.Single()=="healcard_1","Source filter lost deck");
        Press(slot);Check(draft.Cards.Count==2,"Mixed sources");
        Press("Info/"+slot);Check(Text("Detail/Dialog/Title")=="星火","Right-click detail");
        Press("Close");Press(source);Press(picker+"Item0");
        editor.Reset();draft=full;Render();
        Press("Deck/Selection/Row2/Minus");Press("Deck/Selection/Row2/Plus");
        Check(draft.Cards.OrderBy(c=>c).SequenceEqual(full.Cards.OrderBy(c=>c)),"Deck controls changed the wrong card");
        draft=full;Render("Deck");
        Press(source);Render("PackPicker");Press(picker+"Close");Press("Info/Deck/Card9");Render("CardDetails");Press("Detail/Dialog/Close");
        Check(!Enabled("Deck/Selection/Row0/Plus")&&Enabled(next),"Deck budget");
        Press(next);Render("Origins");
        Press("Origins/Distribution/Row0/Minus");
        Check(!Enabled(next)&&Text("Origins/Distribution/Rewards/Bonus2/Condition").Contains("未达到"),"Origin threshold");
        Press("Origins/Distribution/Row0/More");
        Check(draft.OriginAdds["Strength"]==25&&Enabled(next),"Overspent origin");
        Press(next);Render("Blessings");
        Press("Blessings/Selection/Tier0/Slot0");Check(!Enabled(next),"Missing tier");
        Press("Blessings/Tiers/Item3");Press("Blessings/Tiers/Item0");Press("Blessings/Gift0");
        Press(next);Check(step==3,"Restored tier did not proceed");draft=full;Render("Review");
        Press("Review/Deck/Edit");Check(step==0&&draft.Cards.SequenceEqual(full.Cards),"Review lost order");
        Press("Header/Step3");Check(Press(next)==OpeningPanelCommand.Submit,"No submit");
        waiting=true;Render("Waiting");
        Check(!Enabled("Header/Step0")&&!Enabled("Footer/Back")&&!Enabled("Review/Deck/Edit")&&!Enabled(next),"Duplicate submit");
        canQuery=true;Render("Recovery");
        Check(!Enabled("Review/Deck/Edit")&&Text("Footer/Progress")=="结果待核对"&&Text("Footer/Tip").Contains("上次提交")&&
            Press(next)==OpeningPanelCommand.Query,"Recovery submitted a new draft");
        Check(Press("Close")==OpeningPanelCommand.Collapse,"Cannot collapse");
        editor.Reset();
        var folder=Directory.CreateDirectory(Path.Combine(repository,"build/gui/SolarPreparationLive")).FullName;
        File.WriteAllText(Path.Combine(folder,"views.json"),new JObject{["frames"]=frames}.ToString(Formatting.None));
    }
}
