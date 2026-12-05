using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private NativeSceneReader? sceneReader;
    private long nextScene;
    private void PollOriginalScene()
    {
        var page=UIManager.Instance?.GetUI<FightUI>("FightUI");var fight=FightManager.Instance;
        if(active==null||!battle.HasValue||battleId.Length==0||!AllowsSceneRecording()||!core.HasLocalPlayer||RoleTable.Instance?.Id!=core.LocalPlayer.Id||
            active.Header.Perspective!=core.LocalPlayer.Id||!scopes.IsLive(battle.Value)||page==null||!page.isActiveAndEnabled||
            fight==null||fight.IsFake||FightUI.IsReset||FightPlayer.Instance?.Status==null)
        {sceneReader=null;return;}
        var book=active;var original=battle.Value;var sceneBattle=battleId;
        if(sceneReader==null||!sceneReader.Matches(book,sceneBattle,page,fight))sceneReader=new NativeSceneReader(book,sceneBattle,page,fight);
        if(clock.ElapsedMilliseconds<nextScene)return;nextScene=checked(clock.ElapsedMilliseconds+120);
        try
        {
            var snap=combat.GetCombatSnapshot(original);
            var units=snap.IsSuccess?snap.Value.Units.ToDictionary(u=>u.InstanceId,u=>u.Unit.Generation,StringComparer.Ordinal):new Dictionary<string,long>();
            var frame=sceneReader.Observe(units,cards.GetBattleCardId);
            if(!ReferenceEquals(active,book)||battleId!=sceneBattle||!battle.Equals(original)||!core.HasLocalPlayer||book.Header.Perspective!=core.LocalPlayer.Id||
                RoleTable.Instance?.Id!=book.Header.Perspective||!ReferenceEquals(UIManager.Instance?.GetUI<FightUI>("FightUI"),page)||
                !ReferenceEquals(FightManager.Instance,fight)||fight.IsFake||FightUI.IsReset||!sceneReader.Matches(book,sceneBattle,page,fight))return;
            Local(RecordObservationKind.NativeScene,"native/visual",Guid.NewGuid().ToString("N"),scene:frame);
        }
        catch(Exception e)
        {
            nextScene=checked(clock.ElapsedMilliseconds+700);
            log("event=records.native-scene-gap battle="+sceneBattle+" reason="+e.GetBaseException().Message);
        }
    }
}

internal sealed class NativeSceneReader
{
    private readonly RecordBook book;private readonly string battleId;private readonly FightUI page;private readonly FightManager fight;
    private readonly object epoch;
    private readonly Dictionary<(Texture,string), (uint Revision,int Width,int Height,string Asset)> textures=new();
    private readonly HashSet<int> components=new();
    private readonly List<RecordedVisualPiece> parts=new();
    private readonly List<string> missing=new();
    private Camera camera=null!;
    private int newImages;
    internal NativeSceneReader(RecordBook book,string battle,FightUI page,FightManager fight)
    {this.book=book;battleId=battle;this.page=page;this.fight=fight;epoch=fight.TempVarsMap;}
    internal bool Matches(RecordBook candidate,string battle,FightUI actual,FightManager battleObject)=>
        ReferenceEquals(book,candidate)&&battle==battleId&&ReferenceEquals(page,actual)&&ReferenceEquals(fight,battleObject)&&ReferenceEquals(epoch,battleObject.TempVarsMap);

