using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;
using Witch.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private NativeSceneReader? sceneReader;
    private long nextScene;

    private void ReleaseScene()
    {
        sceneReader?.Dispose();
        sceneReader=null;
        nextScene=0;
    }

    private void PollOriginalScene()
    {
        sceneReader?.ColorPass.Tick();
        var page=UIManager.Instance?.GetUI<FightUI>("FightUI");
        var fight=FightManager.Instance;
        if (active==null || !battle.HasValue || battleId.Length==0 || page==null || fight==null || !Ready())
        {
            ReleaseScene();
            return;
        }
        var book=active;
        var original=battle.Value;
        string sceneBattle=battleId;
        if (sceneReader==null || !sceneReader.Matches(book,sceneBattle,page,fight))
        {
            ReleaseScene();
            sceneReader=new NativeSceneReader(book,sceneBattle,page,fight);
        }
        var reader=sceneReader;
        if (reader.ColorPass.Pending || clock.ElapsedMilliseconds<nextScene) return;
        nextScene=checked(clock.ElapsedMilliseconds+120);

        bool Ready() => !closed && active!=null && battle.HasValue && scopes.IsLive(battle.Value) &&
            core.HasLocalPlayer && RoleTable.Instance?.Id==core.LocalPlayer.Id && active.Header.Perspective==core.LocalPlayer.Id &&
            page!=null && page.isActiveAndEnabled && fight!=null && !fight.IsFake && !FightUI.IsReset &&
            FightPlayer.Instance?.Status!=null && AllowsSceneRecording();

        bool Current() => ReferenceEquals(sceneReader,reader) && Ready() && battle.Equals(original) &&
            ReferenceEquals(active,book) && battleId==sceneBattle && ReferenceEquals(FightManager.Instance,fight) &&
            ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),page) && reader.Matches(book,sceneBattle,page,fight);

        void Store(RecordedNativeScene scene)
        {
            if (Current()) Local(RecordObservationKind.NativeScene,"native/visual",Guid.NewGuid().ToString("N"),scene:scene);
        }

        try
        {
            var camera=Camera.main;
            if (camera==null || !camera.isActiveAndEnabled || camera.pixelWidth<1 || camera.pixelHeight<1)
            {
                Store(reader.Failure("原战斗相机不可用"));
                return;
            }
            string? blocked=reader.Obstruction(camera);
            if (blocked!=null)
            {
                Store(reader.Failure(blocked));
                return;
            }
            float scale=Math.Min(1,Math.Min(960f/camera.pixelWidth,540f/camera.pixelHeight));
            int width=Math.Max(1,Mathf.RoundToInt(camera.pixelWidth*scale));
            int height=Math.Max(1,Mathf.RoundToInt(camera.pixelHeight*scale));
            bool Eligible() => Current() && reader.Obstruction(camera)==null;
            reader.ColorPass.Request(camera,width,height,Eligible,texture=>
            {
                if (!Eligible()) return;
                var snapshot=combat.GetCombatSnapshot(original);
                if (!snapshot.IsSuccess)
                {
                    Store(reader.Failure(snapshot.Error.Message));
                    return;
                }
                var units=snapshot.Value.Units.ToDictionary(u=>u.InstanceId,u=>u.Unit.Generation,StringComparer.Ordinal);
                Store(reader.Observe(camera,texture,units,cards.GetBattleCardId));
            }, reason=>Store(reader.Failure(reason)));
        }
        catch(Exception e)
        {
            nextScene=checked(clock.ElapsedMilliseconds+700);
            log("event=records.native-scene-gap battle="+sceneBattle+" reason="+e.GetBaseException().Message);
        }
    }
}

internal sealed class NativeSceneReader : IDisposable
{
    private readonly RecordBook book;
    private readonly string battleId;
    private readonly FightUI page;
    private readonly FightManager fight;
    private readonly object epoch;
    private readonly List<RecordedVisualPiece> parts=new();
    private readonly List<string> missing=new();
    private Camera camera=null!;
    internal NativeBattleColor ColorPass { get; }=new();

