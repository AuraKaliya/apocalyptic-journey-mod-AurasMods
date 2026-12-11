using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using AuraTools.Storage;

namespace AuraTools.Presentation;

/// <summary>Whether a draft problem prevents departure or only makes an unused part of the draft ineffective.</summary>
internal enum StartIssueLevel
{
    Warning,
    Block
}

internal sealed class StartIssue
{
    internal StartIssueLevel Level {get;}
    /// <summary>Slot the problem belongs to, when it can be shown next to a configured value.</summary>
    internal StartSlot? Slot {get;}
    /// <summary>Role id when the issue belongs to a per-career entry; null for the global entry.</summary>
    internal string? Owner {get;}
    internal string Subject {get;}
    internal string Reason {get;}
    internal StartIssue(StartIssueLevel level,string subject,string reason,StartSlot? slot=null,string? owner=null)
    {
        Level=level;Subject=subject;Reason=reason;Slot=slot;Owner=owner;
    }
    internal string Detail=>Subject+"："+Reason;
}

/// <summary>
/// Checks a saved custom-start draft against the candidates Core actually reports. This mirrors
/// <c>OrdinaryStartService.CheckSelections</c> for the parts a draft can express; departure still re-checks
/// on the host, and a failed check here never blocks saving the draft.
/// </summary>
internal sealed class OrdinaryStartValidation
{
    internal const int MaxItems=150;
    private static readonly string[] Modes={"native","inherit","empty","replace"};
    internal static readonly OrdinaryStartValidation Empty=new(Array.Empty<StartIssue>());
    internal IReadOnlyList<StartIssue> Issues {get;}
    private OrdinaryStartValidation(IReadOnlyList<StartIssue> issues){Issues=issues;}
    internal bool Blocked=>Issues.Any(i=>i.Level==StartIssueLevel.Block);
    internal bool HasAdvisory=>Issues.Any(i=>i.Level==StartIssueLevel.Warning);
    /// <summary>True when the currently shown loadout of this slot has an item that would prevent departure.</summary>
    internal bool HasBlocking(StartSlot slot,string? owner)=>
        Issues.Any(i=>i.Level==StartIssueLevel.Block&&i.Slot==slot&&string.Equals(i.Owner,owner,StringComparison.Ordinal));
    internal static OrdinaryStartValidation Check(StartProfile profile,IReadOnlyDictionary<StartSlot,IReadOnlyList<OpeningCandidate>> catalog,
        bool equipment,bool randomCareer)
    {
        var issues=new List<StartIssue>();
        IReadOnlyList<OpeningCandidate> Candidates(StartSlot slot)=>catalog.TryGetValue(slot,out var list)?list:Array.Empty<OpeningCandidate>();
        var known=new Dictionary<StartSlot,HashSet<string>>();
        foreach(var slot in new[]{StartSlot.Career,StartSlot.Familiar,StartSlot.Deck,StartSlot.Relics})
            known[slot]=new HashSet<string>(Candidates(slot).Select(c=>c.Id),StringComparer.Ordinal);
        bool Known(StartSlot slot,string id)=>known.TryGetValue(slot,out var ids)&&ids.Contains(id);
        void Add(StartIssueLevel level,string subject,string reason,StartSlot? slot=null,string? owner=null)=>
            issues.Add(new StartIssue(level,subject,reason,slot,owner));

        string career=profile.Career??"";
        string disabledNote=profile.Enabled?"":"；当前方案未启用，启程不会使用";
        string rejectHint=profile.Enabled?"，启程会被拒绝":"";
        StartIssueLevel draftLevel=profile.Enabled?StartIssueLevel.Block:StartIssueLevel.Warning;
        bool careerKnown=career.Length>0&&career!=OrdinaryStartChoice.Random&&Known(StartSlot.Career,career);
        if(career.Length>0)
        {
            if(career==OrdinaryStartChoice.Random)
            {
                if(!randomCareer)Add(StartIssueLevel.Warning,"随机职业","随机职业未开启，启程会沿用原生角色",StartSlot.Career);
                else if(Candidates(StartSlot.Career).Count==0)
                    Add(draftLevel,"随机职业","当前没有可随机的角色候选"+rejectHint+disabledNote,StartSlot.Career);
            }
            else if(!Known(StartSlot.Career,career))
                Add(draftLevel,"角色「"+career+"」","不在当前角色候选"+rejectHint+disabledNote,StartSlot.Career);
        }
        string familiar=profile.Familiar??"";
        if(familiar.Length>0)
        {
            if(familiar==OrdinaryStartChoice.Random)
            {
                if(Candidates(StartSlot.Familiar).Count==0)
                    Add(draftLevel,"随机使魔","当前没有可随机的使魔候选"+rejectHint+disabledNote,StartSlot.Familiar);
            }
            else if(!Known(StartSlot.Familiar,familiar))
                Add(draftLevel,"使魔「"+familiar+"」","不在当前使魔候选"+rejectHint+disabledNote,StartSlot.Familiar);
        }

        // StartProfile.Resolve reads Global for a slot only when there is no per-career entry or that entry inherits it.
        StartLoadout? FixedEntry()
        {
            if(!profile.PerRole||!careerKnown)return null;
            var entries=profile.Roles;
            if(entries==null)return null;
            foreach(var entry in entries)
                if(entry!=null&&string.Equals(entry.Role,career,StringComparison.Ordinal))return entry;
            return null;
        }
        var fixedEntry=FixedEntry();
        bool GlobalUsed(bool deck)
        {
            if(!profile.PerRole||!careerKnown)return true;
            return fixedEntry==null||(fixedEntry.Mode(deck)??"")=="inherit";
        }

        void Loadout(StartLoadout load,string? ownerId)
        {
            if(load==null)
            {
                Add(StartIssueLevel.Block,ownerId==null?"全局配置":"角色配置","缺失，保存后无法读取");
                return;
            }
            foreach(bool deck in new[]{true,false})
            {
                StartSlot slot=deck?StartSlot.Deck:StartSlot.Relics;
                string kind=deck?"卡牌":"遗物";
                bool global=ownerId==null;
                string prefix=global?kind:"按角色「"+ownerId+"」·"+kind;
                string mode=load.Mode(deck)??"";
                if(Array.IndexOf(Modes,mode)<0)
                {
                    // The saved file itself becomes unreadable for any mode outside this set, even while disabled.
                    Add(StartIssueLevel.Block,prefix,"来源「"+(mode.Length==0?"空":mode)+"」无效，应为沿用备战、继承全局、明确清空或替换",
                        slot,ownerId);
                    continue;
                }
                var items=load.Items(deck);
                if(items==null)
                {
                    // The stored file is rejected by ConfiguredStartFile.Read when a list is missing.
                    Add(StartIssueLevel.Block,prefix,"清单缺失，保存后无法读取",slot,ownerId);
                    continue;
                }
                if(global&&mode=="inherit")
                {
                    // Global has nothing above it to inherit; treat it like an unreadable scheme for this slot.
                    Add(StartIssueLevel.Block,prefix,"全局配置不能继承全局",slot,ownerId);
                    continue;
                }
                // A per-career entry overrides Global for a slot unless it inherits; an unknown career may still land on Global.
                bool applied=global?GlobalUsed(deck):profile.PerRole&&(!careerKnown||string.Equals(ownerId,career,StringComparison.Ordinal));
                StartIssueLevel level=profile.Enabled&&equipment&&applied?StartIssueLevel.Block:StartIssueLevel.Warning;
                string note=!profile.Enabled?"；当前方案未启用，启程不会使用":
                    !equipment?"；未开启开局编辑，启程不会使用":
                    global&&!applied?"；被角色配置覆盖，启程不会使用":
                    !global&&!profile.PerRole?"；按角色配置未启用，暂不生效":
                    !global&&!applied?"；当前角色不使用该条目":"";
                if(mode!="replace")continue;
                if(items.Count>MaxItems)
                    Add(level,prefix,"已选 "+items.Count+" 项，超过 "+MaxItems+" 项上限"+note,slot,ownerId);
                foreach(var raw in items)
                    if(string.IsNullOrEmpty(raw)||!Known(slot,raw))
                        Add(level,prefix+"「"+(string.IsNullOrEmpty(raw)?"空":raw)+"」","不在当前"+kind+"候选"+note,slot,ownerId);
            }
        }
        Loadout(profile.Global,null);
        var seen=new HashSet<string>(StringComparer.Ordinal);
        var roles=profile.Roles;
        if(roles==null)Add(StartIssueLevel.Block,"按角色配置","缺失，保存后无法读取");
        else
            foreach(var entry in roles)
            {
                if(entry==null)
                {
                    Add(StartIssueLevel.Block,"按角色配置","条目为空，保存后无法读取");
                    continue;
                }
                string id=entry.Role??"";
                string? owner=string.IsNullOrWhiteSpace(id)?null:id;
                if(owner==null)Add(StartIssueLevel.Block,"按角色配置","缺少角色 ID，保存后无法读取");
                else
                {
                    if(!seen.Add(owner))Add(StartIssueLevel.Block,"角色配置「"+owner+"」","重复，保存后无法读取");
                    if(!Known(StartSlot.Career,owner))
                        Add(StartIssueLevel.Warning,"角色配置「"+owner+"」","不在当前角色候选，仅在启程匹配该角色时生效",StartSlot.Career,owner);
                }
                Loadout(entry,owner);
            }
        return issues.Count==0?Empty:new OrdinaryStartValidation(issues);
    }
    /// <summary>Short Chinese summary for the panel notice: blocking items first, then advisory notes.</summary>
    internal string Detail()
    {
        if(Issues.Count==0)return "";
        var blocks=Issues.Where(i=>i.Level==StartIssueLevel.Block).ToArray();
        var warnings=Issues.Where(i=>i.Level==StartIssueLevel.Warning).ToArray();
        var parts=new List<string>();
        if(blocks.Length>0)parts.Add("暂不能启程："+Summarize(blocks,4));
        if(warnings.Length>0)parts.Add((blocks.Length>0?"另有提示：":"提示：")+Summarize(warnings,3));
        return string.Join(" ",parts);
    }
    private static string Summarize(IReadOnlyList<StartIssue> issues,int limit)
    {
        string text=string.Join("；",issues.Take(limit).Select(i=>i.Detail));
        if(issues.Count>limit)text+="（共 "+issues.Count+" 项）";
        return text+"。";
    }
}
