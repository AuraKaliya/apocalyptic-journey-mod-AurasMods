#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Content;

/// <summary>What an asset represents, independently of its storage format, provider or display name.</summary>
public enum ResourceUse
{
    RoleSkin, CardArtwork, CardFrame, BattleMusic, CardSound, Voice, SkillScene, CardScene, MealScene, RouteStory,
    ModeCover, ModeHighlight, BattlefieldBackdrop, MapNodeArtwork, BlessingIcon, BuffIcon, EnemyDictionaryIcon,
    CardMaterial, GuiEntryIcon, Avatar, ChoiceIcon, CharacterPortrait, CareerPortrait, ArchivePortrait, BattlePortrait,
    DialoguePortrait, DynamicPortrait, SpiritAvatar, SpiritPortrait, FamiliarAvatar, FamiliarPortrait, LowHealthScene,
    CardRecreation, CardSharing, RoleAnimationFrame, RoleFrameTransition
}

/// <summary>Internal dependencies are accessed only by their owning flow. Creator is an opt-in for browsing.</summary>
public enum ResourceVisibility { Internal, Player, Creator }

/// <summary>A wildcard on an asset can supply specific subjects. A global selector cannot consume a specific asset.</summary>
public sealed class ResourceTarget : IEquatable<ResourceTarget>
{
    public ResourceUse Use { get; }
    public string Subject { get; }
    public ResourceTarget(ResourceUse use,string subject="*")
    {
        if(!Enum.IsDefined(typeof(ResourceUse),use))throw new ArgumentOutOfRangeException(nameof(use));
        if(string.IsNullOrWhiteSpace(subject)||subject.Length>200||subject.Trim()!=subject||subject.Any(char.IsControl)||
            subject!="*"&&subject.Contains("*"))throw new ArgumentException("Expected a stable subject or *.",nameof(subject));
        Use=use;
        Subject=subject;
    }
    public bool Equals(ResourceTarget? other)=>other!=null&&other.Use==Use&&other.Subject==Subject;
    public override bool Equals(object? obj)=>Equals(obj as ResourceTarget);
    public override int GetHashCode()=>((int)Use*397)^StringComparer.Ordinal.GetHashCode(Subject);

    public static ResourceTarget ForSlot(PresentationSlot slot,string subject="*")=>new(UseFor(slot),subject);
    public static ResourceUse UseFor(PresentationSlot slot)=>slot switch
    {
        PresentationSlot.RoleSkin=>ResourceUse.RoleSkin,
        PresentationSlot.CardArtwork=>ResourceUse.CardArtwork,
        PresentationSlot.CardFrame=>ResourceUse.CardFrame,
        PresentationSlot.BattleMusic=>ResourceUse.BattleMusic,
        PresentationSlot.CardSound=>ResourceUse.CardSound,
        PresentationSlot.Voice=>ResourceUse.Voice,
        PresentationSlot.SkillScene=>ResourceUse.SkillScene,
        PresentationSlot.CardScene=>ResourceUse.CardScene,
        PresentationSlot.MealScene=>ResourceUse.MealScene,
        PresentationSlot.RouteStory=>ResourceUse.RouteStory,
        PresentationSlot.ModeCover=>ResourceUse.ModeCover,
        PresentationSlot.ModeHighlight=>ResourceUse.ModeHighlight,
        PresentationSlot.BattlefieldBackdrop=>ResourceUse.BattlefieldBackdrop,
        PresentationSlot.MapNodeArtwork=>ResourceUse.MapNodeArtwork,
        PresentationSlot.BlessingIcon=>ResourceUse.BlessingIcon,
        PresentationSlot.BuffIcon=>ResourceUse.BuffIcon,
        PresentationSlot.EnemyDictionaryIcon=>ResourceUse.EnemyDictionaryIcon,
        PresentationSlot.CardMaterial=>ResourceUse.CardMaterial,
        PresentationSlot.GuiEntryIcon=>ResourceUse.GuiEntryIcon,
        PresentationSlot.LowHealthScene=>ResourceUse.LowHealthScene,
        _=>throw new ArgumentOutOfRangeException(nameof(slot))
    };