    internal RecordedNativeScene Observe(IReadOnlyDictionary<string,long> units,Func<CardItem,string?> physical)
    {
        parts.Clear();missing.Clear();components.Clear();newImages=0;
        camera=Camera.main;
        if(camera==null||!camera.isActiveAndEnabled||Screen.width<1||Screen.height<1){Gap("原战斗相机不可用");return Finish();}
        var ui=UIManager.Instance;
        if(ui==null||ui.WindowObj!=null||ui.InputObj!=null||ui.GetAllUI().Any(v=>v!=null&&v!=page&&v.isActiveAndEnabled&&
            (v.IsUpperUI||v is SettingUI or DictionaryUI or OutDeckUI or BackpackUI or DialogueUI or EventUI or ShopUI or SafeBoxUI)))
        {Gap("另一原生窗口取得前台");return Finish();}
        if(IndependentScreenLayer()){Gap("独立的前景演出或界面已遮挡本人的战斗画面");return Finish();}
        if(GameApp.Instance?.NowBackground is GameObject background&&background.activeInHierarchy)
            Group("Background","native-background",0,fight.level??"",background.name,background.transform,true);
        else Gap("原场景背景");
        foreach(var item in fight.statuses.OrderBy(s=>s.Key,StringComparer.Ordinal))
        {
            var body=item.Value;
            if(body==null||!body.gameObject.activeInHierarchy)continue;
            if(!units.TryGetValue(item.Key,out var generation)||generation<1){Gap("未辨认的原身体 "+item.Key);continue;}
            string definition=body.MiDataConfig?.data?.TryGetValue("Id",out var id)==true?id:"";
            string template=body.MiDataConfig?.data?.TryGetValue("Model",out var model)==true?model:"";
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
        foreach(Transform child in page.transform)
        {
            if(!child.gameObject.activeInHierarchy||child==page.cardContainer?.transform||child==page.selectCardContainer?.transform)continue;
            Group("Hud","fight-child/"+child.GetSiblingIndex(),0,"","UI/FightUI",child,false);
        }
        foreach(var container in new[]{page.cardContainer,page.selectCardContainer})
            if(container!=null&&container.gameObject.activeInHierarchy&&container.GetComponentsInChildren<Graphic>(false).Any(g=>g.isActiveAndEnabled&&
                g.canvasRenderer!=null&&!g.canvasRenderer.cull&&g.canvasRenderer.GetInheritedAlpha()>.001f&&!components.Contains(g.canvasRenderer.GetInstanceID())))
                Gap("原卡区另有未获所属凭据的活动控件");
        if(!parts.Any(p=>p.Group=="Unit"))Gap("没有可确认的原角色画面");
        return Finish();
    }
    private RecordedNativeScene Finish()=>new(){Width=Math.Max(0,Screen.width),Height=Math.Max(0,Screen.height),HoldMilliseconds=260,
        ClearColor=camera==null?"000000FF":ColorUtility.ToHtmlStringRGBA(camera.backgroundColor),
        Pieces=Array.AsReadOnly(parts.ToArray()),Gaps=Array.AsReadOnly(missing.Distinct(StringComparer.Ordinal).ToArray())};
    private void Gap(string reason){if(missing.Count<128&&!missing.Contains(reason))missing.Add(reason);}
    private bool IndependentScreenLayer()
    {
        var owner=page.GetComponentInParent<Canvas>()?.rootCanvas;
        var present=new HashSet<Canvas>();
        foreach(var candidate in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude,FindObjectsSortMode.None))
        {
            if(candidate==null||!candidate.isActiveAndEnabled)continue;
            var root=candidate.rootCanvas;
            if(root==null||!present.Add(root)||ReferenceEquals(root,owner)||!root.isActiveAndEnabled||
                root.renderMode!=RenderMode.ScreenSpaceOverlay||root.targetDisplay!=camera.targetDisplay||
                owner!=null&&owner.renderMode==RenderMode.ScreenSpaceOverlay&&root.sortingOrder<owner.sortingOrder)continue;
            foreach(var graphic in root.GetComponentsInChildren<Graphic>(false))
            {
                var cr=graphic.canvasRenderer;
                if(!graphic.isActiveAndEnabled||cr==null||cr.cull||cr.GetAlpha()<=0||cr.GetInheritedAlpha()<=0||graphic.color.a<=0)continue;
                var mesh=cr.GetMesh();if(mesh==null||mesh.vertexCount<3)continue;
                var tr=graphic.rectTransform;var bounds=new Vector3[4];tr.GetWorldCorners(bounds);
                var points=bounds.Select(v=>RectTransformUtility.WorldToScreenPoint(null,v)).ToArray();
                if(points.Max(v=>v.x)>0&&points.Min(v=>v.x)<Screen.width&&points.Max(v=>v.y)>0&&points.Min(v=>v.y)<Screen.height)return true;
            }
        }
        return false;
    }
    private void Group(string kind,string identity,long generation,string definition,string template,Transform? root,bool required)
    {
        if(root==null){if(required)Gap(kind+" "+identity+" 缺原节点");return;}
        if(!root.gameObject.activeInHierarchy)return;
        int count=parts.Count;
        foreach(var sprite in root.GetComponentsInChildren<SpriteRenderer>(false))
        {
            if(!sprite.enabled||sprite.forceRenderingOff||sprite.sprite==null||sprite.color.a<=0||
                (camera.cullingMask&(1<<sprite.gameObject.layer))==0||!components.Add(sprite.GetInstanceID()))continue;
            try
            {
                if(sprite.HasPropertyBlock()||sprite.maskInteraction!=SpriteMaskInteraction.None){Gap(kind+" "+identity+" 自定义材质覆盖或精灵遮罩");continue;}
                var s=sprite.sprite;var vertices=s.vertices.Select(v=>new Vector3(sprite.flipX?-v.x:v.x,sprite.flipY?-v.y:v.y,0)).ToArray();
                if(sprite.drawMode!=SpriteDrawMode.Simple){Gap(kind+" "+identity+" 九宫格原图");continue;}
                var geom=Geometry(vertices,s.uv,Array.Empty<Vector2>(),Array.Empty<Color32>(),s.triangles.Select(t=>(int)t).ToArray());
                Piece(sprite.transform,sprite.sharedMaterial,s.texture,geom,sprite.color,SortingLayer.GetLayerValueFromID(sprite.sortingLayerID),sprite.sortingOrder,
                    null,s.name,"");
            }catch(Exception e){Gap(kind+" "+identity+" "+e.GetBaseException().Message);}
        }
        foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(false))
        {
            if(!renderer.enabled||renderer.forceRenderingOff||(camera.cullingMask&(1<<renderer.gameObject.layer))==0||
                !components.Add(renderer.GetInstanceID())||renderer.GetComponent<MeshFilter>()?.sharedMesh is not Mesh mesh)continue;
            try
            {
                if(renderer.HasPropertyBlock()){Gap(kind+" "+identity+" 自定义原材质属性");continue;}
                var mats=renderer.sharedMaterials;const string text="";
                for(int index=0;index<mesh.subMeshCount&&index<mats.Length;index++)
                    DrawMesh(renderer.transform,mesh,index,mats[index],mats[index]?.mainTexture,Color.white,
                        SortingLayer.GetLayerValueFromID(renderer.sortingLayerID),renderer.sortingOrder,null,"",text);
            }catch(Exception e){Gap(kind+" "+identity+" "+e.GetBaseException().Message);}
        }
        foreach(var graphic in root.GetComponentsInChildren<Graphic>(false))
        {
            var canvas=graphic.canvas;var renderer=graphic.canvasRenderer;
            if(!graphic.isActiveAndEnabled||canvas==null||!canvas.isActiveAndEnabled||canvas.targetDisplay!=camera.targetDisplay||
                renderer==null||renderer.cull||renderer.GetInheritedAlpha()<=0||renderer.GetAlpha()<=0||graphic.color.a<=0||!components.Add(renderer.GetInstanceID()))continue;
            try
            {
                var mesh=renderer.GetMesh();if(mesh==null||mesh.vertexCount==0)continue;
                var mat=graphic.materialForRendering;
                var color=renderer.GetColor();color.a*=renderer.GetInheritedAlpha();
                DrawMesh(graphic.transform,mesh,0,mat,graphic.mainTexture,color,SortingLayer.GetLayerValueFromID(canvas.sortingLayerID),
                    renderer.absoluteDepth,canvas,graphic is Image image?(image.overrideSprite??image.sprite)?.name??"":"","");
            }catch(Exception e){Gap(kind+" "+identity+" "+e.GetBaseException().Message);}
        }
        foreach(var other in root.GetComponentsInChildren<Renderer>(false))
            if(other is not (SpriteRenderer or MeshRenderer)&&other.enabled&&!other.forceRenderingOff&&
                (camera.cullingMask&(1<<other.gameObject.layer))!=0&&GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(camera),other.bounds))
                Gap(kind+" "+identity+" 未支持的可见原渲染器 "+other.GetType().Name);
        if(required&&parts.Count==count&&!root.GetComponentsInChildren<Renderer>(false).Any(r=>components.Contains(r.GetInstanceID()))&&
            !root.GetComponentsInChildren<CanvasRenderer>(false).Any(r=>components.Contains(r.GetInstanceID())))Gap(kind+" "+identity+" 没有可还原的可见原件");

        void DrawMesh(Transform t,Mesh mesh,int index,Material? mat,Texture? image,Color tint,int layer,int order,Canvas? canvas,string sprite,string text)
        {
            if(mesh.vertexCount>65536||mesh.GetTopology(index)!=MeshTopology.Triangles)throw new InvalidOperationException("原几何格式超出支持范围");
            var tris=mesh.GetTriangles(index);if(tris.Length==0)return;
            Piece(t,mat,image,Geometry(mesh.vertices,mesh.uv,mesh.uv2,mesh.colors32,tris),tint,layer,order,canvas,sprite,text);
        }
        void Piece(Transform t,Material? mat,Texture? image,RecordedVisualGeometry geometry,Color tint,int layer,int order,Canvas? canvas,string sprite,string text)
        {
            if(parts.Count>=1400)throw new InvalidOperationException("画面节点超过上限");
            if(mat==null||mat.shader==null)throw new InvalidOperationException("原材质未就绪");
            bool overlay=canvas!=null&&canvas.rootCanvas.renderMode==RenderMode.ScreenSpaceOverlay;
            var view=canvas!=null&&canvas.rootCanvas.worldCamera!=null?canvas.rootCanvas.worldCamera:camera;
            if(!view.isActiveAndEnabled||!overlay&&(view.cullingMask&(1<<t.gameObject.layer))==0)return;
            var viewport=view.rect;var viewportMap=Matrix4x4.identity;
            if(!overlay){viewportMap.m00=viewport.width;viewportMap.m11=viewport.height;viewportMap.m03=2*viewport.x+viewport.width-1;viewportMap.m13=2*viewport.y+viewport.height-1;}
            var projection=overlay?Matrix4x4.Ortho(0,Screen.width,0,Screen.height,-10000,10000):viewportMap*view.projectionMatrix;
            var viewMatrix=overlay?Matrix4x4.identity:view.worldToCameraMatrix;
            var matrix=projection*viewMatrix*t.localToWorldMatrix;
            if(tint.a<=0||mat.HasProperty("_Color")&&mat.GetColor("_Color").a<=0)return;
            var clip=VisibleClip(t,canvas,overlay?null:view,kind,identity);
            if(!clip.HasValue)return;
            var visible=NativeVisualClip.Apply(geometry,matrix,clip.Value);
            if(visible==null)return;geometry=visible;
            if(!SupportedVisual(mat)){Gap(kind+" "+identity+" 未支持的原材质或遮罩");return;}
            var numbers=new Dictionary<string,float>();var colors=new Dictionary<string,string>();
            foreach(string prop in MaterialNumbers)if(mat.HasProperty(prop))numbers[prop]=mat.GetFloat(prop);
            foreach(string prop in MaterialColors)if(mat.HasProperty(prop))colors[prop]=ColorUtility.ToHtmlStringRGBA(mat.GetColor(prop));
            if(image==null)image=Texture2D.whiteTexture;
            var textureScale=mat.mainTextureScale;var textureOffset=mat.mainTextureOffset;
            if(textureScale!=Vector2.one||textureOffset!=Vector2.zero)
            {
                var transformed=geometry.Uv.ToArray();
                for(int i=0;i<transformed.Length;i+=2){transformed[i]=transformed[i]*textureScale.x+textureOffset.x;transformed[i+1]=transformed[i+1]*textureScale.y+textureOffset.y;}
                geometry.Uv=Array.AsReadOnly(transformed);
            }
            if(image is not Texture2D sourceTexture||sourceTexture.mipmapCount!=1||sourceTexture.filterMode==FilterMode.Trilinear)
                {Gap(kind+" "+identity+" 原纹理含多级细节或未支持的采样器");return;}
            if(sourceTexture.filterMode is not (FilterMode.Point or FilterMode.Bilinear)||
                !Enum.IsDefined(typeof(TextureWrapMode),sourceTexture.wrapModeU)||!Enum.IsDefined(typeof(TextureWrapMode),sourceTexture.wrapModeV))
                {Gap(kind+" "+identity+" 原纹理采样或边缘方式不可辨认");return;}
            string asset=ImageAsset(image,geometry,out var wrapU,out var wrapV),shape=book.SaveVisual(AtomicFileStore.Utf8(RecordJson.Encode(geometry)));
            static IReadOnlyList<float> Stored(Matrix4x4 v){var values=new float[16];for(int i=0;i<16;i++)values[i]=v[i];return Array.AsReadOnly(values);}
            var group=canvas==null?t.GetComponentInParent<UnityEngine.Rendering.SortingGroup>():null;
            if(group!=null&&(!group.isActiveAndEnabled||group.GetComponentsInParent<UnityEngine.Rendering.SortingGroup>(false).Count(g=>g.isActiveAndEnabled)>1))
                {Gap(kind+" "+identity+" 多层原生排序组");return;}
            var eye=view.transform.position;
            var part=new RecordedVisualPiece{Group=kind,Instance=identity,Definition=definition,Generation=generation,Template=template,
                Part=Relative(root!,t),Shader=mat.shader.name,Texture=asset,TextureFilter=sourceTexture.filterMode.ToString(),
                TextureWrapU=wrapU.ToString(),TextureWrapV=wrapV.ToString(),Geometry=shape,Sprite=sprite,Text=text,Depth=view.WorldToScreenPoint(t.position).z,
                Layer=layer,Order=order,CanvasOrder=canvas?.sortingOrder??0,Overlay=overlay,Matrix=Stored(matrix),Tint=Array.AsReadOnly(new[]{tint.r,tint.g,tint.b,tint.a}),
                WorldMatrix=Stored(t.localToWorldMatrix),ViewMatrix=Stored(viewMatrix),ProjectionMatrix=Stored(projection),
                Eye=Array.AsReadOnly(new[]{eye.x,eye.y,eye.z}),Queue=mat.renderQueue,IsCanvas=canvas!=null,
                SortingGroup=group==null?"":group.GetInstanceID().ToString(System.Globalization.CultureInfo.InvariantCulture),
                SortingGroupLayer=group==null?layer:SortingLayer.GetLayerValueFromID(group.sortingLayerID),
                SortingGroupOrder=group==null?canvas?.sortingOrder??order:group.sortingOrder,
                SortingGroupDepth=group==null?view.WorldToScreenPoint(t.position).z:view.WorldToScreenPoint(group.transform.position).z,
                ShaderKeywords=Array.AsReadOnly(mat.shaderKeywords.ToArray()),
                TextureTransform=Array.AsReadOnly(new[]{textureScale.x,textureScale.y,textureOffset.x,textureOffset.y}),
                Numbers=new System.Collections.ObjectModel.ReadOnlyDictionary<string,float>(numbers),Colors=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(colors)};
            parts.Add(part);
        }
    }
    private Rect? VisibleClip(Transform subject,Canvas? canvas,Camera? eye,string kind,string identity)
    {
        var rect=eye==null?new Rect(0,0,1,1):eye.rect;
        if(canvas==null)return rect;
        foreach(var mask in subject.GetComponentsInParent<Mask>(false))
            if(mask.isActiveAndEnabled&&!ReferenceEquals(mask.transform,subject)){Gap(kind+" "+identity+" 原生非矩形模板遮罩");return null;}
        foreach(var mask in subject.GetComponentsInParent<RectMask2D>(false))
        {
            if(!mask.isActiveAndEnabled)continue;
            if(mask.softness!=Vector2Int.zero){Gap(kind+" "+identity+" 原视觉软裁切");return null;}
            var tr=mask.rectTransform;var area=tr.rect;var pad=mask.padding;
            var corners=new[]{new Vector2(area.xMin+pad.x,area.yMin+pad.y),new Vector2(area.xMin+pad.x,area.yMax-pad.w),
                new Vector2(area.xMax-pad.z,area.yMax-pad.w),new Vector2(area.xMax-pad.z,area.yMin+pad.y)};
            for(int i=0;i<4;i++)corners[i]=RectTransformUtility.WorldToScreenPoint(eye,tr.TransformPoint(corners[i]));
            if(Mathf.Abs(corners[0].x-corners[1].x)>.01f||Mathf.Abs(corners[1].y-corners[2].y)>.01f)
            {Gap(kind+" "+identity+" 原视觉旋转裁切");return null;}
            rect=Rect.MinMaxRect(Math.Max(rect.xMin,corners.Min(v=>v.x)/Screen.width),Math.Max(rect.yMin,corners.Min(v=>v.y)/Screen.height),
                Math.Min(rect.xMax,corners.Max(v=>v.x)/Screen.width),Math.Min(rect.yMax,corners.Max(v=>v.y)/Screen.height));
        }
        return rect.width>0&&rect.height>0?rect:(Rect?)null;
    }
    private static bool SupportedVisual(Material m)
    {
        string name=m.shader.name;
        if(name is not ("Sprites/Default" or "UI/Default" or "Unlit/Texture" or "Unlit/Transparent" or "TextMeshPro/Distance Field" or
            "TextMeshPro/Mobile/Distance Field" or "TextMeshPro/Bitmap" or "TextMeshPro/Sprite"))return false;
        if(m.passCount!=1||m.shaderKeywords.Any(k=>k is not ("UNITY_UI_CLIP_RECT" or "UNITY_UI_ALPHACLIP" or "OUTLINE_ON")))return false;
        foreach(string property in m.GetTexturePropertyNames())
            if(property!="_MainTex"&&m.GetTexture(property) is Texture extra&&extra!=Texture2D.whiteTexture&&extra!=Texture2D.blackTexture&&
                extra!=Texture2D.grayTexture)return false;
        return true;
    }
    private static readonly string[] MaterialNumbers={"_GradientScale","_FaceDilate","_OutlineWidth","_OutlineSoftness","_WeightNormal","_WeightBold","_ScaleRatioA","_Sharpness","_TextureWidth","_TextureHeight"};
    private static readonly string[] MaterialColors={"_Color","_FaceColor","_OutlineColor"};
    private static RecordedVisualGeometry Geometry(Vector3[] vertices,Vector2[] uv,Vector2[] uv2,Color32[] colors,int[] triangles)
    {
        if(vertices.Length<3||vertices.Length>65536||triangles.Length==0||triangles.Length>262144)throw new InvalidOperationException("原几何数量无效");
        return new RecordedVisualGeometry{Positions=Array.AsReadOnly(vertices.SelectMany(v=>new[]{v.x,v.y,v.z}).ToArray()),
            Uv=Array.AsReadOnly(uv.SelectMany(v=>new[]{v.x,v.y}).ToArray()),Uv2=Array.AsReadOnly(uv2.SelectMany(v=>new[]{v.x,v.y}).ToArray()),
            Colors=Array.AsReadOnly(colors.Select(v=>(uint)v.r<<24|(uint)v.g<<16|(uint)v.b<<8|v.a).ToArray()),Triangles=Array.AsReadOnly(triangles)};
    }
    private string ImageAsset(Texture source,RecordedVisualGeometry geometry,out TextureWrapMode wrapU,out TextureWrapMode wrapV)
    {
        if(source is not Texture2D texture)throw new InvalidOperationException("动态相机纹理未归档");
        var uv=geometry.Uv.ToArray();int width=texture.width,height=texture.height;
        if(uv.Length!=geometry.Positions.Count/3*2||uv.Any(v=>float.IsNaN(v)||float.IsInfinity(v)||v<-.00001f||v>1.00001f))
            throw new InvalidOperationException("图集 UV 不在原图范围");
        var tx=uv.Where((_,i)=>(i&1)==0);var ty=uv.Where((_,i)=>(i&1)==1);
        int left=Mathf.Clamp(Mathf.FloorToInt(tx.Min()*width),0,width-1),bottom=Mathf.Clamp(Mathf.FloorToInt(ty.Min()*height),0,height-1);
        int w=Mathf.Clamp(Mathf.CeilToInt(tx.Max()*width)-left,1,width-left),h=Mathf.Clamp(Mathf.CeilToInt(ty.Max()*height)-bottom,1,height-bottom);
        TextureWrapMode CropWrap(TextureWrapMode mode,int offset,int count,int extent,float low,float high)
        {
            if(count==extent)return mode;
            if(texture.filterMode==FilterMode.Bilinear&&mode!=TextureWrapMode.Clamp&&
                (offset==0&&low*extent<.5f||offset+count==extent&&(1-high)*extent<.5f))
                throw new InvalidOperationException("裁切后无法保证纹理跨边缘的原采样");
            return TextureWrapMode.Clamp;
        }
        wrapU=CropWrap(texture.wrapModeU,left,w,width,tx.Min(),tx.Max());wrapV=CropWrap(texture.wrapModeV,bottom,h,height,ty.Min(),ty.Max());
        if(w<1||h<1||w>8192||h>8192||(long)w*h>16777216)throw new InvalidOperationException("原图像尺寸超界");
        string shape=AtomicFileStore.Key(RecordJson.Encode(new{uv,indices=geometry.Triangles}));
        for(int i=0;i<uv.Length;i+=2){uv[i]=(uv[i]*width-left)/w;uv[i+1]=(uv[i+1]*height-bottom)/h;}
        geometry.Uv=Array.AsReadOnly(uv);
        if(textures.TryGetValue((texture,shape),out var old)&&old.Revision==texture.updateCount&&old.Width==width&&old.Height==height)return old.Asset;
        if(++newImages>3)throw new InvalidOperationException("原图正在分帧归档");
        var rt=RenderTexture.GetTemporary(w,h,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);var previous=RenderTexture.active;Texture2D? copy=null;
        try
        {
            Graphics.Blit(texture,rt,new Vector2((float)w/width,(float)h/height),new Vector2((float)left/width,(float)bottom/height));RenderTexture.active=rt;
            copy=new Texture2D(w,h,TextureFormat.RGBA32,false);copy.ReadPixels(new Rect(0,0,w,h),0,0);copy.Apply(false);
            MaskUnusedTexels(copy,uv,geometry.Triangles);
            string sha=book.SaveVisual(copy.EncodeToPNG());textures[(texture,shape)]=(texture.updateCount,width,height,sha);return sha;
        }
        finally{RenderTexture.active=previous;RenderTexture.ReleaseTemporary(rt);if(copy!=null)Object.Destroy(copy);}
    }
    private static void MaskUnusedTexels(Texture2D copy,float[] coords,IReadOnlyList<int> triangles)
    {
        int width=copy.width,height=copy.height;
        if(width==1&&height==1)return;
        if(coords.Length==8&&triangles.Count==6)
        {
            var corners=Enumerable.Range(0,4).Select(i=>new Vector2(coords[i*2],coords[i*2+1])).ToArray();
            bool rectangle=corners.Distinct().Count()==4&&corners.All(c=>(c.x==0||c.x==1)&&(c.y==0||c.y==1));
            float Area(int at){var a=corners[triangles[at]];var b=corners[triangles[at+1]]-a;var c=corners[triangles[at+2]]-a;return b.x*c.y-b.y*c.x;}
            if(rectangle&&Math.Abs(Area(0)+Area(3))==2&&triangles.Distinct().Count()==4)return;
        }
        var mask=new bool[checked(width*height)];
        var src=copy.GetPixels32();
        for(int i=0;i+2<triangles.Count;i+=3)
        {
            int ia=triangles[i]*2,ib=triangles[i+1]*2,ic=triangles[i+2]*2;
            var a=new Vector2(coords[ia]*width,coords[ia+1]*height);var b=new Vector2(coords[ib]*width,coords[ib+1]*height);
            var c=new Vector2(coords[ic]*width,coords[ic+1]*height);
            int y0=Math.Max(0,Mathf.FloorToInt(Math.Min(a.y,Math.Min(b.y,c.y)))),y1=Math.Min(height-1,Mathf.CeilToInt(Math.Max(a.y,Math.Max(b.y,c.y))));
            for(int y=y0;y<=y1;y++)
            {
                float line=y+.5f,lo=float.PositiveInfinity,hi=float.NegativeInfinity;
                Edge(a,b);Edge(b,c);Edge(c,a);
                if(lo<=hi){int x0=Math.Max(0,Mathf.CeilToInt(lo-.501f)),x1=Math.Min(width-1,Mathf.FloorToInt(hi-.499f));
                    for(int x=x0;x<=x1;x++)mask[y*width+x]=true;}
                void Edge(Vector2 from,Vector2 to)
                {
                    if(from.y==to.y||line<Math.Min(from.y,to.y)||line>Math.Max(from.y,to.y))return;
                    float at=from.x+(line-from.y)*(to.x-from.x)/(to.y-from.y);lo=Math.Min(lo,at);hi=Math.Max(hi,at);
                }
            }
        }
        for(int i=0;i<mask.Length;i++)if(!mask[i])src[i]=new Color32(0,0,0,0);
        copy.SetPixels32(src);copy.Apply(false);
    }
    private static string Relative(Transform root,Transform node)
    {
        var pieces=new List<string>();
        for(var child=node;child!=null&&!ReferenceEquals(child,root);child=child.parent)pieces.Add(child.GetSiblingIndex().ToString(System.Globalization.CultureInfo.InvariantCulture)+"/"+child.name);
        pieces.Reverse();return string.Join("/",pieces);
    }
}
