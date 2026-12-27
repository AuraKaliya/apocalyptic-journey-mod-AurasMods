using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    internal static partial class BattlePresentationChecks
    {
        static void VerifyFamiliar(Assembly core)
        {
            var scene = new GameObject("Familiar test");
            var owned = new List<Object>();
            string root = Path.GetFullPath(Path.Combine(Application.dataPath,"../../../.."));
            string art = Path.Combine(root,"src/resource/Terrias/Resources");
            Transform Child(Transform parent,string name)
            {
                var node = new GameObject(name) { layer = 30 };
                node.transform.SetParent(parent,false);
                return node.transform;
            }
            Texture2D Load(string path)
            {
                var texture = new Texture2D(2,2,TextureFormat.RGBA32,false);
                owned.Add(texture);
                Check(texture.LoadImage(File.ReadAllBytes(path)),path);
                return texture;
            }
            SpriteRenderer Draw(Transform node,Texture2D texture,float ppu,int order)
            {
                var image = Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,ppu);
                owned.Add(image);
                var renderer = node.gameObject.AddComponent<SpriteRenderer>();
                renderer.sprite = image;
                renderer.sortingOrder = order;
                return renderer;
            }
            var previous = RenderTexture.active;
            RenderTexture target = null;
            IDisposable portrait = null;
            try
            {
                var camera = Child(scene.transform,"Camera").gameObject.AddComponent<Camera>();
                camera.enabled = false;
                camera.transform.position = new Vector3(0,0,-5);
                camera.fieldOfView = 95;
                camera.aspect = 16f/9;
                camera.cullingMask = 1<<30;
                var player = Child(scene.transform,"Player");
                player.gameObject.AddComponent<SortingGroup>();
                player.position = new Vector3(-3.5f,-.6f,0);
                var body = Child(player,"body");
                var group = body.gameObject.AddComponent<SortingGroup>();
                group.sortAtRoot = true;
                group.sortingOrder = 4;
                var role = Draw(body,Load(Path.Combine(art,"Characters/Wuna/Skins/WhiteSun/Idle/001.png")),100,20);
                var foot = Child(player,"bottom");
                foot.localPosition = Vector3.down*1.2f;
                var box = player.gameObject.AddComponent<BoxCollider>();
                box.size = new Vector3(1.35f,2.16f,1);
                var poster = Load(Path.Combine(art,"Travel/Raven/Poster.png"));
                var type = core.GetType(Media+"WorldPortrait",true);
                portrait = (IDisposable)Activator.CreateInstance(type,Instance,null,
                    new object[]{Child(body,"Companion"),role,poster.width,poster.height},null);
                object Call(string method,params object[] args) => type.GetMethod(method,Instance).Invoke(portrait,args);
                bool Sync() => (bool)Call("Sync");
                void Place() { Call("PlaceBattle",box,foot,camera); Check(Sync(),"active familiar"); }
                var uv = new Rect(0,0,1,1);
                Call("SetFrame",poster,uv);
                Place();
                var pet = body.GetComponentInChildren<MeshRenderer>();
                var mesh = pet.GetComponent<MeshFilter>().sharedMesh;
                var material = pet.sharedMaterial;
                var initial = pet.bounds;
                Check(pet.GetComponentInParent<SortingGroup>()==group && pet.sortingOrder==role.sortingOrder &&
                    pet.gameObject.layer==role.gameObject.layer && pet.GetComponent<Collider>()==null,"familiar sorting and input");
                Check(initial.max.x<role.transform.position.x && Mathf.Abs(initial.min.y-foot.position.y)<.001f &&
                    initial.size.y>.4f && initial.size.y<.46f,"familiar size and ground");
                body.localScale = new Vector3(-1,1,1);
                role.sortingOrder = 21;
                role.gameObject.layer = 6;
                Place();
                Check(pet.bounds.center==initial.center && pet.transform.lossyScale.x>0 &&
                    pet.gameObject.layer==6 && pet.sortingOrder==21,"pose flip, layer or order");
                box.size = Vector3.one;
                player.position = new Vector3(-9.3f,0,0);
                Place();
                Check(pet.bounds.min.x>player.position.x && Mathf.Abs(pet.bounds.size.y-.25f)<.001f,"left edge or small actor");
                role.forceRenderingOff = true;
                Check(!Sync() && !pet.enabled,"hidden by host");
                role.forceRenderingOff = false; role.enabled = false;
                Check(!Sync() && !pet.enabled,"grave");
                role.enabled = true; role.color = Color.clear;
                Check(!Sync() && !pet.enabled,"transparent role");
                role.color = new Color(1,1,1,.4f);
                Check(Sync() && pet.enabled && Mathf.Abs(material.color.a-.4f)<.001f,"role fade or revive");
                body.gameObject.SetActive(false);
                Check(!pet.gameObject.activeInHierarchy,"disabled role");
                body.gameObject.SetActive(true);
                role.gameObject.layer = 30; role.color = Color.white; body.localScale = Vector3.one;
                box.size = new Vector3(1.35f,2.16f,1);
                player.position = new Vector3(-3.5f,-.6f,0);
                Place();
                if (SystemInfo.graphicsDeviceType!=GraphicsDeviceType.Null)
                {
                    target = RenderTexture.GetTemporary(1440,810,24,RenderTextureFormat.ARGB32);
                    camera.targetTexture = target;
                    var backdrop = Draw(Child(scene.transform,"Field"),Load(Path.Combine(art,"Media/Scenery/scorching_canopy.png")),70,-1);
                    backdrop.transform.position = Vector3.down*.3f;
                    var card = Draw(Child(scene.transform,"Card"),Load(Path.Combine(Preview.HostReference.Assets,
                        "Resources/icon/cardtemplate/卡背full.png")),75,0);
                    card.gameObject.AddComponent<SortingGroup>().sortingOrder = 6;
                    card.transform.position = new Vector3(-3.96f,-3,0);
                    var crop = new Texture2D(400,300,TextureFormat.RGB24,false);
                    owned.Add(crop);
                    Color32[] Capture(string name)
                    {
                        // Direct edit-mode renders have no player loop to commit newly created groups.
                        SortingGroup.UpdateAllSortingGroups();
                        camera.Render();
                        RenderTexture.active = target;
                        crop.ReadPixels(new Rect(220,205,400,300),0,0);
                        RenderTexture.active = previous;
                        crop.Apply();
                        if(name!=null) File.WriteAllBytes(Path.Combine(root,"build/gui/Familiar-"+name+".png"),crop.EncodeToPNG());
                        return crop.GetPixels32();
                    }
                    // The card beats the group (4), but not its members (21) if either escapes the group.
                    card.enabled = false;
                    var visible = Capture("Battle");
                    Call("Hide");
                    Check(!visible.SequenceEqual(Capture(null)),"empty familiar render");
                    Sync();
                    card.enabled = true;
                    var covered = Capture("Card");
                    Call("Hide");
                    Check(covered.SequenceEqual(Capture(null)) && !covered.SequenceEqual(visible),"familiar above held card");
                    group.sortingOrder = 13;
                    body.localScale *= 2;
                    Place();
                    var action = Capture(null);
                    Call("Hide");
                    Check(!action.SequenceEqual(Capture(null)) && Mathf.Abs(pet.bounds.size.y-2*initial.size.y)<.001f,
                        "action did not carry the familiar with the actor");
                    group.sortingOrder = 4;
                    body.localScale = Vector3.one;
                    Place();
                    camera.targetTexture = null;
                }
                var frame = new RenderTexture(64,64,0);
                owned.Add(frame);
                Call("SetFrame",frame,uv); Sync();
                Check(material.mainTexture==frame && pet.enabled && pet.bounds==initial,"animated texture changed placement");
                Object.DestroyImmediate(player.gameObject);
                portrait.Dispose();
                Check(!pet && !mesh && !material && poster && frame,"familiar lifetime or borrowed texture");
                Debug.Log("[CoreMedia] PASS familiar size, sorting, flip, visibility, frame handover and release");
            }
            finally
            {
                portrait?.Dispose();
                RenderTexture.active = previous;
                Object.DestroyImmediate(scene);
                if(target!=null) RenderTexture.ReleaseTemporary(target);
                for(int i=owned.Count-1;i>=0;i--) Object.DestroyImmediate(owned[i]);
            }
        }
    }
}
