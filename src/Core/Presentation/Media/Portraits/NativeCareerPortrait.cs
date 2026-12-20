using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private readonly PortraitCache<PortraitView> portraitCache = new();

    private void CheckPortraitCache()
    {
        if (portraitCache.Value == null || !portraitCache.Value.Retainable) portraitCache.Dispose();
        else portraitCache.Invalidate(media, profile);
    }

    // Initial ShowDetail may run while Window Manager is hidden. A tab re-open doesn't replay it.
    private void ObserveCareerDetail(Transform page, DataConfig? career)
    {
        var target = page.Find("RoleBack");
        if (target == null) return;
        var observer = target.GetComponent<CareerDetailVisibility>() ?? target.gameObject.AddComponent<CareerDetailVisibility>();
        observer.Career = career;
        if (target.gameObject.activeInHierarchy) BindCareerDetail(target, career);
    }

    private void BindCareerDetail(Transform target, DataConfig? career)
    {
        if (career?.data.TryGetValue("Id", out var id) != true) return;
        // Reopening the tab can enable RoleBack without another AnimatorRole.Init call.
        var actor = target.parent?.Find("Content/RoleParent/Role")?.GetComponent<AnimatorRole>();
        if (actor != null && ReferenceEquals(actor.dataConfig, career))
            OfferRoleSkin(actor.transform, actor, career);
        if (bound.TryGetValue((target.GetInstanceID(), PresentationSlot.RoleSkin), out var old) &&
            ReferenceEquals(old.Definition, career) && old.CareerDetail && scopes.IsLive(old.Scope) && old.Scope.Equals(media.NativeScope())) return;
        Bind(target, null, career, id, PresentationSlot.RoleSkin, careerDetail: true);
    }

    internal static void DetailVisible(Transform target, DataConfig career)
        => Guard(h => h.BindCareerDetail(target, career));

    internal static void DetailHidden(Transform target)
        => Guard(h => h.BeforeVisual(target, PresentationSlot.RoleSkin));

    private bool ShowPortrait(Binding binding, MediaService.PortraitRule rule, bool animated, string? fallbackFrom = null)
    {
        if (!owner.HasLocalPlayer || profile != owner.LocalPlayer.Id)
        {
            RefreshBindings(MediaRefresh.Roles);
            return false;
        }
        var image = binding.Node.GetComponent<Image>();
        if (image == null || !image.enabled) return false;
        var revision = media.SceneryResourceRevision;
        var spec = rule.Spec;
        void Warn(string stage, Exception error) => Diag.For(log, "presentation.portrait-unavailable")?.Write(
            ("provider", rule.Owner.Provider.Value), ("career", binding.Subject), ("skin", spec.Skin ?? "default"),
            ("scope", binding.Scope.InstanceId), ("model", spec.Model.Id), ("revision", rule.Revision),
            ("stage", stage), ("reason", error.GetBaseException()));
        bool Current(bool handover)
        {
            if (current != this || !owner.HasLocalPlayer || profile != owner.LocalPlayer.Id ||
                !scopes.IsLive(binding.Scope) || revision != media.SceneryResourceRevision ||
                !bound.TryGetValue(binding.Key, out var active) || active != binding ||
                !media.Registered(rule)) return false;
            if (!handover || media.TryOn(binding.Scope, new CharacterAppearance(binding.Subject,
                ResourceUse.CareerPortrait, AppearanceMotion.Live2D),binding.Trial).Choices
                .FirstOrDefault()?.Id == (fallbackFrom ?? spec.Skin)) return true;
            RefreshBindings(MediaRefresh.Roles);
            return false;
        }
        bool reused = true;
        void Actual(string detail)
        {
            if (binding.Trial == null) media.Actual(binding.Scope, binding.Slot, binding.Subject, detail);
            Diag.For(log, "presentation.portrait-ready")?.Write(("provider", rule.Owner.Provider.Value),
                ("scope", binding.Scope.InstanceId), ("career", binding.Subject), ("skin", spec.Skin ?? "default"),
                ("revision", rule.Revision), ("resource", detail), ("cached", reused));
        }

        try
        {
            CheckPortraitCache();
            if (portraitCache.Value is {} cached && cached.Animated != animated) portraitCache.Dispose();
            var view = portraitCache.Acquire(image.GetInstanceID(), binding.Scope, profile, rule, revision, () =>
            {
                reused = false;
                var files = media.LoadPortrait(spec, error => Warn("Layout", error));
                return PortraitView.Create(image, files, rule, revision);
            });
            view.Show(Current, Warn, Actual);
            binding.Portrait = view;
            binding.Restore = () => { if (view != null) view.Hide(); };
            return true;
        }
        catch (Exception e)
        {
            portraitCache.Dispose();
            Warn(reused ? "Resume" : "Poster", e);
            return false;
        }
    }
}

internal sealed class CareerDetailVisibility : MonoBehaviour
{
    internal DataConfig? Career;
    private void OnEnable()
    {
        if (Career != null) NativeMediaSignals.DetailVisible(transform, Career);
    }
    private void OnDisable() => NativeMediaSignals.DetailHidden(transform);
}
