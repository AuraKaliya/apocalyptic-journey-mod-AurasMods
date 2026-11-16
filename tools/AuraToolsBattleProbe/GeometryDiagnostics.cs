using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void VerifyStatusAnchors()
    {
        var status = UnityEngine.Object.FindObjectsByType<StatusManager>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
            .First(s => s.statusBarObj != null && s.statusBarObj.activeInHierarchy);
        var view = status.statusBarObj; var before = NativeInventory();
        var canvas = GameObject.Find("Canvas").GetComponent<RectTransform>();
        Vector2 Expected() => PositionUtility.ScreenPointToCanvasPoint(canvas, Camera.main.WorldToScreenPoint(status.transform.Find("bottom").position));
        try
        {
            status.UpdateObjPos();
            view.transform.localPosition += new Vector3(3f, -2f, 0f);
            AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshBeforeRender();
            Check(Vector2.Distance(view.transform.localPosition, Expected()) < .001f, "native anchor reconciliation repairs a stale projected bar before render");
            var count = AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshCount;
            AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshBeforeRender();
            Check(count == AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshCount, "native anchor reconciliation is idempotent when geometry is current");
            view.SetActive(false); var hidden = view.transform.localPosition + new Vector3(2, 1, 0); view.transform.localPosition = hidden;
            AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshBeforeRender();
            Check(view.transform.localPosition == hidden, "inactive status-bar lifecycle remains untouched");
            view.SetActive(true); AuraToolsExp.Dll.Features.BattlePresentation.StatusAnchorRuntime.RefreshBeforeRender();
            Check(Vector2.Distance(view.transform.localPosition, Expected()) < .001f, "reactivated status bars regain the native anchor projection");
            Check(before == NativeInventory(), "anchor reconciliation leaves gameplay, card order and random state unchanged");
            details["statusAnchorNativeChecks"] = 5;
        }
        finally { view.SetActive(true); status.UpdateObjPos(); }
    }
    private void RecordGeometry(string label)
    {
        var camera = Camera.main; var canvas = GameObject.Find("Canvas").GetComponent<RectTransform>();
        float[] V(Vector3 v) => new[] { v.x, v.y, v.z };
        var rows = UnityEngine.Object.FindObjectsByType<StatusManager>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(s => s != null && s.statusBarObj != null && s.transform.Find("bottom") != null).Select(s => {
                var bottom = s.transform.Find("bottom");
                return new { id = s.InstanceId, root = V(s.transform.position), initial = V(s.initPos), bottom = V(bottom.position),
                    current = V(s.statusBarObj.transform.localPosition),
                    projected = V(PositionUtility.ScreenPointToCanvasPoint(canvas, camera.WorldToScreenPoint(bottom.position))),
                    resting = V(PositionUtility.ScreenPointToCanvasPoint(canvas, camera.WorldToScreenPoint(bottom.position + s.initPos - s.transform.position))),
                    sceneItems = s.GetComponentsInParent<SceneItem>().Select(i => new { initial = V(i.initWorldPosition), position = V(i.transform.position), i.parallaxFactor }).ToArray() };
            }).ToArray();
        File.WriteAllText(Path.Combine(Output, label + "-geometry-inputs.json"), JsonConvert.SerializeObject(new {
            frame = Time.frameCount, camera = V(camera.transform.position), rotation = V(camera.transform.eulerAngles), camera.orthographic, camera.fieldOfView,
            canvas = V(canvas.position), units = rows }, Formatting.Indented));
    }
}
