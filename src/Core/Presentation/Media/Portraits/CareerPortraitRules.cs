using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    internal sealed class PortraitRule
    {
        internal readonly SessionAccess Owner;
        internal readonly CareerPortraitDefinition Spec;
        internal readonly Revision Revision;

        internal PortraitRule(SessionAccess owner, CareerPortraitDefinition spec, long revision)
        {
            Owner = owner;
            Spec = spec;
            Revision = new Revision(revision);
        }

        internal bool Matches(CareerPortraitDefinition other) =>
            Spec.Mode == other.Mode && Spec.Model.Equals(other.Model) && Spec.Poster.Equals(other.Poster)
            && Nullable.Equals(Spec.Layout, other.Layout) && Spec.CreateGaze == other.CreateGaze;
    }

    private readonly Dictionary<(string Career, string? Skin), PortraitRule> portraits = new();
    private long portraitRevision;

    private enum PortraitSource { Missing, Poster, Model }

    // The poster supplies the reference canvas for the live model. A missing model may fall back to the
    // poster alone. A missing poster must leave the native image in place, even if the model is available.
    private static PortraitSource SourceFor(ResourceCatalog catalog, CareerPortraitDefinition spec,
        ResourceUse posterUse=ResourceUse.CareerPortrait)
    {
        bool Active(PublishedResourceRef file, ResourceKind kind, ResourceUse use)
        {
            var release = catalog.Active(file.Id);
            return release.IsSuccess && release.Value.Identity.Equals(file) && release.Value.Descriptor.Kind == kind &&
                release.Value.Descriptor.HasUsage(use, spec.Career);
        }
        if (!Active(spec.Poster, ResourceKind.Image, posterUse)) return PortraitSource.Missing;
        return Active(spec.Model, ResourceKind.Other, ResourceUse.DynamicPortrait) ? PortraitSource.Model : PortraitSource.Poster;
    }

    // Per-frame guards already compare the resource revision. Do not open or hash files on each frame.
    internal bool Registered(PortraitRule rule) => rule.Owner.IsActive &&
        portraits.TryGetValue((rule.Spec.Career, rule.Spec.Skin), out var current) && current == rule;

    internal PortraitRule? PortraitFor(string career, string? skin) => PortraitFor(career,skin,out _);

    private PortraitRule? PortraitFor(string career, string? skin, out bool animated)
    {
        animated = false;
        if (!portraits.TryGetValue((career, skin), out var rule) || !rule.Owner.IsActive ||
            rule.Spec.Mode != PortraitMode.Live2D) return null;
        var source = SourceFor(content.ResourceStore, rule.Spec);
        animated = source == PortraitSource.Model;
        return source == PortraitSource.Missing ? null : rule;
    }

    private Result<Revision> RegisterPortrait(SessionAccess who, CareerPortraitDefinition spec, Revision? expected)
    {
        var permission = who.CheckControl();
        if (!permission.IsSuccess) return Result<Revision>.Failure(permission.Error);
        bool Own(PublishedResourceRef file) => Pinned(file) && file.Id.Provider.Equals(who.Provider);
        if (spec == null || !Name(spec.Career, 160) || spec.Career.Contains("*") ||
            spec.Skin == null && !spec.Career.StartsWith(who.Provider.Value + "_", StringComparison.OrdinalIgnoreCase) ||
            spec.Skin != null && (!Name(spec.Skin) || !ResourceId.TryParse(spec.Skin, out var skin) || !skin.Provider.Equals(who.Provider)) ||
            spec.Mode switch
            {
                PortraitMode.Live2D => !Own(spec.Model) || !Own(spec.Poster) || spec.Layout is {} layout && !Own(layout),
                PortraitMode.Image => !spec.Model.Equals(default) || !spec.Poster.Equals(default) || spec.Layout != null || spec.CreateGaze != null,
                _ => true
            })
            return Fail<Revision>(CoreErrorCode.InvalidInput, "备战立绘的职业、皮肤或本模块资源身份无效。");

        if (spec.Mode == PortraitMode.Live2D && SourceFor(content.ResourceStore, spec) != PortraitSource.Model)
            return Fail<Revision>(CoreErrorCode.SourceUnavailable, "动态立绘的模型或海报未登记给此职业，或版本已变更。");
        var key = (spec.Career, spec.Skin);
        portraits.TryGetValue(key, out var old);
        if (expected.HasValue && (old == null || old.Owner != who))
            return Fail<Revision>(CoreErrorCode.NotAuthorized, "本模块没有原立绘声明。");
        if (expected.HasValue && !old!.Revision.Equals(expected.Value))
            return Fail<Revision>(CoreErrorCode.StaleRevision, "备战立绘已更新。");
        if (old != null && old.Owner == who && old.Matches(spec)) return Result<Revision>.Success(old.Revision);
        if (old != null && !expected.HasValue)
            return Fail<Revision>(CoreErrorCode.Conflict, "该职业和皮肤已有备战立绘声明。");

        var rule = portraits[key] = new PortraitRule(who, spec, ++portraitRevision);
        if (old == null) who.OnClose(() => RemovePortrait(who, key));
        optionsCache.Clear();
        signals?.RefreshBindings(MediaRefresh.Roles);
        return Result<Revision>.Success(rule.Revision);
    }

    private void RemovePortrait(SessionAccess who, (string, string?) key)
    {
        if (!portraits.TryGetValue(key, out var rule) || rule.Owner != who) return;
        portraits.Remove(key);
        optionsCache.Clear();
        signals?.RefreshBindings(MediaRefresh.Roles);
    }

    private sealed partial class Api : ICareerPortraitApi
    {
        public Result<Revision> RegisterCareerPortrait(CareerPortraitDefinition definition, Revision? expected = null)
            => RegisterTheme(()=>world.RegisterPortrait(actor, definition, expected));

        public Result<Unit> WithdrawCareerPortrait(string career, string? skin, Revision expected)
        {
            var permission = actor.CheckControl();
            if (!permission.IsSuccess) return permission;
            if (!world.portraits.TryGetValue((career, skin), out var rule) || rule.Owner != actor)
                return Fail<Unit>(CoreErrorCode.NotAuthorized, "本模块没有原立绘声明。");
            if (!rule.Revision.Equals(expected)) return Fail<Unit>(CoreErrorCode.StaleRevision, "备战立绘已更新。");
            world.RemovePortrait(actor, (career, skin));
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
