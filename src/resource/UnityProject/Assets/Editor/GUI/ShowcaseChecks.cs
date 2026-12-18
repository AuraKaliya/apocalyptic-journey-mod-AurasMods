using System;
using System.IO;
using System.Linq;
using Aura.Gui.Preview;
using Aura.Core.Presentation;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        public static void ExportShowcases()
        {
            if(!Showcase.HasData)throw new InvalidDataException("Generate isolated settings data with Test.ps1 -Case unity-studio first.");
            CreateStage(SettingsPath,ShowcaseStage.Page.Settings);
            CreateStage(GalleryPath,ShowcaseStage.Page.Components);
            foreach(var path in new[]{SettingsPath,GalleryPath})
            {
                var scene=EditorSceneManager.OpenPreviewScene(path);
                try
                {
                    var root=scene.GetRootGameObjects().Single(go=>go.GetComponent<ShowcaseStage>());
                    var stage=root.GetComponent<ShowcaseStage>();
                    var canvas=root.GetComponent<Canvas>();
                    var camera=new GameObject("Capture").AddComponent<Camera>();
                    SceneManager.MoveGameObjectToScene(camera.gameObject,scene);
                    camera.scene=scene;
                    camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=new Color32(10,8,26,255);
                    camera.orthographic=true;camera.orthographicSize=540;
                    camera.transform.position=Vector3.back*100;
                    canvas.renderMode=RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera=camera;canvas.planeDistance=100;
                    var scaler=root.GetComponent<CanvasScaler>();
                    if(scaler.screenMatchMode!=CanvasScaler.ScreenMatchMode.Expand)throw new InvalidDataException("Free aspect needs Expand scaling");
                    scaler.enabled=false;
                    canvas.scaleFactor=1;
                    using var view=new Showcase(stage);
                    view.Capture(canvas,camera,path==GalleryPath);
                }
                finally{EditorSceneManager.ClosePreviewScene(scene);}
            }
            Debug.Log("[CoreCommon] Both editable showcase scenes passed.");
        }

        sealed partial class Showcase
        {
            public static bool HasData=>new[]{"SettingsFields","RoleOverview","RoleSelection","MaterialOverview","MaterialPreview","Settings-records","Settings-logs",
                "Settings-engine","Settings-commands","Settings-storage","Settings-trace","Settings-session","Settings-form-data","Settings-logs-disabled",
                "RoleInitial","RoleOptions","RoleHeroAlpha","RoleHeroGamma","RoleGeneral","RoleApplied","SourceDirectory","MaterialSecond","MaterialSounds","MaterialSoundChoice"}.All(Exists);
            public void Capture(Canvas canvas,Camera camera,bool isGallery)
            {
                void Require(bool valid,string why)
                {
                    if(!valid)throw new InvalidDataException(PageName+" / "+why);
                }
                void Paint(string name)
                {
                    Render(camera,canvas,name,verify:_=>
                    {
                        Require(content.rect.width>=1919,"canvas "+content.rect);
                        Require(content.GetComponentsInChildren<Text>().Count(t=>t.text.Length>0)>3,"no labels");
                    });
                if(isGallery||name.StartsWith("SettingsShowcase-Detail-",StringComparison.Ordinal)||name is "SettingsShowcase" or "SettingsShowcase-Expanded"
                    or "SettingsShowcase-media" or "SettingsShowcase-Unlimited" or "SettingsShowcase-Editing")
                    {
                        canvas.scaleFactor=.5f;
                        Render(camera,canvas,name+"-Small",960,540);
                        canvas.scaleFactor=1;
                    }
                }
                void CheckFit(string name)
                {
                    foreach(var size in new[]{new Vector2Int(2520,1080),new Vector2Int(1280,960)})
                    {
                        canvas.scaleFactor=Mathf.Min(size.x/1920f,size.y/1080f);
                        Render(camera,canvas,name+"-"+size.x+"x"+size.y,size.x,size.y,_=>
                        {
                            var screen=(RectTransform)canvas.transform;
                            Require(screen.rect.width>=1919&&screen.rect.height>=1079,"reference content cropped at "+size);
                        });
                    }
                    canvas.scaleFactor=1;
                }
                Show(isGallery);
                if(isGallery)
                {
                    Paint("ComponentShowcase");
                    var controls=content.Find("ControlSheet");
                    Require(controls.Find("State5").GetComponent<CanvasGroup>().alpha<.6f,"disabled appearance");
                    Require(controls.Find("Check2").GetComponent<CommonSkin>().Mixed,"mixed checkbox");
                    Require(controls.Find("Action1/LeadingFloret").GetComponent<Image>().sprite.name=="PrimaryFloret","primary inlay");
                    Require(controls.Find("Action2").GetComponent<Image>().sprite.name=="DangerFace","danger face");
                    Require(controls.Find("State3/Focus").gameObject.activeInHierarchy,"focus corners");
                    Require(controls.Find("Action0").GetComponent<RectTransform>().rect.height==52,"visible button height");
                    CheckFit("ComponentShowcase");
                    foreach(var step in new[]{1,2,3,4})
                    {
                        Choose(step);Paint("ComponentShowcase-"+step);
                        if(step==1)
                        {
                            var poses=content.Find("CardStates");
                            Require(poses&&poses.GetComponent<CanvasGroup>().blocksRaycasts==false,"comparison cards took input");
                            for(int i=0;i<6;i++)
                            {
                                var face=(RectTransform)poses.Find("State"+i);
                                Require(face&&Mathf.Abs(face.rect.height-72)<1&&face.GetComponent<Image>().sprite.name==
                                    (i is 0 or 1 or 4 or 5?"ToolCardRaised":"ToolCardFace"),"comparison face "+i);
                            }
                            Require(poses.Find("State5").GetComponentsInChildren<CommonSkin>().Any(s=>s.Face==ControlFace.ToolRestore),
                                "comparison lost the registered personal override");
                        }
                        if(step==2)
                        {
                            foreach(var dialog in new[]{"ConfirmDialog","ReplaceDialog"})
                                Require(content.Find("SourceExamples/Dialogs/"+dialog+"/Confirm").GetComponent<Image>().sprite.name=="DangerFace","unsafe dialog style");
                        }
                        if(step is 3 or 4)
                        {
                            int total=step==3?4:WindowSamples.Length;
                            for(int i=1;i<total;i++)
                            {
                                content.Find("Sample-"+i).GetComponent<Button>().onClick.Invoke();
                                Paint("ComponentShowcase-"+step+"-"+i);
                            }
                        }
                    }
                    return;
                }
                Paint("SettingsShowcase");
                CheckFit("SettingsShowcase");
                if(!HasData)throw new InvalidDataException("Missing UI snapshot");
                var slot=content.Find("Windows/setting") as RectTransform;
                Require(slot&&slot.rect.size==new Vector2(962,874),"native slot");
                var entries=sample.Values.Where(p=>p.Resource=="tool.card").ToArray();
                int fixedCount=directory.categories.Sum(c=>c.groups.Length);
                Require(entries.Length>=fixedCount,"missing registered cards");
                int Visible()=>entries.Count(c=>nodes[c.Key].gameObject.activeInHierarchy);
                void Click(string key)
                {
                    var b=nodes[key].GetComponent<Button>();
                    Require(b&&b.interactable&&b.gameObject.activeInHierarchy,"button unavailable "+key);
                    b.onClick.Invoke();
                }
                Require(category=="all"&&Visible()==entries.Length&&!nodes["Details/gameplay/refresh"].gameObject.activeSelf,"first entry must be collapsed");
                Click("Category/gameplay");
                Require(Visible()==6,"gameplay membership");
                Click("Fold/gameplay/refresh");
                Paint("SettingsShowcase-Expanded");
                var caption=nodes["ModuleTitle/gameplay/refresh/Title"].GetComponentInChildren<Text>();
                var rect=caption.rectTransform;
                var arrow=nodes["Fold/gameplay/refresh"].Find("ToolGlyph");
                float gap=rect.InverseTransformPoint(arrow.position).x-rect.rect.xMin-caption.preferredWidth;
                Require(gap>2&&gap<36,"disclosure detached from title "+gap);
                var refreshCard=nodes["Module/gameplay/refresh"];
                Require(refreshCard.GetComponent<Image>().sprite.name=="ToolCardOpen"&&
                    nodes["Details/gameplay/refresh"].GetComponent<Image>().sprite.name=="ToolCardWell"&&
                    !nodes["ModuleTitle/gameplay/refresh/Hint"].gameObject.activeSelf,"expanded face, well or summary");
                Require(Mathf.Abs(refreshCard.rect.height-144)<1&&Mathf.Abs(nodes["Module/gameplay/cards"].rect.height-72)<1,
                    "tool card heights changed");
                Require(Mathf.Abs(caption.fontSize-23)<1&&nodes["ModuleTitle/gameplay/meal/Hint"].GetComponentInChildren<Text>().fontSize==18,
                    "tool title or summary size");
                Require(nodes["Details/gameplay/refresh"].gameObject.activeInHierarchy,"stepper missing");
                Click(sample["Stepper/AuraTools/Tools.RefreshLimit"].Children[2].Key);
                Require(refresh==2,"step failed");
                var number=nodes[sample["Stepper/AuraTools/Tools.RefreshLimit"].Children[1].Key].GetComponentInChildren<InputField>();
                number.text="999";
                Paint("SettingsShowcase-Editing");
                Require(((RectTransform)number.transform).rect.width>=90&&number.transform.parent.Find("CancelValue").gameObject.activeInHierarchy,"three digit input clipped");
                number.transform.parent.Find("CancelValue").GetComponent<Button>().onClick.Invoke();
                Require(number.text=="2"&&refresh==2,"cancel changed number");
                number.onSubmit.Invoke("1000");
                Require(refresh==2,"out of range must be rejected");
                number.onSubmit.Invoke("1");
                Require(refresh==1,"confirmed number ignored");
                var caps=sample["Stepper/AuraTools/Tools.RefreshLimit"].Children;
                Click(caps[3].Key);
                var symbol=number.textComponent.transform.parent.Find("UnlimitedValue");
                Require(refresh==0&&number.text=="0"&&symbol&&symbol.gameObject.activeInHierarchy,"unlimited display changed the stored number");
                Paint("SettingsShowcase-Unlimited");
                Click(caps[2].Key);
                Require(refresh==1&&number.text=="1"&&!symbol.gameObject.activeSelf,$"unlimited + must restore one. Value {refresh}, editor {number.text}, symbol {symbol.gameObject.activeSelf}");
                Click("Fold/gameplay/refresh");
                Require(!nodes["Details/gameplay/refresh"].gameObject.activeInHierarchy,"fold failed");
                Require(nodes["ModuleTitle/gameplay/refresh/Hint"].gameObject.activeSelf&&
                    refreshCard.GetComponent<Image>().sprite.name=="ToolCardFace","collapse failed to restore the card");
                var field=nodes["DirectorySearch"].Find("Viewport").GetComponent<InputField>();
                field.text="在房间中同步像素表情";
                Require(Visible()==1&&nodes["Details/media/emoji"].gameObject.activeInHierarchy,"temporary emoji sharing row");
                Paint("SettingsShowcase-Search");
                var master=nodes[sample["Actions/media/emoji"].Children[1].Key];
                var sharing=nodes[sample["Row/field:Core/Emoji.Share"].Children[1].Key];
                Require(Mathf.Abs(master.position.x-sharing.position.x)<1,"search switch column drifted");
                field.text="";
                Require(!nodes["Fold/media/emoji"].gameObject.activeSelf&&!nodes["Details/media/emoji"].gameObject.activeSelf,"temporary disclosure leaked");
                field.text="角色皮肤";Require(Visible()>0&&Visible()<entries.Length,"search filter");
                field.text="没有此项";Require(Visible()==0,"empty results");
                field.text="";Require(Visible()==6,"search return");
                field.text="角色皮肤";Click("Category/gameplay");
                Require(Visible()==6&&!nodes["DirectorySearch"].Find("Clear").gameObject.activeSelf,"search clear on category");
                foreach(var c in directory.categories)
                {
                    Click("Category/"+c.id);
                    Require(Visible()==entries.Count(item=>c.id=="all"||item.Key.StartsWith("Module/"+c.id+"/",StringComparison.Ordinal)),c.id);
                    Paint("SettingsShowcase-"+c.id);
                }
                CheckOpening(Click,Paint,Require);
                Click("Category/media");
                Click("Open/tool:AuraTools/Media.Skin");
                Paint("SettingsShowcase-Detail-Roles");
                Click("Registered/HeroBeta");
                Require(!nodes["Save"].GetComponent<Button>()||!nodes["Save"].GetComponent<Button>().interactable,"unselected skin was applicable");
                Click("Pick/AuraTools/Alt");
                Paint("SettingsShowcase-Detail-Portrait");
                Click("ShowOptions");
                Require(nodes.ContainsKey("Backup")&&nodes["ShowOptions"].GetComponent<CommonSkin>().Selected,"disclosure lost its State");
                Click("ShowOptions");
                Click("Save");Back();
                Require(!currentOriginal,"preview selection was lost");
                Click("Registered/HeroBeta");Click("Reset");Back();
                Require(currentOriginal,"removing the example selection did not restore the original");
                Click("Subject");Back();
                Back();
                Require(category=="media"&&Visible()==8,"detail return");
                Click("Category/records");
                Click(sample["Actions/records/data"].Children[1].Key);
                Click("Open/page:records");
                Require(!nodes["DisabledTool"].gameObject.activeSelf,"record status");
                Paint("SettingsShowcase-Detail-Records");
                var cap=nodes["Stepper/Core/Records.MaxAdventures"];
                var options=nodes["Options/field:Core/Records.Detail"];
                Require(Math.Abs(cap.TransformPoint(cap.rect.min).x-options.TransformPoint(options.rect.min).x)<1,"field column drift");
                cap.GetChild(0).GetComponent<Button>().onClick.Invoke();
                Require(confirmation&&cancelPending!=null,"missing retention consent");
                Paint("SettingsShowcase-Confirm");
                Back();
                Require(!confirmation&&cap.GetComponentInChildren<InputField>().text=="200","retention cancel");
                Click(sample["Options/field:Core/Records.Detail"].Children[0].Key);
                Back();
                Require(nodes["ModuleTitle/records/data/Hint"].GetComponentInChildren<Text>().text.Contains("基础"),"record result");
                Click("Category/system");Click("Open/page:logs");
                Paint("SettingsShowcase-Detail-Logs");
                Click("LogGroup/engine");
                Paint("SettingsShowcase-Detail-Engine");
                Click(sample["EngineOptions"].Children[3].Key);
                Require(switches["Toggle/Core/Diagnostics.UnityLog"],"engine log checkbox");
                Click("LogGroup/storage");
                Paint("SettingsShowcase-Detail-Storage");
                var retained=nodes["Stepper/Core/Diagnostics.Retained"];
                retained.GetChild(0).GetComponent<Button>().onClick.Invoke();
                Require(confirmation&&cancelPending!=null,"missing log cleanup consent");
                Back();
                Require(retained.GetComponentInChildren<InputField>().text=="10","log cleanup cancellation changed a value");
                Back();
                if(!nodes["Open/page:sources"].gameObject.activeInHierarchy)Click("Fold/system/health");
                Click("Open/page:sources");
                Click("BrowseMaterials");
                Paint("SettingsShowcase-Detail-Materials");
                string third=sample["ResourceGrid"].Children[2].Children[0].Key;
                Click(third);
                Paint("SettingsShowcase-Detail-Preview");
                Click("MaterialPlay");
                Require(detail=="MaterialOverview"&&nodes.ContainsKey(third),"lost source after image preview");
                Click("ResourceNext");
                Require(detail=="MaterialSecond","material pagination");
                Click("ResourcePrev");
                var search=nodes["ResourceSearch"].Find("Viewport").GetComponent<InputField>();
                search.text="炽冕";
                var first=sample["ResourceGrid"].Children[0].Children[0].Key;
                Click(first);Require(illustration==23,"filtered material opened an unrelated image");
                Back();Require(materialQuery=="炽冕"&&detail=="MaterialOverview","image return dropped its search");
                Back();Require(materialQuery==""&&detail=="MaterialOverview","Escape skipped material search");
                Click("MaterialSounds");
                Require(nodes.ContainsKey("MaterialEmpty")&&!nodes.ContainsKey("Media"),"automatically played a sound");
                Back();Require(detail=="SourceDirectory","materials did not return to sources");
                Back();Back();Back();
                Require(category=="all"&&query.Length==0&&foldedOpen.Count==0,"reopen state");
            }
        }
    }
}
