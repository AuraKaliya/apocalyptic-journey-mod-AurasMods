using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Replay.Contract;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aura.Core.Replay.Native;

internal sealed class ReplayHandProjection : IDisposable
{
    private readonly GameObject root;
    private readonly RectTransform canvas;
    private readonly Vector2 recordedResolution;
    private readonly IReadOnlyDictionary<string, ReplayCardDescriptor> descriptors;
    private readonly ReplayUiTemplateCache templates;
    private readonly Dictionary<string, GameObject> cardsById = new(StringComparer.Ordinal);
    private HashSet<string> visibleHandIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> movingSources = new(StringComparer.Ordinal);
    private string stateHash = "";

    internal ReplayHandProjection(
        Transform parent, RectTransform canvas, Vector2 recordedResolution,
        IReadOnlyDictionary<string, ReplayCardDescriptor> descriptors,
        ReplayUiTemplateCache templates,
        bool visible)
    {
        this.descriptors = descriptors;
        this.templates = templates;
        this.canvas = canvas;
        this.recordedResolution = recordedResolution;
        root = parent.gameObject;
        root.SetActive(visible);
    }

    internal void SetMovingSources(IEnumerable<string> sources)
    {
        movingSources.Clear();
        foreach (var source in sources) movingSources.Add(source);
        foreach (var pair in cardsById)
        {
            var show = visibleHandIds.Contains(pair.Key) && !movingSources.Contains(pair.Key);
            if (pair.Value.activeSelf != show) pair.Value.SetActive(show);
        }
    }

    internal void Apply(string perspectivePlayerId, IReadOnlyList<ReplayVisibleCardState> cards)
    {
        var hand = (cards ?? Array.Empty<ReplayVisibleCardState>())
            .Where(item => string.Equals(item.Zone, "Hand", StringComparison.OrdinalIgnoreCase)
                           && !string.IsNullOrWhiteSpace(perspectivePlayerId)
                           && string.Equals(item.OwnerPlayerId, perspectivePlayerId, StringComparison.Ordinal))
            .OrderBy(item => item.Order)
            .ThenBy(item => item.CardInstanceId, StringComparer.Ordinal)
            .ToList();
        // Partial placement evidence cannot stand in for a hand or invalidate the entire battle scene.
        if(hand.Any(c=>!c.HasMeasuredLayout||string.IsNullOrEmpty(c.CardInstanceId)||!descriptors.ContainsKey(c.DescriptorId??"")))hand.Clear();
        var nextHash = ReplayCanonicalJson.Sha256(hand);
        if (string.Equals(nextHash, stateHash, StringComparison.Ordinal)) return;
        try
        {
            ApplyHand(hand);
            stateHash = nextHash;
        }
        catch
        {
            ClearCards();
            throw;
        }
    }

    private void ApplyHand(IReadOnlyList<ReplayVisibleCardState> hand)
    {
        var activeIds = hand.Select(item => item.CardInstanceId).ToHashSet(StringComparer.Ordinal);
        visibleHandIds = activeIds;
        foreach (var pair in cardsById) pair.Value.SetActive(activeIds.Contains(pair.Key));
        for (var index = 0; index < hand.Count; index++)
        {
            var value = hand[index];
            if (!value.HasMeasuredLayout)
                throw new InvalidOperationException("Replay hand card has no measured layout: " + value.CardInstanceId);
            descriptors.TryGetValue(value.DescriptorId ?? "", out var descriptor);
            if (descriptor == null)
                throw new InvalidOperationException("Replay hand card descriptor is missing: " + value.DescriptorId);
            if (!cardsById.TryGetValue(value.CardInstanceId, out var card))
            {
                card = ReplayUi.CreateCard(
                    root.transform,
                    value,
                    descriptor,
                    new Vector2(
                        ReplayPresentationPrimitives.FromQ16(value.CanvasSize.X),
                        ReplayPresentationPrimitives.FromQ16(value.CanvasSize.Y)),
                    templates.CardTemplate);
                cardsById[value.CardInstanceId] = card;
            }
            else ReplayUi.UpdateCard(card, value, descriptor);
            var rect = card.GetComponent<RectTransform>();
            ReplayCanvasSpace.Apply(rect, canvas, recordedResolution, new Vector2(
                ReplayPresentationPrimitives.FromQ16(value.CanvasPosition.X),
                ReplayPresentationPrimitives.FromQ16(value.CanvasPosition.Y)), new Vector2(
                ReplayPresentationPrimitives.FromQ16(value.CanvasSize.X),
                ReplayPresentationPrimitives.FromQ16(value.CanvasSize.Y)),
                ReplayPresentationPrimitives.Vector(value.LocalScale),
                ReplayPresentationPrimitives.FromQ16(value.RotationZQ16));
            card.transform.SetSiblingIndex(index);
            card.SetActive(!movingSources.Contains(value.CardInstanceId));
        }
    }

    internal void SetVisible(bool visible) => root.SetActive(visible);

    private void ClearCards()
    {
        foreach (var value in cardsById.Values)
            if (value != null) ReplayNativeResources.Retire(value);
        cardsById.Clear();
        visibleHandIds.Clear();
        stateHash = "";
    }
    public void Dispose()
    {
        ClearCards();
        if (root != null) root.SetActive(false);
    }
}