    internal NativeSceneReader(RecordBook book,string battle,FightUI page,FightManager fight)
    {
        this.book=book;
        battleId=battle;
        this.page=page;
        this.fight=fight;
        epoch=fight.TempVarsMap;
    }
    public void Dispose()=>ColorPass.Dispose();
    internal bool Matches(RecordBook candidate,string battle,FightUI actual,FightManager battleObject)=>
        ReferenceEquals(book,candidate)&&battle==battleId&&ReferenceEquals(page,actual)&&ReferenceEquals(fight,battleObject)&&ReferenceEquals(epoch,battleObject.TempVarsMap);

    internal string? Obstruction(Camera main)
    {
        var ui=UIManager.Instance;
        if (ui==null || ui.WindowObj!=null || ui.InputObj!=null) return "另一原生窗口取得前台";
        var hud=page.GetComponentInParent<Canvas>()?.rootCanvas;
        if (hud==null || hud.renderMode!=RenderMode.ScreenSpaceCamera || hud.worldCamera!=main)
            return "原生战斗 HUD 未由本人主相机绘制";
        foreach (var window in ui.GetAllUI())
        {
            if (window==null || !window.isActiveAndEnabled || window==page) continue;
            if (window.IsUpperUI) return "另一原生窗口取得前台";
            if (window is TopBarUI or CaptionUI) continue;
            if (window is not ChatUI chat) return "另一原生窗口取得前台";
            var input=chat.transform.Find("Input");
            var output=chat.transform.Find("Output/OutputText")?.GetComponent<TMP_Text>();
            if (input==null || output==null || input.gameObject.activeInHierarchy ||
                output.isActiveAndEnabled && output.canvasRenderer.GetInheritedAlpha()>0 &&
                (!string.IsNullOrWhiteSpace(output.text) || output.textInfo?.characterCount>0))
                return "聊天窗口遮挡了原战斗画面";
        }
        if (IndependentScreenLayer(main,hud,ui.upperCanvasTf?.GetComponent<Canvas>()))
            return "独立的前景演出或界面已遮挡本人的战斗画面";
        return null;
    }

    internal RecordedNativeScene Failure(string reason)=>new()
    {
        Version=2,Width=Math.Max(1,Screen.width),Height=Math.Max(1,Screen.height),HoldMilliseconds=260,
        Gaps=Array.AsReadOnly(new[]{reason})
    };

    internal RecordedNativeScene Observe(Camera main,Texture2D texture,IReadOnlyDictionary<string,long> units,Func<CardItem,string?> physical)
    {
        parts.Clear();
        missing.Clear();
        camera=main;
        if(GameApp.Instance?.NowBackground is GameObject background&&background.activeInHierarchy)
            Group("Background","native-background",0,fight.level??"",background.name,background.transform,true);
        else Gap("原场景背景");
        foreach(var item in fight.statuses.OrderBy(s=>s.Key,StringComparer.Ordinal))
        {
            var body=item.Value;
            if(body==null||!body.gameObject.activeInHierarchy)continue;
            if(!units.TryGetValue(item.Key,out var generation)||generation<1){Gap("未辨认的原身体 "+item.Key);continue;}
            // MiDataConfig is the empty script context of a live status in build 25641160.
            var source=body.fatherObject switch
            {
                FightPlayer when ReferenceEquals(FightPlayer.Instance?.Status,body) && RoleTable.Instance?.Id==item.Key => RoleTable.Instance.Career,
                OtherPlayer => fight.roleQueue?.FirstOrDefault(row=>row.InstanceId==item.Key)?.career,
                OtherObj actor => actor.dataConfig,
                _ => body.MiDataConfig
            };
            string definition=source?.data?.TryGetValue("Id",out var id)==true?id:"";
            string template=source?.data?.TryGetValue("Model",out var model)==true?model:"";
            Group("Unit",item.Key,generation,definition,template,body.transform.Find("body"),true);
            if(body.statusBarObj!=null&&body.statusBarObj.activeInHierarchy)
                Group("Hud",item.Key,generation,definition,"UI/StatusBarItem",body.statusBarObj.transform,true);
        }
        foreach(var item in FightUI.cardItemList.Concat(FightUI.WaitCard).Where(i=>i!=null&&i.gameObject.activeInHierarchy).Distinct())
        {
            string? id=physical(item);
            if(id==null||item.dataConfig?.data?.TryGetValue("Id",out var definition)!=true){Gap("本机原手牌身份未就绪");continue;}
            Group("Card",id,0,definition,"UI/CardItem",item.transform,true);
        }
        Group("Hud","battle-left",0,"","UI/FightUI",page.transform.Find("Left"),true);
        Group("Hud","battle-clock",0,"","UI/FightUI",page.transform.Find("ClockBoard"),true);
        Group("Hud","battle-progress",0,"","UI/FightUI",page.transform.Find("Process"),false);
        if(page.turnButton!=null&&page.turnButton.gameObject.activeInHierarchy)
            Group("Hud","turn",0,"","UI/FightUI",page.turnButton.transform,false);
        if (!parts.Any(x=>x.Group=="Unit")) Gap("没有可确认的原角色画面");
        if (!parts.Any(x=>x.Group=="Hud")) Gap("原生战斗 HUD 未就绪");
        if (missing.Count>0) return Failure(string.Join("，",missing));
        string color=book.SaveVisual(texture.EncodeToPNG());
        foreach(var part in parts) part.Texture=color;
        return new RecordedNativeScene
        {
            Version=2,Width=texture.width,Height=texture.height,HoldMilliseconds=260,CameraColor=color,
            ClearColor=ColorUtility.ToHtmlStringRGBA(main.backgroundColor),Pieces=Array.AsReadOnly(parts.ToArray())
        };
    }

