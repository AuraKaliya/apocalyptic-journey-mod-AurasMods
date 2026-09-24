using System;
using System.Collections.Generic;
using AuraSkin.Shared.GameApi;
using UnityEngine;

// Narrow host fixtures model the matched native method boundaries. Unity objects,
// production skin code, Harmony patches and resource cache execute unchanged.
public class AnimatorRole : MonoBehaviour
{
    protected int animaIndex;
    private object roleConfig;
    public float animationPerFrame;
    public float animationTimeCounter;
    public DataConfig dataConfig;
    public string InstanceId;
    public void Init(DataConfig fromData, string instanceId, bool needDialogueBox = true, bool yoff = false)
        => FixtureRougamo_Init(fromData, instanceId, needDialogueBox, yoff);
    private void FixtureRougamo_Init(DataConfig fromData, string instanceId, bool needDialogueBox, bool yoff)
    {
        dataConfig = fromData; InstanceId = instanceId;
        if (fromData.data.ContainsKey("Throw")) throw new InvalidOperationException("fixture init failure");
        GetComponent<SpriteRenderer>().sprite = ResourceLoader.LoadAll<Sprite>(fromData.data["Animation"] + "/Idle")[0];
    }
}

namespace Witch
{
    public class MapRole : AnimatorRole
    {
        public void Init(int index, DataConfig fromData, string instanceId, bool needDialogueBox = true)
            => FixtureRougamo_Init(index, fromData, instanceId, needDialogueBox);
        private void FixtureRougamo_Init(int index, DataConfig fromData, string instanceId, bool needDialogueBox)
        {
            dataConfig = fromData; InstanceId = instanceId;
            GetComponent<SpriteRenderer>().sprite = ResourceLoader.LoadAll<Sprite>(fromData.data["Animation"] + "/Idle")[0];
        }
    }
    public class SceneRole : AnimatorRole
    {
        public void Init(int index, DataConfig fromData, string instanceId, bool needDialogueBox = true)
            => FixtureRougamo_Init(index, fromData, instanceId, needDialogueBox);
        private void FixtureRougamo_Init(int index, DataConfig fromData, string instanceId, bool needDialogueBox)
        {
            dataConfig = fromData; InstanceId = instanceId;
            GetComponent<SpriteRenderer>().sprite = ResourceLoader.LoadAll<Sprite>(fromData.data["Animation"] + "/Idle")[0];
        }
    }
}
namespace Witch.UI.Window
{
    public class GameEntryUI : MonoBehaviour
    {
        public Transform careerChoiceParent;
        public static DataConfig career;
        public List<ShowCareer> showCareers = new();
    }
    public class ShowCareer : MonoBehaviour { public DataConfig dataConfig; }
}

public abstract class FightObject : MonoBehaviour
{
    public string Id;
    public string InstanceId;
    public StatusManager Status;
    public abstract string AnimationLocation { get; }
    public Dictionary<IStatusManager.AnimatedState, Sprite[]> AnimatedStateSprites = new();
}
public class FightPlayer : FightObject
{
    public override string AnimationLocation => CareerConfigApi.Careers[Id].data["Animation"];
}
public class OtherPlayer : FightObject
{
    public override string AnimationLocation => CareerConfigApi.Careers[Id].data["Animation"];
}
public class StatusManager : MonoBehaviour
{
    public FightObject fatherObject;
    public void ResetAnimator(bool replaceImmediate = true) => InitAnimator(replaceImmediate);
    public Sprite InitAnimator(bool replaceImmediate = true) => FixtureRougamo_InitAnimator(replaceImmediate);
    private Sprite FixtureRougamo_InitAnimator(bool replaceImmediate)
    {
        fatherObject.AnimatedStateSprites.Clear();
        foreach (IStatusManager.AnimatedState state in Enum.GetValues(typeof(IStatusManager.AnimatedState)))
            fatherObject.AnimatedStateSprites[state] = ResourceLoader.LoadAll<Sprite>(fatherObject.AnimationLocation + "/" + state);
        var idle = fatherObject.AnimatedStateSprites[IStatusManager.AnimatedState.Idle][0];
        if (replaceImmediate) transform.Find("body").GetComponent<SpriteRenderer>().sprite = idle;
        return idle;
    }
}
namespace AuraShared.Core
{
    public static class AuraSharedLog { public static void WarnOnce(string owner, string key, string message) { Debug.LogWarning(message); } }
}
