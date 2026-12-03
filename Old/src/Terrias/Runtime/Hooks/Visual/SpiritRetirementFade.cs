using Terrias.Dll.GameApi;
using UnityEngine;

namespace Terrias.Dll.Hooks.Visual;

/// <summary>Owns a frozen dying Spirit proxy after its gameplay actor has been retired.</summary>
internal sealed class SpiritRetirementFade : MonoBehaviour
{
    private const float Duration = .35f;
    private SpriteRenderer? output;
    private Material? ownedMaterial;
    private Color originalColor;
    private float started;

    public void Begin()
    {
        output = GetComponent<SpriteRenderer>();
        if (output == null || output.sprite == null)
        {
            Destroy(gameObject);
            return;
        }
        // Do not retain a material lease belonging to the soon-to-be-destroyed actor.
        if (output.sharedMaterial != null)
        {
            ownedMaterial = new Material(output.sharedMaterial);
            output.sharedMaterial = ownedMaterial;
        }
        originalColor = output.color;
        started = Time.unscaledTime;
    }

    private void Update()
    {
        if (output == null || !BattleLifecycleApi.AcceptsCompanionContinuation)
        {
            Destroy(gameObject);
            return;
        }
        var progress = Mathf.Clamp01((Time.unscaledTime - started) / Duration);
        output.color = new Color(originalColor.r, originalColor.g, originalColor.b, originalColor.a * (1 - progress));
        if (progress >= 1) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (ownedMaterial != null) Destroy(ownedMaterial);
    }
}