    private void Gap(string reason){if(missing.Count<128&&!missing.Contains(reason))missing.Add(reason);}
    private static bool IndependentScreenLayer(Camera main,Canvas hud,Canvas? upper)
    {
        if (hud.GetComponentsInChildren<TMP_InputField>(false).Any(field=>field.isActiveAndEnabled) ||
            hud.GetComponentsInChildren<InputField>(false).Any(field=>field.isActiveAndEnabled)) return true;

        // The game's upper camera is present even with an empty canvas. Check its
        // actual drawables. Other active overlays or later cameras can hide the player.
        var upperCamera=upper!=null?upper.worldCamera:null;
        var stack=main.TryGetComponent<UniversalAdditionalCameraData>(out var data) &&
            data.renderType==CameraRenderType.Base && data.scriptableRenderer.SupportsCameraStackingType(CameraRenderType.Base)
            ?data.cameraStack:null;
        bool SameDisplay(Camera eye)=>eye!=null && eye.isActiveAndEnabled && eye.targetTexture==null &&
            eye.targetDisplay==main.targetDisplay && eye.rect.Overlaps(main.rect);
        foreach (var eye in Camera.allCameras)
        {
            if (eye==main || eye==upperCamera || !SameDisplay(eye)) continue;
            if (stack?.Contains(eye)==true || eye.depth>=main.depth) return true;
        }
        var present=new HashSet<Canvas>();
        foreach(var candidate in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
        {
            if (candidate==null || !candidate.isActiveAndEnabled) continue;
            var root=candidate.rootCanvas;
            if (root==null || root==hud || !present.Add(root) || !root.isActiveAndEnabled) continue;
            var eye=root.renderMode==RenderMode.ScreenSpaceOverlay?null:root.worldCamera;
            if (eye!=null && (!SameDisplay(eye) || eye!=main && eye!=upperCamera && stack?.Contains(eye)!=true && eye.depth<main.depth)) continue;
            if (eye==null && (root.renderMode==RenderMode.WorldSpace || root.targetDisplay!=main.targetDisplay)) continue;
            foreach (var graphic in root.GetComponentsInChildren<Graphic>(false))
            {
                var cr=graphic.canvasRenderer;
                if (!graphic.isActiveAndEnabled || cr==null || cr.cull || cr.GetAlpha()<=0 || cr.GetInheritedAlpha()<=0 || graphic.color.a<=0) continue;
                if (eye!=null && (eye.cullingMask & (1<<graphic.gameObject.layer))==0) continue;
                var mesh=cr.GetMesh();
                if (mesh==null || mesh.vertexCount<3) continue;
                var bounds=new Vector3[4];
                graphic.rectTransform.GetWorldCorners(bounds);
                var points=bounds.Select(v=>RectTransformUtility.WorldToScreenPoint(eye,v)).ToArray();
                var region=main.pixelRect;
                if (points.Max(v=>v.x)>region.xMin && points.Min(v=>v.x)<region.xMax &&
                    points.Max(v=>v.y)>region.yMin && points.Min(v=>v.y)<region.yMax) return true;
            }
        }
        return false;
    }

    // Version 2's pixels are the original URP result. Index one actual visible
    // mesh per instance for inspection, without trying to run its shader offline.
    private void Group(string kind,string identity,long generation,string definition,string template,Transform? root,bool required)
    {
        if (root == null || !root.gameObject.activeInHierarchy)
        {
            if (required) Gap(kind+" "+identity+" 缺原节点");
            return;
        }
        foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>(false))
        {
            if (!sprite.enabled || sprite.forceRenderingOff || sprite.sprite == null || sprite.color.a <= 0 ||
                sprite.drawMode != SpriteDrawMode.Simple || sprite.maskInteraction != SpriteMaskInteraction.None) continue;
            var s=sprite.sprite;
            var positions=s.vertices.Select(v=>new Vector3(sprite.flipX?-v.x:v.x,sprite.flipY?-v.y:v.y,0)).ToArray();
            var geometry=Geometry(positions,s.uv,Array.Empty<Vector2>(),Array.Empty<Color32>(),s.triangles.Select(t=>(int)t).ToArray());
            if (Index(sprite.transform,sprite.sharedMaterial,geometry,null,s.name)) return;
        }
        foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if (!renderer.enabled || renderer.forceRenderingOff || renderer.GetComponent<MeshFilter>()?.sharedMesh is not Mesh mesh) continue;
            if (MeshIndex(renderer.transform,renderer.sharedMaterial,mesh,null,"")) return;
        }
        foreach (var graphic in root.GetComponentsInChildren<Graphic>(false))
        {
            var canvas=graphic.canvas;
            var cr=graphic.canvasRenderer;
            if (!graphic.isActiveAndEnabled || canvas==null || !canvas.isActiveAndEnabled || canvas.targetDisplay!=camera.targetDisplay ||
                cr==null || cr.cull || cr.GetInheritedAlpha()<=0 || cr.GetAlpha()<=0 || graphic.color.a<=0) continue;
            var sprite=graphic is Image image?(image.overrideSprite??image.sprite)?.name??"":"";
            if (MeshIndex(graphic.transform,graphic.materialForRendering,cr.GetMesh(),canvas,sprite)) return;
        }
        // Camera clipping can legitimately hide every component (e.g. a queued hand card).
        // Its identity is then absent from the visible index, just as on the original frame.

