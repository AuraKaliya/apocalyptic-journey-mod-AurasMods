using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Edition = Aura.Gui.Preview.Galaxy.GalaxyCard.Edition;

namespace Aura.Gui.Preview.Galaxy
{
    public static class GalaxyReview
    {
        const string PathInProject = "Assets/Preview/GalaxyFoil/GalaxyFoil.unity";
        static string Output => Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/GalaxyFoil"));

        [MenuItem("Aura/GUI/银河战力党卡牌母版")]
        public static void Open()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(PathInProject);
            Selection.activeObject = Object.FindFirstObjectByType<GalaxyFoilStage>();
        }

        // Batch-only, from the saved scene. Do not save proof angles into its instances.
        public static void Render()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch proof only");
            EditorSceneManager.OpenScene(PathInProject);
            var stage = Object.FindFirstObjectByType<GalaxyFoilStage>();
            if (stage.cards.Length != 3 || stage.controls.Length != 5) throw new InvalidDataException("Missing prints or controls");
            foreach (var card in stage.cards)
            {
                if (!PrefabUtility.IsPartOfPrefabInstance(card) || !card.fullArt.texture || !card.relief.texture)
                    throw new InvalidDataException(card.name);
                foreach (var layer in new[] {card.frame,card.relief,card.fullArt})
                    if (!layer.material || ShaderUtil.ShaderHasError(layer.material.shader))
                        throw new InvalidDataException(card.name+" / "+layer.name);
            }
            Directory.CreateDirectory(Output);
            var camera = stage.lens;
            camera.aspect = 16f/9;
            camera.fieldOfView = 2*Mathf.Rad2Deg*Mathf.Atan(540f / -camera.transform.position.z);
            byte[] Capture(string name, Edition edition, bool frame=true, bool fx=true, float x=0, float y=0,
                int width=1920, int height=1080, Action arrange=null)
            {
                stage.edition = edition;
                stage.surfaceFoil = fx;
                stage.themeFrame = frame;
                stage.previewX = x;
                stage.previewY = y;
                stage.Refresh();
                arrange?.Invoke();
                Canvas.ForceUpdateCanvases();
                var rt = RenderTexture.GetTemporary(width,height,24,RenderTextureFormat.ARGB32);
                var bitmap = new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
                var prev = RenderTexture.active;
                try
                {
                    camera.targetTexture = rt;
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)stage.transform);
                    Canvas.ForceUpdateCanvases();
                    camera.Render();
                    RenderTexture.active = rt;
                    bitmap.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);
                    bitmap.Apply();
                    File.WriteAllBytes(Path.Combine(Output,name+".png"),bitmap.EncodeToPNG());
                    return bitmap.GetRawTextureData();
                }
                finally
                {
                    RenderTexture.active = prev;
                    camera.targetTexture = null;
                    RenderTexture.ReleaseTemporary(rt);
                    Object.DestroyImmediate(bitmap);
                }
            }
            Capture("Original",Edition.Original);
            Capture("Relief",Edition.Relief);
            var full = Capture("FullArt",Edition.FullArt);
            var clean = Capture("Matte",Edition.FullArt,true,false);
            var bare = Capture("WithoutFrame",Edition.FullArt,false,true);
            var angled = Capture("Glance",Edition.FullArt,true,true,.72f,-.33f);
            Capture("ReliefGlance",Edition.Relief,true,true,-.71f,.46f);
            Capture("Small",Edition.FullArt,width:960,height:540);
            for (int k=0; k<stage.cards.Length; k++)
            {
                int x=150+570*k;
                int Changes(byte[] other, int offset, int width)
                {
                    int count=0;
                    for (int y=403; y<822; y++)
                    for (int n=0; n<width; n++)
                    {
                        int p=((y*1920)+x+offset+n)*3;
                        if (Math.Abs(full[p]-other[p])+Math.Abs(full[p+1]-other[p+1])+Math.Abs(full[p+2]-other[p+2])>14) count++;
                    }
                    return count;
                }
                int face=Changes(clean,60,360), border=Changes(bare,0,14), turn=Changes(angled,60,360);
                var card=stage.cards[k];
                if (face<1000 || border<1000 || turn<1000 || Changes(bare,60,360)>0)
                    throw new InvalidDataException("Check foil and frame independence for "+card.name);
                Debug.Log($"[Proof] {card.name} changed pixels, art {face}, rail {border}, pose {turn}");
            }
            foreach (var t in stage.GetComponentsInChildren<Text>())
            {
                var size=t.rectTransform.rect.size;
                if (t.preferredWidth<1 || t.preferredWidth>size.x+1 || t.preferredHeight>size.y+1 || t.cachedTextGenerator.vertexCount==0)
                    throw new InvalidDataException($"Check {t.name} {t.preferredWidth} x {t.preferredHeight} in {size}");
            }
            Capture("Editions",Edition.Relief,width:1800,height:1800,arrange:()=>Pair(stage));
            EditorSceneManager.OpenScene(PathInProject);
            Canvas.ForceUpdateCanvases();
            foreach (var label in Object.FindFirstObjectByType<GalaxyFoilStage>().GetComponentsInChildren<Text>())
                if (label.preferredWidth<1 || label.cachedTextGenerator.vertexCount==0)
                    throw new InvalidDataException("Empty after reopen: "+label.name);
            Debug.Log("[Proof] Reopened and verified text. Saved " + Output);
        }

        // A single camera exposure of six prefab instances, only for the side-by-side review.
        static void Pair(GalaxyFoilStage stage)
        {
            var root=stage.transform;
            var title=root.Find("ProofTools/Collection").GetComponent<Text>();
            root.Find("ProofTools").gameObject.SetActive(false);
            root.Find("Gestures").gameObject.SetActive(false);
            var sky=(RectTransform)root.Find("Night");
            sky.sizeDelta=new Vector2(3200,1800);
            stage.lens.aspect=1;
            stage.lens.fieldOfView=2*Mathf.Rad2Deg*Mathf.Atan(900f / -stage.lens.transform.position.z);
            for (int i=0;i<3;i++)
            {
                root.Find("Caption"+i).gameObject.SetActive(false);
                var top=stage.cards[i];
                ((RectTransform)top.transform).anchoredPosition=new Vector2((i-1)*570,410);
                var bottom=Object.Instantiate(top,root,false);
                ((RectTransform)bottom.transform).anchoredPosition=new Vector2((i-1)*570,-456);
                bottom.Present(Edition.FullArt,true,true,Vector2.zero);
            }
            for (int j=0;j<2;j++)
            {
                var label=Object.Instantiate(title,root,false);
                label.text=j==0?"立体精修":"满版异画";
                label.fontSize=39;
                label.rectTransform.localPosition=new Vector3(0,844-866*j,0);
            }
        }

        const string PlayKey = "GalaxyFoil.Batch";
        public static void Play()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch proof only");
            EditorSceneManager.OpenScene(PathInProject);
            SessionState.SetInt(PlayKey,1);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        static void Resume()
        {
            if (!Application.isBatchMode) return;
            EditorApplication.playModeStateChanged += state =>
            {
                if (SessionState.GetInt(PlayKey,0)==0) return;
                if (state==PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall+=Probe;
                if (state!=PlayModeStateChange.EnteredEditMode) return;
                bool ok=SessionState.GetInt(PlayKey,0)==2;
                SessionState.EraseInt(PlayKey);
                if(ok) Debug.Log("[Proof] Play Mode passed");
                EditorApplication.Exit(ok ? 0 : 1);
            };
        }

        static void Probe()
        {
            try
            {
                var s=Object.FindFirstObjectByType<GalaxyFoilStage>();
                Vector2 ScreenPoint(float x,float y) => s.lens.WorldToScreenPoint(new Vector3(x,y,0));
                void Click(int k) => s.Point(s.lens.WorldToScreenPoint(s.controls[k].position),true,.1f);
                void Check(bool ok,string step) { if(!ok) throw new InvalidDataException(step); }
                s.Refresh();
                Click(0);
                Check(s.cards.All(c=>c.original.activeInHierarchy && !c.frame.isActiveAndEnabled),"Original");
                Click(1);
                Check(s.cards.All(c=>c.relief.isActiveAndEnabled && !c.fullArt.isActiveAndEnabled),"Relief");
                Click(2);
                Check(s.cards.All(c=>c.fullArt.isActiveAndEnabled && !c.relief.isActiveAndEnabled),"FullArt");
                s.Point(ScreenPoint(-392,247),false,.42f);
                var first=s.cards[0].printRoot;
                var pose=first.localRotation;
                Check(Quaternion.Angle(Quaternion.identity,pose)>4 && s.cards[1].printRoot.localRotation==Quaternion.identity,"Separate poses");
                s.Point(ScreenPoint(-392,247),true,.1f);
                Click(3);
                Check(s.surfaceFoil && s.cards.All(c=>!c.frame.isActiveAndEnabled),"Frame off");
                Click(3);
                Click(4);
                Check(!s.surfaceFoil && s.cards.All(c=>c.frame.isActiveAndEnabled) && first.localRotation==pose,"Fixed pose");
                s.Point(ScreenPoint(-570,0),true,.6f);
                Check(Quaternion.Angle(Quaternion.identity,first.localRotation)<.1f,"Release");
                Canvas.ForceUpdateCanvases();
                Check(s.cards.All(c=>c.body.preferredWidth>0 && c.body.cachedTextGenerator.vertexCount>0),"Text");
                SessionState.SetInt(PlayKey,2);
            }
            catch (Exception e) {Debug.LogException(e);}
            finally {EditorApplication.ExitPlaymode();}
        }
    }
}
