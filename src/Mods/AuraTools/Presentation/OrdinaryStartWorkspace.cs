using Aura.Core.Api.State;
using AuraTools.Opening;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal sealed partial class OrdinaryStartPanel
{
    private IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> catalog=EmptyCatalog();
    private StartWorkspace? prepared;
    private (OwnerRef Player,OpeningScope Scope)? summary;
    internal OpeningScope AppliedScope()=>summary is {} data&&scopes.HasLocalPlayer&&scopes.LocalPlayer.Equals(data.Player)
        ?data.Scope:OpeningScope.Unavailable;
    private void RememberSummary(StartWorkspace? state)
    {
        summary=state?.Owner is {} player?(player,state.AppliedRevision==0?OpeningScope.None:
            state.Applied.PerRole?OpeningScope.PerRole:OpeningScope.Global):null;
    }
    private Result<StartWorkspace> LoadWorkspace()
    {
        var result=active.Load();
        RememberSummary(result.IsSuccess?result.Value:null);
        return result;
    }
    internal void ReadSummary()
    {
        if(scopes.HasLocalPlayer)LoadWorkspace();
        else summary=null;
    }
    private static string Origin(string provider)=>provider==""?"Game":provider;
    private static string Kind(StartSlot slot)=>slot switch{StartSlot.Deck=>"Card",StartSlot.Relics=>"Relic",_=>"Career"};
    private static IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> EmptyCatalog()=>
        new[]{StartSlot.Career,StartSlot.Familiar,StartSlot.Deck,StartSlot.Relics}
            .ToDictionary(s=>s,_=>(IReadOnlyList<OpeningCandidate>)Array.Empty<OpeningCandidate>());
    private void RefreshLabels(StartProfile model,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> choices)
    {
        model.Problems=new();
        var refs=model.References().Distinct().ToArray();
        var keys=new HashSet<(string,string)>(refs.Select(v=>(v.Slot.ToString(),v.Id)));
        model.Labels.RemoveAll(label=>!keys.Contains((label.Kind,label.Id)));
        foreach(var pair in refs)
        {
            var (slot,id)=pair;
            var item=choices[slot].FirstOrDefault(c=>c.Id==id);
            var old=model.Label(slot,id);
            if(item==null)
            {
                model.Problems[pair]="暂不可用";
                continue;
            }
            var info=support.Inspect(slot,id);
            if(!info.IsSuccess)
            {
                model.Problems[pair]="暂时无法核实条目，请重试";
                continue;
            }
            var row=info.Value;
            var origin=Origin(row.Provider);
            if(old!=null&&old.Source!=""&&old.Source!=origin)
            {
                model.Problems[pair]="来源已从 "+old.Source+" 变为 "+origin+"，请重新选择";
                continue;
            }
            if(old==null){old=new StartLabel{Id=id,Kind=slot.ToString()};model.Labels.Add(old);}
            old.Name=item.Name;
            old.Source=origin;
            if(row.Pack!="")old.Pack=row.Pack;
        }
    }

    private void Refresh(StartProfile draft)
    {
        var next=setup.ReadCatalog();
        session.Ready=next.IsSuccess;
        catalog=next.IsSuccess?next.Value:EmptyCatalog();
        void Read(StartSlot slot,List<Entry> target)
        {
            target.Clear();
            var items=catalog[slot].Select(i=>new Entry{Id=i.Id,Name=i.Name,Tier=i.Tier>0?i.Tier:i.Rarity,Cost=i.Cost,
                Pack=i.Pack,PackName=i.PackName,Description=i.Description,Type=i.Type,Tags=i.Tags,
                Provider=i.Provider,Rarity=i.Rarity,Summary=i.Summary,OtherFace=i.OtherFace,Explanation=i.Explanation,Curse=i.Curse,Emphasis=i.Emphasis});
            if(slot!=StartSlot.Career)items=items.OrderBy(v=>v.PackName,StringComparer.Ordinal).ThenBy(v=>v.Tier)
                .ThenBy(v=>int.TryParse(v.Cost,out int n)?n:99).ThenBy(v=>v.Name,StringComparer.Ordinal).ThenBy(v=>v.Id,StringComparer.Ordinal);
            target.AddRange(items);
        }
        Read(StartSlot.Career,session.Roles);Read(StartSlot.Deck,session.Cards);Read(StartSlot.Relics,session.Relics);
        var basics=setup.ReadBaseDeck();session.BaseDeck.Clear();
        if(basics.IsSuccess)session.BaseDeck.AddRange(basics.Value);
        editor?.Reindex();
        session.Draft=Project(draft);
        session.Saved=Project(workspace.Draft);
        session.Applied=workspace.AppliedRevision>0?Project(workspace.Applied):null!;
        session.Unapplied=ConfiguredStartFile.Encode(workspace.Draft)!=ConfiguredStartFile.Encode(workspace.Applied);
    }
    private Plan Project(StartProfile model)
    {
        string name=model.PresetName,role=model.PresetRole;
        model=ConfiguredStartFile.Copy(model);
        if(session.Ready)RefreshLabels(model,catalog);
        static Loadout Row(StartLoadout l)=>new(){Role=l.Role,CardsMode=l.CardsMode,RelicsMode=l.RelicsMode,
            Cards=new(l.Cards),Relics=new(l.Relics)};
        var plan=new Plan{Source=model,PerRole=model.PerRole,Global=Row(model.Global),Roles=model.Roles.Select(Row).ToList(),
            Name=name,SingleRole=role};
        foreach(var pair in model.References())
        {
            string key=OpeningSession.Identity(Kind(pair.Slot),pair.Id);
            if(model.Label(pair.Slot,pair.Id) is {} label)plan.Names[key]=label.Name;
            string fault=model.Reason(pair.Slot,pair.Id,"");
            if(fault!="")plan.Missing[key]=fault;
        }
        return plan;
    }
    private StartProfile ToProfile(Plan plan)
    {
        static StartLoadout Row(Loadout l)=>new(){Role=l.Role,CardsMode=l.CardsMode,RelicsMode=l.RelicsMode,
            Cards=new(l.Cards),Relics=new(l.Relics)};
        var model=plan.Source is StartProfile source?ConfiguredStartFile.Copy(source):new StartProfile();
        model.PerRole=plan.PerRole;model.Global=Row(plan.Global);model.Roles=plan.Roles.Select(Row).ToList();
        model.PresetRole=plan.SingleRole;model.PresetName=plan.Name;
        // Pin new selections to the catalog that the player saw, before reading its replacement.
        foreach(var pair in model.References().Distinct())
        {
            if(model.Label(pair.Slot,pair.Id)!=null)continue;
            var previous=catalog[pair.Slot].FirstOrDefault(i=>i.Id==pair.Id);
            if(previous!=null)model.Labels.Add(new StartLabel{Kind=pair.Slot.ToString(),Id=pair.Id,
                Name=previous.Name,Source=Origin(previous.Provider),Pack=previous.Pack});
        }
        return model;
    }
    private Result<Unit> PrepareProfile()
    {
        prepared=null;
        if(!tools.On(runtime,"StarterDeck"))return Ok();
        var state=LoadWorkspace();
        if(!state.IsSuccess)return Result<Unit>.Failure(state.Error);
        prepared=state.Value;return Ok();
    }
    private Result<ConfiguredOpening?> ReadOwnProfile()
    {
        var state=prepared;prepared=null;
        if(!tools.On(runtime,"StarterDeck"))return Result<ConfiguredOpening?>.Success(null);
        if(state==null||!state.Owner.Equals(scopes.LocalPlayer))
        {
            var data=LoadWorkspace();
            if(!data.IsSuccess)return Result<ConfiguredOpening?>.Failure(data.Error);
            state=data.Value;
        }
        if(state.AppliedRevision==0)return Result<ConfiguredOpening?>.Success(null);
        var model=state.Applied;
        var choices=setup.ReadCatalog(false);
        if(!choices.IsSuccess)return Result<ConfiguredOpening?>.Failure(choices.Error);
        RefreshLabels(model,choices.Value);
        var issues=OrdinaryStartValidation.Check(model,choices.Value,true);
        if(issues.Blocked)return Result<ConfiguredOpening?>.Failure(CoreErrorCode.InvalidInput,issues.Detail());
        // A late replacement with the same ID is not the frozen source. Verify only the effective entries.
        var frozen=model.Labels.ToDictionary(v=>(v.Kind,v.Id),v=>v.Source);
        OrdinaryStartChoice ForCareer(string role)
        {
            var verified=new Dictionary<(StartSlot,string),bool>();
            bool Same(StartSlot slot,string id)
            {
                if(verified.TryGetValue((slot,id),out bool ok))return ok;
                if(model.Reason(slot,id,"")!=""||!frozen.TryGetValue((slot.ToString(),id),out string? provider))return false;
                var item=support.Inspect(slot,id);
                return verified[(slot,id)]=item.IsSuccess&&item.Value.Reason==""&&Origin(item.Value.Provider)==provider;
            }
            if(model.PerRole&&model.Roles.Any(r=>r.Role==role)&&!Same(StartSlot.Career,role))return new OrdinaryStartChoice();
            return model.Resolve(role,Same);
        }
        return Result<ConfiguredOpening?>.Success(new ConfiguredOpening(state.AppliedRevision,ForCareer));
    }

    private void WriteWorkspace(bool apply)
    {
        var model=ToProfile(session.Draft);
        Refresh(model);
        model=ToProfile(session.Draft);
        if(session.Ready)RefreshLabels(model,catalog);
        if(apply)
        {
            if(!session.Ready){session.Notice=editor.L("目录暂不可用");return;}
            var issues=OrdinaryStartValidation.Check(model,catalog,true);
            if(issues.Blocked)
            {
                session.Notice=issues.Issues.First(i=>i.Level==StartIssueLevel.Block).Detail;
                return;
            }
        }
        var next=workspace.Update(model,apply);
        var result=active.Save(runtime,next);
        if(!result.IsSuccess){Failed(result.Error);return;}
        workspace=next;RememberSummary(next);session.Dirty=false;
        session.Saved=Project(next.Draft);
        if(apply)
        {
            session.Applied=Project(next.Applied);prepared=null;
            if(session.Enabled)support.InvalidateProfile("CustomStart");
        }
        session.Unapplied=ConfiguredStartFile.Encode(next.Applied)!=ConfiguredStartFile.Encode(next.Draft);
        editor.Saved(apply);
    }
    private void Failed(CoreError error)=>session.Notice=SafeText(error.Message,editor.L("操作未完成"));
    private void ListPresets(string select="")
    {
        files.Clear();session.Presets.Clear();editor.Choose(session.Saved);
        var list=active.ListPresets(runtime);
        if(!list.IsSuccess){Failed(list.Error);return;}
        foreach(var entry in list.Value)
        {
            var plan=new Plan{Name=entry.Document};
            files.Add(plan,entry);session.Presets.Add(plan);
        }
        editor.SelectPreset(select);
    }
    private Plan ReadPreview(Plan target)
    {
        if(target.Source!=null||target.Error!=""||!files.TryGetValue(target,out var entry))return target;
        var read=active.ReadPreset(runtime,entry);
        if(!read.IsSuccess){target.Error=editor.L("文件读取失败");return target;}
        var loaded=Project(read.Value);loaded.Name=entry.Document;
        files.Remove(target);files.Add(loaded,entry);
        return loaded;
    }
    private void Execute(string command,Plan? plan,string name,string scope)
    {
        if(!Visible)return;
        files.TryGetValue(plan??session.Draft,out var file);
        void After(Result<Unit> operation,string text)
        {
            if(!operation.IsSuccess){Failed(operation.Error);return;}
            session.Notice=editor.L(text);ListPresets(name);
        }
        switch(command)
        {
            case "return":
                if(interruption!=null)HideFallback();else directory.ReturnFromTool();break;
            case "refresh":Refresh(ToProfile(session.Draft));break;
            case "apply":case "save":WriteWorkspace(command=="apply");break;
            case "list":ListPresets();break;
            case "accept":
                if(session.Draft.Source is StartProfile prior)
                {
                    var slot=scope=="Card"?StartSlot.Deck:scope=="Career"?StartSlot.Career:StartSlot.Relics;
                    prior.Labels.RemoveAll(l=>l.Kind==slot.ToString()&&l.Id==name);
                }
                break;
            case "store":
                var model=ToProfile(session.Draft);
                if(session.Ready)RefreshLabels(model,catalog);
                After(active.SavePreset(runtime,model,name,file,scope),"预设已保存");break;
            case "rename" when file!=null:After(active.RenamePreset(runtime,file,name),"预设已重命名");break;
            case "delete" when file!=null:After(active.DeletePreset(runtime,file),"预设已删除");break;
            case "export":
                var output=active.ExportPreset(runtime,ToProfile(plan!),name,scope);
                if(!output.IsSuccess)Failed(output.Error);
                else session.Notice=editor.L("已导出")+" · "+output.Value;
                break;
            case "import":
                picker?.Dispose();picker=null;
                var expected=session;
                var choosing=active.ChooseImport(runtime,result=>{
                    if(!Visible||expected!=session)return;
                    if(result.IsSuccess)editor.ShowImport(Project(result.Value));else Failed(result.Error);
                    views.Refresh(interruption==null?panel:fallback);
                });
                if(choosing.IsSuccess)picker=choosing.Value;else Failed(choosing.Error);
                break;
            case "load":
                var incoming=ToProfile(plan!);
                var merged=ConfiguredStartFile.MergePreset(ToProfile(session.Saved),incoming);
                if(!merged.IsSuccess){Failed(merged.Error);return;}
                Refresh(merged.Value);session.Dirty=true;
                editor.Open("Overview");session.Notice=editor.L("载入成功，应用后生效");break;
        }
    }
}
