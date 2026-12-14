#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

/// <summary>Borrowed game assets. Only the host owns the object and its Addressables handles.
/// The path lookup is stable, but the host may change its redirects at any time.</summary>
internal static class NativeMediaSource
{
    private const string ScoreAddress="game:music/";
    private const string ScoreFolder="Configs/Musics/";
    private const string ResourcesRoot="Assets/Resources/";
    private const string GameRoot="Assets/GameResources/";
    private static readonly Func<string,string>? Redirect=BindRedirect();

    private static Func<string,string>? BindRedirect()
    {
        var method=typeof(ResourceLoader).GetMethod("GetRedirectedPath",BindingFlags.NonPublic|BindingFlags.Static,
            null,new[]{typeof(string)},null);
        return method==null?null:(Func<string,string>)method.CreateDelegate(typeof(Func<string,string>));
    }

    // ResourceLoader.Load resolves redirects before stripping these two aliases. A file extension,
    // Raw: path or Mods/ prefix would select CustomLoad, whose objects are not borrowed game assets.
    internal static bool TryCanonical(string? key,out string path)
    {
        path="";
        if(string.IsNullOrWhiteSpace(key)||key.Length>512||key!=key.Trim()||Redirect==null)return false;
        for(int i=0,start=0;i<=key.Length;i++)
        {
            if(i<key.Length&&key[i]!='/')
            {
                if(key[i]=='\\'||key[i]==':'||char.IsControl(key[i]))return false;
                continue;
            }
            int length=i-start;
            if(length==0||char.IsWhiteSpace(key[start])||char.IsWhiteSpace(key[i-1])||
               length==1&&key[start]=='.'||length==2&&key[start]=='.'&&key[start+1]=='.')return false;
            start=i+1;
        }
        string normalized=key;
        if(normalized.StartsWith(ResourcesRoot,StringComparison.Ordinal))normalized=normalized.Substring(ResourcesRoot.Length);
        if(normalized.StartsWith(GameRoot,StringComparison.Ordinal))normalized=normalized.Substring(GameRoot.Length);
        if(normalized.StartsWith("Assets/",StringComparison.OrdinalIgnoreCase)||
           normalized.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase)||Path.HasExtension(normalized))return false;
        try
        {
            if(Redirect(key)!=key||normalized!=key&&Redirect(normalized)!=normalized)return false;
        }
        catch(Exception) { return false; }
        path=normalized;
        return true;
    }

    internal static bool Unredirected(string path)=>Redirect!=null&&Redirect(path)==path;
    internal static bool Canonical(string? key)=>TryCanonical(key,out _);
    internal static Sprite? Sprite(string key)=>TryCanonical(key,out var path)?ResourceLoader.Load<Sprite>(path):null;
    internal static Texture2D? Texture(string key)=>TryCanonical(key,out var path)?ResourceLoader.Load<Texture2D>(path):null;
    internal static AudioClip? Clip(string key)=>TryCanonical(key,out var path)?ResourceLoader.Load<AudioClip>(path):null;

    internal static string MusicPath(string list)=>ScoreFolder+list;
    internal static bool MusicKey(string? value,out string path,out int index)
    {
        path="";index=-1;
        if(value==null||!value.StartsWith(ScoreAddress,StringComparison.Ordinal))return false;
        int split=value.IndexOf('/',ScoreAddress.Length);
        if(split<=ScoreAddress.Length||!int.TryParse(value.Substring(split+1),NumberStyles.None,CultureInfo.InvariantCulture,out int track))return false;
        string list=value.Substring(ScoreAddress.Length,split-ScoreAddress.Length);
        try { if(PresentationAssets.NativeMusic(list,track)!=value||list!=list.Trim()||Path.HasExtension(list))return false; }
        catch(ArgumentException) { return false; }
        path=MusicPath(list);index=track;return true;
    }

    internal static List<AudioClip>? MusicList(string key)
    {
        if(!TryCanonical(key,out var path)||!path.StartsWith(ScoreFolder,StringComparison.Ordinal))return null;
        var music=ResourceLoader.Load<BGMList>(path);
        return music!=null?music.list:null;
    }

    internal static AudioClip? MusicClip(string path,int index)
    {
        if(index<0)return null;
        var list=MusicList(path);
        return list!=null&&index<list.Count?list[index]:null;
    }

    internal static AudioType TypeFor(string path)=>Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".wav"=>AudioType.WAV,
        ".ogg"=>AudioType.OGGVORBIS,
        ".mp3"=>AudioType.MPEG,
        ".aif" or ".aiff"=>AudioType.AIFF,
        _=>AudioType.UNKNOWN
    };
}