        bool MeshIndex(Transform t, Material? mat, Mesh? mesh, Canvas? canvas, string sprite)
        {
            if (mesh==null || !mesh.isReadable || mesh.vertexCount is <3 or >65536 || mesh.subMeshCount==0 ||
                mesh.GetTopology(0)!=MeshTopology.Triangles) return false;
            var indices=mesh.GetTriangles(0);
            if (indices.Length is <3 or >262144) return false;
            return Index(t,mat,Geometry(mesh.vertices,mesh.uv,mesh.uv2,mesh.colors32,indices),canvas,sprite);
        }

        bool Index(Transform t,Material? mat,RecordedVisualGeometry geometry,Canvas? canvas,string sprite)
        {
            if (mat==null || mat.shader==null || (camera.cullingMask & (1<<t.gameObject.layer))==0 ||
                mat.HasProperty("_Color") && mat.GetColor("_Color").a<=0) return false;
            if (canvas!=null && (canvas.rootCanvas.renderMode==RenderMode.ScreenSpaceOverlay ||
                canvas.rootCanvas.worldCamera!=null && canvas.rootCanvas.worldCamera!=camera)) return false;
            var rect=VisibleClip(t,canvas);
            if (!rect.HasValue) return false;
            var world=t.localToWorldMatrix;
            var view=camera.worldToCameraMatrix;
            var projection=camera.projectionMatrix;
            var matrix=projection*view*world;
            var clipped=NativeVisualClip.Apply(geometry,matrix,rect.Value);
            if (clipped==null) return false;
            var local=clipped.Positions;
            var uv=new float[local.Count/3*2];
            for(int i=0;i<local.Count/3;i++)
            {
                var point=matrix*new Vector4(local[i*3],local[i*3+1],local[i*3+2],1);
                uv[i*2]=Mathf.Clamp01((point.x/point.w+1)*.5f);
                uv[i*2+1]=Mathf.Clamp01((point.y/point.w+1)*.5f);
            }
            clipped.Uv=Array.AsReadOnly(uv);
            string shape=book.SaveVisual(AtomicFileStore.Utf8(RecordJson.Encode(clipped)));
            static IReadOnlyList<float> Stored(Matrix4x4 v)
            {
                var values=new float[16];
                for(int i=0;i<16;i++)values[i]=v[i];
                return Array.AsReadOnly(values);
            }
            parts.Add(new RecordedVisualPiece
            {
                Group=kind,Instance=identity,Definition=definition,Generation=generation,Template=template,
                Part=Relative(root,t),Shader=mat.shader.name,TextureFilter="Bilinear",TextureWrapU="Clamp",TextureWrapV="Clamp",
                Geometry=shape,Sprite=sprite,Matrix=Stored(matrix),WorldMatrix=Stored(world),ViewMatrix=Stored(view),
                ProjectionMatrix=Stored(projection),IsCanvas=canvas!=null
            });
            return true;
        }
    }
    private Rect? VisibleClip(Transform subject,Canvas? canvas)
    {
        var rect=new Rect(0,0,1,1);
        if (canvas==null) return rect;
        // The camera preserves stencils and soft edges. Avoid projecting an inaccurate
        // inspection mesh through one of those masks.
        if (subject.GetComponentsInParent<Mask>(false).Any(mask=>mask.isActiveAndEnabled && mask.transform!=subject)) return null;
        foreach(var mask in subject.GetComponentsInParent<RectMask2D>(false))
        {
            if(!mask.isActiveAndEnabled)continue;
            if(mask.softness!=Vector2Int.zero)return null;
            var tr=mask.rectTransform;var area=tr.rect;var pad=mask.padding;
            var corners=new[]{new Vector2(area.xMin+pad.x,area.yMin+pad.y),new Vector2(area.xMin+pad.x,area.yMax-pad.w),
                new Vector2(area.xMax-pad.z,area.yMax-pad.w),new Vector2(area.xMax-pad.z,area.yMin+pad.y)};
            for(int i=0;i<4;i++)corners[i]=camera.WorldToViewportPoint(tr.TransformPoint(corners[i]));
            if(Mathf.Abs(corners[0].x-corners[1].x)>.00001f||Mathf.Abs(corners[1].y-corners[2].y)>.00001f)return null;
            rect=Rect.MinMaxRect(Math.Max(rect.xMin,corners.Min(v=>v.x)),Math.Max(rect.yMin,corners.Min(v=>v.y)),
                Math.Min(rect.xMax,corners.Max(v=>v.x)),Math.Min(rect.yMax,corners.Max(v=>v.y)));
        }
        return rect.width>0&&rect.height>0?rect:(Rect?)null;
    }
    private static RecordedVisualGeometry Geometry(Vector3[] vertices,Vector2[] uv,Vector2[] uv2,Color32[] colors,int[] triangles)
    {
        if(vertices.Length<3||vertices.Length>65536||triangles.Length==0||triangles.Length>262144)throw new InvalidOperationException("原几何数量无效");
        return new RecordedVisualGeometry{Positions=Array.AsReadOnly(vertices.SelectMany(v=>new[]{v.x,v.y,v.z}).ToArray()),
            Uv=Array.AsReadOnly(uv.SelectMany(v=>new[]{v.x,v.y}).ToArray()),Uv2=Array.AsReadOnly(uv2.SelectMany(v=>new[]{v.x,v.y}).ToArray()),
            Colors=Array.AsReadOnly(colors.Select(v=>(uint)v.r<<24|(uint)v.g<<16|(uint)v.b<<8|v.a).ToArray()),Triangles=Array.AsReadOnly(triangles)};
    }
    private static string Relative(Transform root,Transform node)
    {
        var pieces=new List<string>();
        for(var child=node;child!=null&&!ReferenceEquals(child,root);child=child.parent)pieces.Add(child.GetSiblingIndex().ToString(System.Globalization.CultureInfo.InvariantCulture)+"/"+child.name);
        pieces.Reverse();return string.Join("/",pieces);
    }
}
