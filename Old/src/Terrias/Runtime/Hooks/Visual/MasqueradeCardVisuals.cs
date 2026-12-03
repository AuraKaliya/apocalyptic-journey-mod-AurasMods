namespace Terrias.Dll.Hooks.Visual;

public static class MasqueradeCardVisuals
{
    public static void OnTransformed(CardItem card)
    {
        // Native mesh styling enables enchantment markers but has no absent-tag branch.
        if (card == null) return;
        var marker = card.transform.Find("Front/Icons/Ench");
        if (marker != null) marker.gameObject.SetActive(false);
    }
}