    public bool Accepts(ResourceKind kind)=>Accepts(Use,kind);
    internal static bool Accepts(ResourceUse use,ResourceKind kind)=>use switch
    {
        ResourceUse.BattleMusic or ResourceUse.CardSound or ResourceUse.Voice=>kind==ResourceKind.Audio,
        ResourceUse.SkillScene or ResourceUse.CardScene or ResourceUse.MealScene or ResourceUse.RouteStory or ResourceUse.LowHealthScene=>
            kind is ResourceKind.Image or ResourceKind.Video,
        ResourceUse.DynamicPortrait or ResourceUse.RoleFrameTransition=>kind==ResourceKind.Other,
        ResourceUse.RoleSkin or ResourceUse.CharacterPortrait or ResourceUse.CareerPortrait or ResourceUse.ArchivePortrait or
            ResourceUse.BattlePortrait or ResourceUse.DialoguePortrait or ResourceUse.SpiritPortrait or ResourceUse.FamiliarPortrait=>
            kind is ResourceKind.Skin or ResourceKind.Image,
        _=>kind==ResourceKind.Image
    };
}

public sealed class ResourceUsage : IEquatable<ResourceUsage>
{
    public ResourceTarget Target { get; }
    public ResourceUse Use=>Target.Use;
    public string Subject=>Target.Subject;
    public ResourceVisibility Visibility { get; }
    internal ResourceUsage(ResourceTarget target,ResourceVisibility visibility){Target=target;Visibility=visibility;}
    public bool Equals(ResourceUsage? other)=>other!=null&&other.Visibility==Visibility&&Target.Equals(other.Target);
    public override bool Equals(object? obj)=>Equals(obj as ResourceUsage);
    public override int GetHashCode()=>Target.GetHashCode()*397^(int)Visibility;
}

public sealed partial class ResourceDescriptor
{
    // Bounded in both registration and the room manifest decoder.
    internal const int MaximumUsages=128;
    public IReadOnlyList<ResourceUsage> Usages { get; private set; }=Array.Empty<ResourceUsage>();
    public ResourceDescriptor WithUsage(ResourceUse use,string subject="*",ResourceVisibility visibility=ResourceVisibility.Player)=>
        WithUsage(new ResourceTarget(use,subject),visibility);
    public ResourceDescriptor WithUsage(ResourceTarget target,ResourceVisibility visibility=ResourceVisibility.Player)
    {
        if(target==null||!target.Accepts(Kind)||!Enum.IsDefined(typeof(ResourceVisibility),visibility))
            throw new ArgumentException("Invalid purpose, visibility or resource format.",nameof(target));
        foreach(var item in Usages)
        {
            if(!item.Target.Equals(target))continue;
            if(item.Visibility!=visibility)throw new ArgumentException("Conflicting visibility for the same resource target.",nameof(visibility));
            return this;
        }
        if(Usages.Count>=MaximumUsages)throw new ArgumentException("Too many resource uses.",nameof(target));
        var copy=(ResourceDescriptor)MemberwiseClone();
        copy.Usages=Array.AsReadOnly(Usages.Append(new ResourceUsage(target,visibility))
            .OrderBy(x=>x.Use).ThenBy(x=>x.Subject,StringComparer.Ordinal).ToArray());
        return copy;
    }

    // A more specific declaration takes precedence, including an explicit internal exception.
    private ResourceVisibility? VisibilityFor(ResourceUse use,string subject)
    {
        ResourceVisibility? all=null;
        for(int i=0;i<Usages.Count;i++)
        {
            var item=Usages[i];
            if(item.Use!=use)continue;
            if(item.Subject==subject)return item.Visibility;
            if(item.Subject=="*")all=item.Visibility;
        }
        return all;
    }
    /// <summary>For an explicitly bound display, including a private portrait. Never use this for a player picker.</summary>
    public bool HasUsage(ResourceUse use,string subject)=>!string.IsNullOrWhiteSpace(subject)&&VisibilityFor(use,subject).HasValue;
    public bool Supports(ResourceTarget? target)=>target!=null&&VisibilityFor(target.Use,target.Subject)==ResourceVisibility.Player;
    internal bool AllowsSharing(string nativeId)=>AllowsRecreation(nativeId)&&
        VisibilityFor(ResourceUse.CardSharing,nativeId)==ResourceVisibility.Creator;
    internal bool AllowsRecreation(string nativeId)=>Kind==ResourceKind.Image&&
        VisibilityFor(ResourceUse.CardRecreation,nativeId)==ResourceVisibility.Creator;
    // A workshop-only illustration has a dedicated picker with a card/subject check. Other
    // purposes on the same image can still opt it into the general creative browser.
    public bool Creative=>Usages.Any(u=>u.Use!=ResourceUse.CardRecreation&&u.Use!=ResourceUse.CardSharing&&
        u.Visibility is ResourceVisibility.Creator or ResourceVisibility.Player);
}
