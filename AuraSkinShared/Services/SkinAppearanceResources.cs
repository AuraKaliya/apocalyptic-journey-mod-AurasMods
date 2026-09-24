using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using AuraShared.Core;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Infrastructure;
using AuraSkin.Shared.Models;
using UnityEngine;
using Witch.Core;

namespace AuraSkin.Shared.Services;

public sealed class SkinAnimationFrameSource
{
    public string ResourcePath { get; internal set; } = "";
    public string ConfigurationJson { get; internal set; } = "";
    public string QualifiedSkinId { get; internal set; } = "";
    public string ContentHash { get; internal set; } = "";
    public string PortraitResourcePath { get; internal set; } = "";
}

/// <summary>Owns only private appearance addresses; never redirects a native career path.</summary>
public static class SkinAppearanceResources
{
    private const string Prefix = "AuraSkin/Appearance/";
    private const string CacheOwner = "AuraSkinShared";
    private static readonly ConditionalWeakTable<Sprite[], SkinAnimationFrameSource> FrameSources = new();
    private static readonly Dictionary<string, SkinDefinition> RootSkins = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Roots = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, SkinAssets> NativeAssets = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] Fields = { "CareerImage", "Avatar", "Character", "DollIcon", "ChoiceIcon", "Animation" };

    internal static void Reload()
    {
        var redirects = AuraSharedReflection.GetStaticMemberValue(typeof(ResourceLoader), "redirectedPaths") as IDictionary<string, string>;
        foreach (var pair in Aliases)
            if (redirects != null && redirects.TryGetValue(pair.Key, out var current) && current == pair.Value) redirects.Remove(pair.Key);
        Aliases.Clear();
        Roots.Clear();
        RootSkins.Clear();
        NativeAssets.Clear();
        AuraSharedResourceCache.ClearCategory(CacheOwner, "Skin");
    }

    internal static void RefreshNativeSkins()
    {
        foreach (var id in SkinCharacterRegistry.GroupedCareerIds())
        {
            if (!CareerConfigApi.TryCreate(id, out var career, false) || career == null) continue;
            var owner = CareerConfigApi.Owner(id);
            if (string.IsNullOrWhiteSpace(owner)) continue;
            var assets = ReadAssets(career);
            NativeAssets[id] = assets;
            var name = career.data.Localize("Name");
            var title = career.data.Localize("Title");
            SkinRegistry.RegisterNative(new SkinDefinition
            {
                OwnerModId = owner, SkinId = "native", TargetCareerId = id,
                NativeAppearance = true, Name = string.IsNullOrWhiteSpace(title) ? name : name + " · " + title,
                Author = owner == "BaseGame" ? "游戏原生" : owner, Assets = assets, PreviewPath = assets.CareerImage,
                ContentHash = Hash(typeof(DataConfig).Assembly.ManifestModule.ModuleVersionId + "|" + string.Join("|", Fields.Select(assets.Get))),
                PackageId = owner + ".NativeAppearances", PackageVersion = 1
            });
        }
    }

    public static string AssetPath(SkinDefinition skin, string field)
    {
        var configured = skin.Assets.Get(field);
        if (!string.IsNullOrWhiteSpace(configured)) return skin.NativeAppearance ? configured : SkinPaths.ToRawResourcePath(configured);
        return Native(skin.TargetCareerId).Get(field);
    }

    public static string PreviewPath(SkinDefinition skin) => string.IsNullOrWhiteSpace(skin.PreviewPath)
        ? AssetPath(skin, "CareerImage")
        : skin.NativeAppearance ? skin.PreviewPath : SkinPaths.ToRawResourcePath(skin.PreviewPath);

    public static string AnimationRoot(SkinDefinition skin)
    {
        var identity = skin.QualifiedSkinId + "|" + skin.ContentHash;
        if (Roots.TryGetValue(identity, out var cached)) return cached;
        var selected = AssetPath(skin, "Animation").TrimEnd('/', '\\');
        var basis = Native(skin.TargetCareerId).Animation.TrimEnd('/', '\\');
        if (selected.Length == 0) return "";
        var idle = HasFrames(selected + "/Idle") ? selected + "/Idle" : HasFrames(basis + "/Idle") ? basis + "/Idle" : "";
        if (idle.Length == 0)
        {
            SkinLog.Warn("Selected skin has no usable Idle animation: " + skin.QualifiedSkinId);
            Roots[identity] = "";
            return "";
        }
        var root = Prefix + Hash(identity + "|" + selected + "|" + basis);
        foreach (var state in Enum.GetNames(typeof(IStatusManager.AnimatedState)))
        {
            var path = HasFrames(selected + "/" + state) ? selected + "/" + state
                : HasFrames(basis + "/" + state) ? basis + "/" + state : idle;
            var alias = root + "/" + state;
            ResourceLoader.RedirectPath(alias, path);
            Aliases[alias] = path;
        }
        RootSkins[root] = skin;
        Roots[identity] = root;
        return root;
    }

    /// <summary>Record resolved resources, never the session's private address.</summary>
    public static string ResolveAnimationPath(string path) => Aliases.TryGetValue((path ?? "").Replace('\\', '/'), out var resolved) ? resolved : path ?? "";

    public static Sprite[] LoadAnimationFrames(string path)
    {
        var normalized = path.Replace('\\', '/');
        var resource = ResolveAnimationPath(normalized);
        var frames = normalized.StartsWith(Prefix, StringComparison.Ordinal)
            ? AuraSharedResourceCache.LoadAll<Sprite>(CacheOwner, resource, "Skin", SkinLog.Warn).ToArray()
            : ResourceLoader.LoadAll<Sprite>(path) ?? Array.Empty<Sprite>();
        if (frames.Length > 0)
        {
            var separator = normalized.LastIndexOf('/');
            var root = separator < 0 ? normalized : normalized.Substring(0, separator);
            RootSkins.TryGetValue(root, out var skin);
            var config = AuraSharedResourceCache.Load<TextAsset>(CacheOwner, resource + "/config", true, "Skin", SkinLog.Warn);
            FrameSources.Remove(frames);
            FrameSources.Add(frames, new SkinAnimationFrameSource
            {
                ResourcePath = resource, ConfigurationJson = config?.text ?? "",
                QualifiedSkinId = skin?.QualifiedSkinId ?? "", ContentHash = skin?.ContentHash ?? "",
                PortraitResourcePath = skin == null ? "" : AssetPath(skin, "CareerImage")
            });
        }
        return frames;
    }

    /// <summary>The source of already bound frames, independent of pending selection changes.</summary>
    public static SkinAnimationFrameSource? DescribeFrames(Sprite[]? frames)
        => frames != null && FrameSources.TryGetValue(frames, out var source) ? source : null;

    private static bool HasFrames(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith("/", StringComparison.Ordinal)) return false;
        if (path.StartsWith("Raw:", StringComparison.OrdinalIgnoreCase))
        {
            var directory = path.Substring(4);
            return Directory.Exists(directory) && Directory.EnumerateFiles(directory)
                .Any(file => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase));
        }
        return AuraSharedResourceCache.LoadAll<Sprite>(CacheOwner, path, "Skin", SkinLog.Warn).Length > 0;
    }

    private static SkinAssets Native(string careerId)
    {
        if (NativeAssets.TryGetValue(careerId, out var assets)) return assets;
        if (!CareerConfigApi.TryCreate(careerId, out var career, false) || career == null) return new SkinAssets();
        return NativeAssets[careerId] = ReadAssets(career);
    }

    private static SkinAssets ReadAssets(DataConfig career) => new()
    {
        CareerImage = Read(career, "CareerImage"), Avatar = Read(career, "Avatar"), Character = Read(career, "Character"),
        DollIcon = Read(career, "DollIcon"), ChoiceIcon = Read(career, "ChoiceIcon"), Animation = Read(career, "Animation")
    };
    private static string Read(DataConfig career, string field) => career.data.TryGetValue(field, out var path) ? path ?? "" : "";
    private static string Hash(string text)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
    }
}
