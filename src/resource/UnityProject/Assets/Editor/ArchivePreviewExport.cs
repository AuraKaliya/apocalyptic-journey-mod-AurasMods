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
            EditorSceneManager.OpenScene(CharacterScene,OpenSceneMode.Single);
            var profile=Object.FindAnyObjectByType<CharacterBookPreview>();
            profile.GetComponent<CanvasScaler>().enabled=false;
            for(int i=0;i<CharacterSections.Length;i++)
                Render(profile.GetComponent<Canvas>(),1920,1080,"Character"+CharacterSections[i],()=>profile.DrawProfile(i));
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
