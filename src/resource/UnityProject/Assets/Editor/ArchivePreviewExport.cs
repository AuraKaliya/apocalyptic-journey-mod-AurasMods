using System;
using System.IO;
using Aura.Gui.Preview;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        // Render only the authored layout, in an editor process. No player, input, profile or mod assemblies.
        public static void ExportLayout()
        {
            if(!Application.isBatchMode)throw new InvalidOperationException("Use Build-Gui.ps1 -Task Preview");
            EditorSceneManager.OpenScene(Scene,OpenSceneMode.Single);
            var guide=Object.FindAnyObjectByType<ArchiveLayoutPreview>();
            var canvas=guide.GetComponent<Canvas>();
            guide.GetComponent<CanvasScaler>().enabled=false;
            Render(canvas,856,936,"ArchiveLayout",guide.Draw);
            EditorSceneManager.OpenScene(BookScene,OpenSceneMode.Single);
            var preview=Object.FindAnyObjectByType<SpiritBookPreview>();
            preview.GetComponent<CanvasScaler>().enabled=false;
            foreach(SpiritBookPreview.Spread spread in Enum.GetValues(typeof(SpiritBookPreview.Spread)))
                Render(preview.GetComponent<Canvas>(),1920,1080,"Spirit"+spread,()=>preview.Draw(spread));
            Render(preview.GetComponent<Canvas>(),1920,1080,"SpiritChangeEquipment",
                ()=>preview.Draw(SpiritBookPreview.Spread.Inventory,true));
            foreach(string name in new[]{"Character","Familiar"})
            {
                EditorSceneManager.OpenScene("Assets/Preview/"+name+"Archive.unity",OpenSceneMode.Single);
                var profile=Object.FindAnyObjectByType<SpiritBookPreview>();
                profile.GetComponent<CanvasScaler>().enabled=false;
                var sections=name=="Character"?CharacterSections:FamiliarSections;
                for(int i=0;i<sections.Length;i++)
                    Render(profile.GetComponent<Canvas>(),1920,1080,name+sections[i],()=>profile.DrawProfile(i));
            }
        }
        static void Render(Canvas canvas,int width,int height,string name,Action draw)
        {
            var camera=new GameObject("Paper camera").AddComponent<Camera>();
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=new Color32(42,32,43,255);
            camera.orthographic=true;
            camera.orthographicSize=height*.5f;
            camera.transform.position=Vector3.back*100;
            var target=RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
            var output=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            var prior=RenderTexture.active;
            try
            {
                camera.targetTexture=target;
                canvas.renderMode=RenderMode.ScreenSpaceCamera;
                canvas.worldCamera=camera;
                canvas.planeDistance=100;
                canvas.scaleFactor=1;
                draw();
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active=target;
                output.ReadPixels(new Rect(0,0,target.width,target.height),0,0);
                output.Apply();
                var path=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui",name+".png"));
                LibraryArtwork.WriteChanged(path,output.EncodeToPNG());
                Debug.Log("[LibraryGUI] Rendered editor layout "+path);
            }
            finally
            {
                RenderTexture.active=prior;
                camera.targetTexture=null;
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(output);
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}
