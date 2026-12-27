using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;

namespace Aura.Core.Content.Catalog;

/// <summary>Native fields only. A frozen card or replay stores its picture once and never re-reads the viewer's skin.</summary>
internal static class RoleArtwork
{
    internal static string Field(ResourceUse use)=>use switch
    {
        ResourceUse.Avatar=>"Avatar",
        ResourceUse.ChoiceIcon or ResourceUse.FamiliarAvatar=>"ChoiceIcon",
        ResourceUse.FamiliarPortrait=>"CareerImage",
        ResourceUse.DialoguePortrait=>"Dialogue",
        ResourceUse.CareerPortrait=>"CareerImage",
        ResourceUse.ArchivePortrait=>"ArchivePortrait",
        ResourceUse.CharacterPortrait or ResourceUse.BattlePortrait=>"Character",
        _=>throw new ArgumentOutOfRangeException(nameof(use))
    };

    private static string? Value(IDictionary<string,string>? row,string key)=>
        row!=null&&row.TryGetValue(key,out var value)&&!string.IsNullOrWhiteSpace(value)?value:null;

    // The role card has its own historical fallbacks. Never use them to fill an archive slot or a portrait setting.
    internal static string Card(IDictionary<string,string> career,IDictionary<string,string>? profile)=>
        Value(career,Field(ResourceUse.CareerPortrait))??Value(career,Field(ResourceUse.CharacterPortrait))??
        Value(profile,"CharacterImage")??Value(career,Field(ResourceUse.Avatar))??Value(career,Field(ResourceUse.ChoiceIcon))??"";

    internal static string Snapshot(IDictionary<string,string>? current,IDictionary<string,string>? original)
    {
        string? Read(ResourceUse use)=>Value(current,Field(use))??Value(original,Field(use));
        return Read(ResourceUse.CareerPortrait)??Read(ResourceUse.Avatar)??Read(ResourceUse.ChoiceIcon)??"";
    }
}
