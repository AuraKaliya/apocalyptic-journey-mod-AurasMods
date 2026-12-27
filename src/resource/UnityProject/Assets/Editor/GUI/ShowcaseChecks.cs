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
        public static void ExportShowcases()=>ExportShowcases(false);
        static void ExportShowcases(bool visualsOnly)
        {
            if(!Showcase.HasData)throw new InvalidDataException("Generate isolated settings data with Test.ps1 -Case unity-studio first.");
            CreateStage(SettingsPath,ShowcaseStage.Page.Settings);
            CreateStage(GalleryPath,ShowcaseStage.Page.Components);
            CreateStage(GamePath,ShowcaseStage.Page.Game);
            foreach(var path in visualsOnly?new[]{GamePath}:new[]{SettingsPath,GalleryPath,GamePath})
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
                    if(path==GamePath)view.CaptureGame(canvas,camera);else view.Capture(canvas,camera,path==GalleryPath);
                    if(visualsOnly)view.CaptureFieldPages(camera,canvas);
                }
                finally{EditorSceneManager.ClosePreviewScene(scene);}
            }
            Debug.Log("[CoreCommon] Editable showcase scene checks passed.");
        }

        sealed partial class Showcase
        {
            public static bool HasData=>new[]{"SettingsFields","MediaMusic","MediaEffects","MediaPicker","MediaVoice","MediaVoiceSettings","MediaOptions","MediaSkill","MediaCard","RoleOverview","RoleSelection","MaterialOverview","MaterialPreview","Settings-records","Settings-logs",
                "FieldSettingsCanopy","FieldSettingsGarden","FieldSettingsMoon","Settings-engine","Settings-commands","Settings-storage","Settings-trace","Settings-session","Settings-form-data","Settings-logs-disabled",
                "RoleInitial","RoleOptions","RoleHeroAlpha","RoleHeroGamma","RoleGeneral","RoleApplied","SourceDirectory","MaterialSecond","MaterialSounds","MaterialSoundChoice",
                "CardStudioWelcome","CardStudioTemplate"}.All(Exists)&&StudioExamples.All(item=>Exists(item.sample));
            public void CaptureFieldPages(Camera camera,Canvas canvas)
            {
                void Paint(string name)=>Render(camera,canvas,name);
                Show(false);nodes["Category/media"].GetComponent<Button>().onClick.Invoke();
                CaptureFieldSettings(Paint);
                Show(true);Choose(13);CaptureFieldGallery(Paint);
            }
            void CaptureFieldSettings(Action<string> paint)
            {
                void Fire(string key)=>nodes[key].GetComponent<Button>().onClick.Invoke();
                Fire("Open/tool:AuraTools/Media.Scenery");
                foreach(var id in FieldNames)
                {
                    Fire("FieldTarget/"+id);
                    var picture=nodes["FieldPreview"].GetComponentInChildren<RawImage>();
                    if(!picture||picture.raycastTarget||picture.texture is not RenderTexture target||!target.IsCreated()||!sample["FieldTarget/"+id].Selected)
                        throw new InvalidDataException("No live field "+id);
                    paint("SettingsShowcase-Detail-Field"+id);
                }
                nodes["Field/Intensity"].GetComponent<Slider>().value=.42f;
                Fire("Field/ReducedMotion");Fire("Field/Background");
                if(fieldStrength!=.42f||!FieldFlag("ReducedMotion")||FieldFlag("Background"))throw new InvalidDataException("Field settings");
                var texture=(RenderTexture)nodes["FieldPreview"].GetComponentInChildren<RawImage>().texture;
                texture.Release();
                var field=fields.Single();
                field.GetType().GetMethod("Tick",InstanceMethod).Invoke(field,new object[]{0f});
                if(!texture.IsCreated())throw new InvalidDataException("Static field lost after graphics reset");
                paint("SettingsShowcase-Detail-FieldEffects");
                Fire("Field/Background");Fire("Field/ReducedMotion");
                nodes["Field/Intensity"].GetComponent<Slider>().value=.8f;
                if(!nodes["Field/Restore"].GetComponent<Button>().interactable)throw new InvalidDataException("Explicit intensity default");
                Fire("Field/Restore");if(fieldStrength!=.8f||strengthOverride)throw new InvalidDataException("Field restore");
                Fire("Field/Enabled");Back();
                if(FieldFlag("Enabled")||fields.Count!=0||category!="media")throw new InvalidDataException("Field settings lost state");
                Fire(sample["Actions/media/scenery"].Children[1].Key);
                if(!FieldFlag("Enabled"))throw new InvalidDataException("Field toggle on tools card");
            }
            void CaptureFieldGallery(Action<string> paint)
            {
                var badges=content.GetComponentsInChildren<BattlefieldBadge>();
                if(badges.Length!=3||badges.Count(b=>b.Single)!=1||fields.Count!=3)throw new InvalidDataException("Field gallery");
                foreach(var badge in badges)badge.OnPointerEnter(null);
                paint("ComponentShowcase-Fields");
                foreach(var badge in badges)badge.OnPointerExit(null);
                content.Find("Canopy/9 层").GetComponent<Button>().onClick.Invoke();
                content.Find("Moon/月感电").GetComponent<Button>().onClick.Invoke();
                if(galleryLevels[0]!=2||!content.Find("Moon/Badge").GetComponentInChildren<BattlefieldBadge>().transform.Find("Notice").gameObject.activeSelf)
                    throw new InvalidDataException("Field controls");
                var count=content.Find("Canopy/Badge").GetComponentInChildren<BattlefieldBadge>().transform.Find("Counter/Value");
                var text=content.Find("Moon/Badge").GetComponentInChildren<BattlefieldBadge>().transform.Find("Notice/Caption");
                if(!count||count.GetComponent<Text>().text!="9 / 9"||!text||text.GetComponent<Text>().text!=MoonTitles[0])
                    throw new InvalidDataException("Field level text or static reaction not repainted");
                paint("ComponentShowcase-FieldNotice");
            }
            public void Capture(Canvas canvas,Camera camera,bool isGallery)
            {
                void Require(bool valid,string why)
                {
                    if(!valid)throw new InvalidDataException(PageName+" / "+why);
                }
                void RequirePalette()
                {
                    var side=nodes["NodePalette"];
                    var field=nodes["B/Filter"];
                    var centre=side.InverseTransformPoint(field.TransformPoint(field.rect.center));
                    Require(field.gameObject.activeInHierarchy&&side.rect.Contains(centre)&&side.rect.width>=220,
                        "node palette lost its list after refresh "+side.rect+" / "+centre);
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
                    foreach(var step in Enumerable.Range(1,Chapters.Length-1))
                    {
                        Choose(step);Paint("ComponentShowcase-"+step);
                        if(step==13)CaptureFieldGallery(Paint);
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
                        if(step==10)
                        {
                            Require(nodes.ContainsKey("TrialFace"),"Missing visual card comparison");
                            for(int group=0;group<3;group++)
                            {
                                content.Find("MediaGroup-"+group).GetComponent<Button>().onClick.Invoke();
                                var links=content.Cast<Transform>().Where(t=>t.name.StartsWith("Sample-",StringComparison.Ordinal)).ToArray();
                                Require(links.Length>0&&links.Length<=9,"Missing or overflowing media samples");
                                var open=(RectTransform)content.Find("Open");
                                var last=(RectTransform)links.Last();
                                Require(last.anchoredPosition.y-last.rect.height/2>open.anchoredPosition.y+open.rect.height/2,"Open occludes sample");
                                if(group!=0)Paint("ComponentShowcase-"+(group==1?"Skins":"Emoji"));
                            }
                        }
                        if(step>=6&&step<10)
                        {
                            for(int i=0;i<CreationExamples(step).Length;i++)
                            {
                                if(i>0)content.Find("Sample-"+i).GetComponent<Button>().onClick.Invoke();
                                content.Find("Open").GetComponent<Button>().onClick.Invoke();
                                string name=CreationExamples(step)[i].sample;
                                Require(detail==name&&studio!=null&&studio!=settingsStudio,"isolated studio "+name);
                                if(name=="CardStudioHome"||name=="CardStudioWelcome")
                                    Require(sample["Close"].Text=="返回组件图鉴"&&sample["StudioBack"].Text.Contains("返回组件图鉴"),"wrong home exit");
                                if(name=="CardStudioIncomplete")
                                    Require(sample.ContainsKey("Warn/Check")&&!sample["ReleaseSelected"].Enabled,"unfinished work must stay editable only");
                                if(name=="CardStudioMissing")
                                    Require(sample["Warn/Repair"].Text.Contains("星蚀")&&sample["AcceptFile"].Enabled,"missing status import");
                                if(name=="CardStudioCompare")
                                    Require(sample["ManualVersion"].Text.Contains("6")&&sample["AutomaticVersion"].Text.Contains("11"),
                                        "manual draft did not survive graph changes");
                                if(name=="CardStudioTrace")Require(nodes.ContainsKey("T/Row/2")&&nodes.ContainsKey("Head/TrialResult"),"missing execution trace");
                                if(name=="CardStudioChoice")Require(nodes.ContainsKey("T/Accept")&&sample["T/Accept"].Enabled,"choice not restored");
                                if(name=="CardStudioDamage")Require(nodes.ContainsKey("RemoveDamage")&&!nodes.ContainsKey("ReleaseSelected"),"damaged work is not protected");
                                if(name=="CardStudioUpdate")Require(nodes.ContainsKey("Proof/PriorFile")&&nodes.ContainsKey("Proof/Mine")&&nodes.ContainsKey("Proof/Arrival"),"missing import comparison");
                                if(name=="CardStudioTarget")Require(sample.ContainsKey("LocateIssue")&&!sample["Craft"].Enabled,"target conflict");
                                if(name=="CardStudioAliases")Require(sample["ArtAliases"].Text.Contains("亏空")&&
                                    sample["ArtAliases"].Text.Contains("生机窃取"),"both aliases must identify a single illustration");
                                if(name=="CardStudioTransparent")Require(sample.ContainsKey("ReturnToCanvas")&&!sample["ConfirmCraft"].Enabled,"transparent card warning");
                                Paint("ComponentShowcase-"+name);
                                if(name=="CardStudioGallery")
                                {
                                    Click("TrialArt");Require(nodes.ContainsKey("ArtTrialProof"),"missing trial");
                                    Click("TrialArt");Click("Recreate");Require(nodes.ContainsKey("Paint"),"no editable result");
                                }
                                if(name=="CardStudioIncomplete")
                                {
                                    Click("Repair/sample7");
                                    Require(nodes.ContainsKey("Issue.0")&&!sample["Craft"].Enabled,"editing must locate the unresolved effect");
                                    Paint("ComponentShowcase-CardStudioRepair");
                                }
                                if(name=="CardStudioExport")
                                {
                                    Click("Unmark/sample2");
                                    Require(sample["Head/Bulk"].Text.Contains("2 项")&&!nodes.ContainsKey("Unmark/sample2"),"export selection is stale");
                                }
                                if(name=="CardStudioAvailable")
                                {
                                    Click("EnlargeRemote");Require(nodes.ContainsKey("RemoteLarge")&&!sample.ContainsKey("CopyEdition"),"game-only enlarged card");
                                    Click("CancelDialog");
                                }
                                if(name=="CardStudioResize")Click("CancelResize");
                                for(int back=0;detail!=""&&back<5;back++)Back();
                                Require(detail==""&&page==step&&sampleIndex==i&&studio==null,"lost sample "+name);
                            }
                        }
                        if(step==5)
                        {
                            for(int i=0;i<StudioExamples.Length;i++)
                            {
                                if(i>0)content.Find("Sample-"+i).GetComponent<Button>().onClick.Invoke();
                                Require(diagramView&&nodes["Diagram"].Find("DiagramSpace")&&content.Find("WindowSample").GetComponent<CanvasGroup>().blocksRaycasts==false,
                                    "gallery blueprint missing or consumed clicks before opening");
                                content.Find("Open").GetComponent<Button>().onClick.Invoke();
                                string name=StudioExamples[i].sample;
                                Require(detail==name&&studio!=null&&studio!=settingsStudio&&diagramView&&sample["Diagram"].Enabled,"could not edit "+name);
                                if(name=="CardStudioTrial")
                                    Require(nodes.ContainsKey("TrialChanges")&&nodes.ContainsKey("T/Trace")&&!nodes.ContainsKey("NodePalette"),"trial must expose results and replace the palette");
                                else RequirePalette();
                                Paint("ComponentShowcase-"+name);
                                if(name=="CardStudioBranches")
                                {
                                    float width=nodes["Diagram"].rect.width;
                                    Click("B/Palette");Click("B/Inspector");Click("D/Fit");
                                    Require(!nodes.ContainsKey("NodePalette")&&sample["GraphStudio"].Children.Length==1&&
                                        nodes["Diagram"].rect.width>width+500,"collapsed sidebars did not free the canvas");
                                    Paint("ComponentShowcase-CardStudioWide");
                                    Click("B/Palette");Click("B/Inspector");
                                    RequirePalette();
                                }
                                if(name=="CardStudioFolded")
                                {
                                    Require(studio.Geometry().Nodes.Any(n=>n.Folded),"group did not start folded");
                                    Click("D/Fold");
                                    Require(!studio.Geometry().Nodes.Any(n=>n.Folded)&&studio.Geometry().Nodes.Length==4,"group did not expand");
                                }
                                if(name=="CardStudioOverview")
                                {
                                    Click("B/Extra/Go/discard");
                                    Require(studio.Geometry().Nodes.Single(n=>n.Selected).Id=="discard","wrong entry selected");
                                }
                                if(name is "CardStudioIssues" or "CardStudioTrial")
                                {
                                    Require(nodes.ContainsKey("B/Back"),"missing inspector exit");
                                    Back();
                                    Require(detail==name&&!nodes.ContainsKey("B/Back"),"exiting the inspector closed the example");
                                }
                                Require(sample["StudioBack"].Text.Contains("返回组件图鉴"),"incorrect return destination");
                                Back();
                                Require(detail==""&&page==5&&sampleIndex==i&&studio==null,"did not return to gallery example "+i);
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
                var gameplayKeys=directory.categories.Single(c=>c.id=="gameplay").groups
                    .Select(group=>"Module/gameplay/"+group.id).OrderBy(key=>key,StringComparer.Ordinal).ToArray();
                bool GameplayVisible()=>entries.Where(entry=>nodes[entry.Key].gameObject.activeInHierarchy)
                    .Select(entry=>entry.Key).OrderBy(key=>key,StringComparer.Ordinal).SequenceEqual(gameplayKeys);
                Require(GameplayVisible(),"gameplay membership");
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
                field.text="";Require(GameplayVisible(),"search return");
                field.text="角色皮肤";Click("Category/gameplay");
                Require(GameplayVisible()&&!nodes["DirectorySearch"].Find("Clear").gameObject.activeSelf,"search clear on category");
                foreach(var c in directory.categories)
                {
                    Click("Category/"+c.id);
                    Require(Visible()==entries.Count(item=>c.id=="all"||item.Key.StartsWith("Module/"+c.id+"/",StringComparison.Ordinal)),c.id);
                    Paint("SettingsShowcase-"+c.id);
                }
                CheckOpening(Click,Paint,Require);
                Click("Category/gameplay");
                Click(StudioRoute);
                Require(nodes.ContainsKey("Welcome")&&nodes.ContainsKey("UseTemplate")&&nodes.ContainsKey("Import")&&nodes.ContainsKey("LibraryProof/2"),"missing workshop home");
                Paint("SettingsShowcase-StudioWelcome");
                Click("Category/2");Click("Example/3");Click("ShowGraph");
                Require(studio.Geometry().Links.Length>=5&&!sample["Diagram"].Enabled,"selecting a template opened a document");
                Click("HideGraph");Click("Category/0");Click("Example/2");
                Click("UseTemplate");
                Require(sample["Diagram"].Enabled&&studio.Geometry().Nodes.Length==3&&nodes["Craft"].GetComponent<Button>().interactable,
                    "template not editable in isolated workshop");
                Click("B/Nodes");Click("B/Node/n2");Click("D/Fit");
                var amount=nodes["B/Number/a"].GetComponentInChildren<InputField>();
                amount.text="11";amount.onEndEdit.Invoke("11");StudioFrame();
                Require(sample["B/Number/a"].Text=="11"&&studio.Geometry().Nodes.Single(n=>n.Id=="n2").Detail.Contains("11"),
                    "inspector edit did not reach the rendered graph");
                RequirePalette();
                Paint("SettingsShowcase-StudioEditor");
                Click("Practice");Click("T/Scene");Click("T/Preset/2");
                Paint("SettingsShowcase-StudioScene");Click("T/Apply");Click("PreviewExample");
                Require(nodes.ContainsKey("T/Continue"),"settings trial did not complete");
                Click("T/Trace");Paint("SettingsShowcase-StudioTrace");
                Click("T/Prev");Click("T/Next");Click("B/Back");
                Click("B/Nodes");Click("N/Up");Paint("SettingsShowcase-StudioFind");
                Click("N/Clear");Click("B/Node/n2");
                Click("WorkUndo");
                Require(sample["B/Number/a"].Text=="6","workshop undo failed");
                Click("WorkRedo");Require(sample["B/Number/a"].Text=="11","workshop redo failed");
                Click("Validate");
                Require(nodes.ContainsKey("CheckTitle")&&sample["StudioMessage"].Text.Contains("通过"),"workshop validation failed");
                Paint("SettingsShowcase-StudioInspection");Click("B/Back");
                Require(sample["B/Number/a"].Text=="11","inspector lost selected node");
                Click("Card");Click("Rarity/2");Click("WorkBurnout");
                Require(sample["Proof"].Card.Rarity==2&&sample["Proof"].Card.Burnout,"proof does not reflect attributes");
                Click("Art");Click("GameArt");Click("ArtPick/Terrias_terrias_morning_light_bulwark");
                Paint("SettingsShowcase-StudioGallery");
                Click("Recreate");Click("Card");
                var note=nodes["WorkNote"].GetComponentInChildren<InputField>();
                note.text="盾上余光未散，剑锋已至。";note.onEndEdit.Invoke(note.text);StudioFrame();
                Require(sample["Proof"].Card.Width==64&&sample["WorkNote"].Text.Contains("剑锋"),"property edit did not keep the illustration");
                Paint("SettingsShowcase-StudioProperties");
                Click("Art");Paint("SettingsShowcase-StudioPainting");
                Click("ImportImage");Click("Crop128");Click("ZoomIn");Paint("SettingsShowcase-StudioCrop");Click("CancelCrop");
                Click("Preview");Paint("SettingsShowcase-StudioPreview");
                Require(sample["ExpandedProof"].Card.Width==64,"cancelled crop replaced the drawing");
                Click("Craft");
                Require(!nodes["ConfirmCraft"].GetComponent<Button>().interactable,"preview could write to the warehouse");
                Paint("SettingsShowcase-StudioProof");Click("ReturnEditor");Click("Graph");
                Click("Close");
                Require(detail==""&&category=="gameplay"&&nodes[StudioRoute].gameObject.activeInHierarchy,"lost workshop source");
                Click(StudioRoute);
                Require(sample["B/Number/a"].Text=="11","reopened preview lost the current workspace");
                Click("Save");Click("Library");
                Require(nodes.ContainsKey("LibraryProof/0")&&nodes.ContainsKey("ReleaseSelected"),"settings library");
                Paint("SettingsShowcase-StudioLibrary");
                Click("Import");Paint("SettingsShowcase-StudioImport");Click("CancelImport");
                Click("ReleaseSelected");Paint("SettingsShowcase-StudioPublication");
                Click("ConfirmPublish");Require(nodes.ContainsKey("Stop"),"settings publication did not complete");
                Paint("SettingsShowcase-StudioVersions");
                Click("Stop");Click("CancelDialog");Click("ReturnLibrary");Click("Close");
                Back();
                Click("Category/media");
                foreach(var route in new[]{"Sound","CardSound","Voice","Scene","CardScene"})
                {
                    Click("Open/tool:AuraTools/Media."+route);
                    Require(nodes.ContainsKey("Candidates")&&nodes.ContainsKey("PlaybackTools")&&nodes.ContainsKey("Transport"),
                        "missing playback view from settings "+route);
                    if(route is "Sound" or "Voice")
                    {
                        Click("ShowOptions");Require(nodes.ContainsKey("PlaybackSettings"),"missing playback settings");
                        Back();Require(nodes.ContainsKey("PlaybackTools")&&!nodes.ContainsKey("PlaybackSettings"),"playback settings escape");
                    }
                    if(route=="CardSound")
                    {
                        Click("Objects");Require(nodes.ContainsKey("Picker/Objects/List"),"missing target picker");
                        Back();Require(nodes.ContainsKey("Transport")&&!nodes.ContainsKey("Picker/Objects/List"),"target picker escape");
                    }
                    Back();
                    Require(category=="media"&&Visible()==11,"playback route return "+route);
                }
                CaptureFieldSettings(Paint);
                Click("Open/tool:AuraTools/Media.Skin");
                Paint("SettingsShowcase-Detail-Roles");
                Click("Registered/HeroBeta");
                Require(!nodes["Save"].GetComponent<Button>()||!nodes["Save"].GetComponent<Button>().interactable,"unselected skin was applicable");
                Click("Pick/PaletteLab/Alt");
                Paint("SettingsShowcase-Detail-Portrait");
                Click("SkinTab/动作");
                Require(nodes.ContainsKey("Motion")&&!nodes.ContainsKey("United"),"No personal pose");
                Click("SkinTab/立绘");
                Click("Save");Back();
                Require(!currentOriginal,"preview selection was lost");
                Click("Registered/HeroBeta");Click("Reset");Back();
                Require(currentOriginal,"removing the example selection did not restore the original");
                Click("Subject");Back();
                Back();
                Require(category=="media"&&Visible()==11&&nodes["Module/media/tactics"].gameObject.activeInHierarchy&&
                    nodes["Module/media/scenes"].gameObject.activeInHierarchy,"detail return");
                Click("Open/tool:AuraTools/Media.Frame");
                Require(nodes.ContainsKey("TrialFace"),"visual comparison not available from settings");
                Paint("SettingsShowcase-Detail-CardVisual");
                Click("SubSlot.CardMaterial");Require(nodes.ContainsKey("Pause"),"material preview");
                Click("Area/已应用外观");Require(nodes.ContainsKey("Wearing"),"saved appearances");Back();
                Click("Open/tool:AuraTools/PixelEmoji");Click("ResumeEmoji");
                Require(nodes.ContainsKey("Timeline"),"emoji timeline");
                Paint("SettingsShowcase-Detail-Emoji");
                Click("SaveFavorite");Require(nodes.ContainsKey("VersionProof"),"favorite compare");
                Click("ReplaceFavorite");Require(nodes.ContainsKey("NativeList"),"favorite list");Back();
                Require(category=="media"&&Visible()==11,"visual detail return");
                Click("Category/records");
                OpenEntry("Open/tool:AuraTools/DamageHistory");
                Require(sceneInSettings&&content.Find("SceneExample/Scene"),"settings history preview");
                Paint("SettingsShowcase-SceneRecords");Back();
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
