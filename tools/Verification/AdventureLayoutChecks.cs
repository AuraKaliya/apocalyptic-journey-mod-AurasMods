// Editor-only. Run against the production layout helpers and the game's exported reference artwork.
using System;
using System.IO;
using Aura.Core.Api.GUI;
using Aura.Core.Companions;
using Aura.Core.GUI;
using Aura.Core.Presentation;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

public static class AdventureLayoutChecks
{
    private static string root,output;
    private static Font font;
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    public static void Verify()
    {
        root=Directory.GetParent(Application.dataPath).Parent.Parent.Parent.FullName;
        output=Path.Combine(root,"build/TestReports",Directory.GetParent(Application.dataPath).Name);
        font=AssetDatabase.LoadAssetAtPath<Font>("Assets/Preview.ttf");
        Check(font!=null,"Missing reference font.");
        Draw(1600,900,true);
        Draw(1280,720,false);
        Draw(960,720,true);
        Debug.Log("[AdventureLayout] PASS attachment, camera, HP, focus, target, left/right dock, flip and safe area");
    }
    private static BoxCollider Model(string file,Transform parent)
    {
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
        Check(texture.LoadImage(File.ReadAllBytes(Path.Combine(root,file))),"Missing sprite "+file);
        texture.filterMode=FilterMode.Point;
        var obj=new GameObject("Model",typeof(SpriteRenderer),typeof(BoxCollider));
        obj.transform.SetParent(parent,false);
        var renderer=obj.GetComponent<SpriteRenderer>();
        renderer.sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,100);
        var pixels=texture.GetPixels32();
        int x0=texture.width,x1=0,y0=texture.height,y1=0;
        for(int i=0;i<pixels.Length;i++)
        {
            if(pixels[i].a<20)continue;
            int x=i%texture.width,y=i/texture.width;
            x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
        }
        var box=obj.GetComponent<BoxCollider>();
        box.center=new Vector3(x0+x1-texture.width,y0+y1-texture.height)*.005f;
        box.size=new Vector3((x1-x0)*.009f,(y1-y0)*.009f,1);
        return box;
    }
    private static void Draw(int width,int height,bool right)
    {
        var scene=new GameObject("Preview");
        var camera=new GameObject("Camera",typeof(Camera)).GetComponent<Camera>();
        camera.transform.SetParent(scene.transform,false);camera.transform.position=Vector3.back*10;
        camera.orthographic=true;camera.orthographicSize=5;
        camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color32(42,65,86,255);
        var buffer=new RenderTexture(width,height,24);
        camera.targetTexture=buffer;
        var canvas=new GameObject("UI",typeof(RectTransform),typeof(Canvas)).GetComponent<Canvas>();
        canvas.transform.SetParent(scene.transform,false);canvas.renderMode=RenderMode.ScreenSpaceCamera;
        canvas.worldCamera=camera;canvas.planeDistance=1;canvas.scaleFactor=height/1080f;
        Canvas.ForceUpdateCanvases();
        var host=(RectTransform)canvas.transform;
        float w=host.rect.width,h=host.rect.height;
        var owner=Model("src/resource/Terrias/Resources/Characters/Wuna/Skins/WhiteSun/Idle/001.png",scene.transform);
        var follower=Model("开发参考资料/资源解包/27493125/导出/ExportedProject/Assets/GameResources/AnimationLib/天眷者/Idle/天眷者1.png",scene.transform);
        var bar=PartnerAnchor.HealthBar(host,out var fill);
        owner.transform.localScale=Vector3.one*(2/owner.size.y);
        owner.transform.position=new Vector3(right?-2:2,-.4f)-owner.transform.TransformVector(owner.center);
        Rect place=default;
        for(int pass=0;pass<3;pass++)
        {
            camera.orthographicSize=pass==1?4:5;
            owner.transform.position+=Vector3.right*.15f;
            Physics.SyncTransforms();
            var before=owner.transform.position;
            Check(PartnerAnchor.Place(camera,owner.bounds,follower,Vector3.one,1,Vector2.zero,out place,out var center),"Layout failed");
            Physics.SyncTransforms();
            var point=camera.WorldToScreenPoint(follower.bounds.center);
            var edge=camera.WorldToScreenPoint(owner.bounds.max-Vector3.forward*owner.bounds.extents.z);
            Check(Math.Abs(point.x-edge.x+place.width/3)<.05f&&Math.Abs(place.yMin-edge.y)<.05f&&before==owner.transform.position,"Detached from owner");
            Check(Math.Abs(camera.WorldToScreenPoint(follower.bounds.max).y-camera.WorldToScreenPoint(follower.bounds.min).y-height/9f)<.05f,"Unexpected height");
            Check(Physics.Raycast(camera.ScreenPointToRay(point),out var hit)&&hit.collider==follower,"The native body is not selectable");
            Check(RectTransformUtility.ScreenPointToLocalPointInRectangle(host,place.min,camera,out var min)&&
                RectTransformUtility.ScreenPointToLocalPointInRectangle(host,place.max,camera,out _),"Canvas mapping");
            RectTransformUtility.ScreenPointToLocalPointInRectangle(host,place.max,camera,out var max);
            PartnerAnchor.ShowHealth(bar,fill,Rect.MinMaxRect(min.x,min.y,max.x,max.y),1,pass==0?1:pass==1?0:.56f);
            Check(Mathf.Abs(fill.localScale.y-(pass==0?1:pass==1?0:.56f))<.01f&&fill.pivot.y==0&&!fill.GetComponent<Image>().raycastTarget,"HP fill");
        }
        foreach(var kind in new[]{"Attack","Interference","Recovery"})
        {
            var shift=PartnerAnchor.Focus(kind,Vector2.right,.16f,out float pulse);
            Check(pulse>1&&Math.Abs(shift.magnitude-(kind=="Attack"?70:kind=="Interference"?45:12))<.01f,"Focus distance");
            Check(PartnerAnchor.Focus(kind,Vector2.right,.5f,out pulse)==Vector2.zero&&pulse==1,"Focus did not finish");
        }
        Save(camera,buffer,"-partner-"+width);
        owner.gameObject.SetActive(false);follower.gameObject.SetActive(false);bar.gameObject.SetActive(false);
        var sheet=new SceneSheet(510,410,"DPT 统计","Dpt");
        sheet.Tabs(69,new[]{("Run","本局累计"),("Latest","最近战斗")},"Run");
        sheet.Label("本局累计",24,113,340,37,19,SceneInk.Gold);
        sheet.Label("已记 0 回合",362,113,124,37,18,SceneInk.Soft,1);
        sheet.ScoreLine(149,"0","—");
        sheet.Label("等待首个可核实的回合起点",23,192,464,48,19,SceneInk.Soft,0);
        sheet.Label("实扣生命 0   ·   破盾 0",20,315,470,38,18,SceneInk.Soft,0);
        sheet.Button("History","查看历史",77,355,123,38);
        sheet.Button("Refresh","刷新",355,355,124,38);
        float x=right?w-88:18,y=right?h*.13f:h*.87f-70;
        var anchor=ToolboxLayout.Place(w,h,x,y,70,76,right,sheet.Width,sheet.Height);
        Check(anchor.X>=9&&anchor.X+sheet.Width*anchor.Scale<=w-9&&
            (right?anchor.Y>=y+81:anchor.Y+sheet.Height*anchor.Scale<=y-11),"Dock side");
        var detail=SceneSurface.Child(host,"Detail");
        SceneSurface.Place(detail,anchor.X,h-anchor.Y-sheet.Height*anchor.Scale,sheet.Width,sheet.Height);
        detail.localScale=new Vector3(anchor.Scale,anchor.Scale,1);
        var surface=SceneSurface.Create(detail,null,_=>{});
        surface.Bind(sheet);
        // No game TMP atlas in the isolated editor. Keep the production text slots,
        // but populate them with Unity Text and the exported HarmonyOS source font.
        foreach(var label in detail.GetComponentsInChildren<TMPro.TMP_Text>(true))
        {
            label.enabled=false;
            var slot=SceneSurface.Child(label.transform,"Preview");
            slot.anchorMin=Vector2.zero;slot.anchorMax=Vector2.one;slot.offsetMin=slot.offsetMax=Vector2.zero;
            var text=slot.gameObject.AddComponent<Text>();text.font=font;text.text=label.text;text.color=label.color;
            text.fontSize=(int)label.fontSizeMax;text.resizeTextForBestFit=true;text.resizeTextMinSize=14;text.resizeTextMaxSize=text.fontSize;
            text.alignment=label.alignment==TMPro.TextAlignmentOptions.MidlineLeft?TextAnchor.MiddleLeft:
                label.alignment==TMPro.TextAlignmentOptions.MidlineRight?TextAnchor.MiddleRight:TextAnchor.MiddleCenter;
        }
        var strip=SceneSurface.Child(host,"Tools");
        SceneSurface.Place(strip,right?x-166:x+76,h-y-73,160,76);SceneSurface.Frame(strip,SceneFrame.Kind.Panel);
        for(int i=0;i<3;i++)
        {
            var tile=SceneSurface.Child(host,"Button");
            float pos=i==0?x:right?x-10-64-(i-1)*76:x+80+(i-1)*76;
            SceneSurface.Place(tile,pos,h-y-(i==0?70:67),i==0?70:64,i==0?70:64);
            SceneSurface.Frame(tile,SceneFrame.Kind.Tile).Bind(SceneFrame.Kind.Tile,i<2);
            var icon=SceneSurface.Child(tile,"Icon");
            SceneSurface.Place(icon,7,7,i==0?56:50,i==0?56:50);
            if(i!=0)SceneSurface.Frame(icon,SceneFrame.Kind.Glyph,false,i==1?"Dpt":"Book");
            else
            {
                var png=new Texture2D(2,2);png.LoadImage(File.ReadAllBytes(Path.Combine(root,"src/resource/Core/GUI/Floating/toolbox.png")));
                icon.gameObject.AddComponent<RawImage>().texture=png;
            }
        }
        Save(camera,buffer,"-map-"+width);
        camera.targetTexture=null;buffer.Release();Object.DestroyImmediate(buffer);Object.DestroyImmediate(scene);
    }
    private static void Save(Camera camera,RenderTexture target,string suffix)
    {
        Canvas.ForceUpdateCanvases();camera.Render();
        var previous=RenderTexture.active;RenderTexture.active=target;
        var pixels=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
        pixels.ReadPixels(new Rect(0,0,target.width,target.height),0,0);pixels.Apply();
        File.WriteAllBytes(output+suffix+".png",pixels.EncodeToPNG());
        RenderTexture.active=previous;Object.DestroyImmediate(pixels);
    }
}
