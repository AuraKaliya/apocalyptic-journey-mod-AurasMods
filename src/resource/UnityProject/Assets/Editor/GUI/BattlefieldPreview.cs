using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine.EventSystems;
using Aura.Core.Presentation;
using Aura.Core.Api.GUI;
using Terrias.Presentation;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            int fieldSample,fieldParty,fieldMode;
            bool fieldQuiet,cathedral;
            int PartySize=>fieldParty>0?fieldParty:FieldCases[fieldSample].Players;
            int FieldIndex=>fieldSample>=9?2:fieldSample>=6?1:0;
            void ResetFieldPreview()
            {
                fieldSample=fieldParty=fieldMode=0;
                cathedral=fieldQuiet=false;
            }

            void FieldToolbar()
            {
                // Put both editor rows below the fight so cards and the turn button remain visible.
                var viewport=Place(content,"FieldFrame",176,6,1920,1080);
                viewport.pivot=Vector2.up;viewport.anchoredPosition=new Vector2(176,-6);
                viewport.localScale=new Vector3(1568f/1920,1568f/1920,1);
                while(content.GetChild(0)!=viewport)content.GetChild(0).SetParent(viewport,false);
                var strip=Pic(content,"FieldTools",null,new Color32(13,10,32,239));
                Anchor(strip,0,1,0,1,60,-982,1860,-905);
                void Switch(string title,int x,int width,Action fire,bool selected=false)=>
                    GameButton(strip,title,x,12,width,53,()=>{fire();Draw();},selected);
                Switch("密林原景",18,138,()=>{cathedral=false;fieldMode=3;},fieldMode==3&&!cathedral);
                Switch("教廷原景",164,138,()=>{cathedral=true;fieldMode=3;},fieldMode==3&&cathedral);
                for(int i=0;i<3;i++)
                {
                    int kind=i;
                    Switch(FieldTitles[kind],318+kind*147,139,()=>
                    {
                        fieldParty=PartySize;fieldSample=kind==0?5:kind==1?6:9;
                        if(fieldMode==3)fieldMode=0;
                    },kind==FieldIndex&&fieldMode!=3);
                }
                var current=FieldCases[fieldSample];
                if(fieldMode!=3)
                {
                    for(int i=0;i<3;i++)
                    {
                        int level=FieldLevels[FieldIndex][i];
                        if(FieldIndex==2)
                        {
                            string label=MoonTitles[i];
                            GameButton(strip,label,773+i*116,12,109,53,()=>
                                content.GetComponentInChildren<BattlefieldBadge>().Notice(label,false));
                        }
                        else
                        {
                            int sample=FieldIndex==0?new[]{0,5,3}[i]:6+i;
                            Switch(level+" 层",773+i*116,109,()=>{fieldParty=PartySize;fieldSample=sample;},current.Level==level);
                        }
                    }
                    Switch(new[]{"场地背景","仅光效","仅徽章"}[fieldMode],1285,155,()=>fieldMode=(fieldMode+1)%3);
                    Switch("减少动态",1450,150,()=>fieldQuiet=!fieldQuiet,fieldQuiet);
                }
                Switch(PartySize+" 人",1140,135,()=>fieldParty=PartySize%4+1);
                Switch("固定 DPT",1610,165,()=>
                {
                    if(fieldSample==4){fieldParty=PartySize;fieldSample=3;return;}
                    sceneTool="Dpt";sceneSample=PartySize>1?1:0;
                    sceneOpen=scenePin=!scenePin;sceneRail=false;
                },fieldSample==4||scenePin);
            }
            static readonly (int Players,int Level,string Name)[] FieldCases={
                (1,1,"1"),(2,4,"2"),(3,7,"3"),(4,9,"4"),(4,9,"4-Dpt"),
                (1,5,"Canopy"),(2,1,"Garden1"),(4,4,"Garden4"),(1,5,"Garden5"),
                (1,1,"Moon"),(4,1,"Charged"),(2,1,"Bloom"),(3,1,"Crystal")
            };
            const string FieldArt="Terrias/Resources/Media/Scenery/";
            const string NativeFight="Resources/icon/fightscene/";

            // The game plates are optional local review data. All geometry, field assets and status controls are shared.
            void DrawFieldExample()
            {
                var (_,level,name)=FieldCases[fieldSample];
                int players=PartySize,kind=FieldIndex;
                bool moon=kind==2;
                float w=root.sizeDelta.x,h=root.sizeDelta.y;
                float unit=Mathf.Min(w/1600,h/900),ground=h*(345f/900);
                var stage=Place(content,FieldNames[kind],0,0,w,h);
                if(fieldMode!=0)
                {
                    ShowReference(stage,false);
                }
                var surface=fieldMode<=1?DisplayField(stage,kind,level,fieldMode==0,fieldQuiet,.8f,Mathf.RoundToInt(w),Mathf.RoundToInt(h)):null;
                var bodies=new List<RectTransform>();
                void Layer(string name,Texture image,Rect area,Rect uv,float alpha=1)
                {
                    var node=Place(stage,name,area.xMin,h-area.yMax,area.width,area.height);
                    var raw=node.gameObject.AddComponent<RawImage>();
                    raw.texture=image;raw.uvRect=uv;raw.raycastTarget=false;raw.color=new Color(1,1,1,alpha);
                }
                void Actor(string id,string pose,float x,float size)
                {
                    var r=Pic(stage,id,"GameResources/AnimationLib/"+id+"/Idle/"+pose,Color.clear);
                    bodies.Add(r);
                    SceneSurface.Place(r,x*w/1600-unit*size*.5f,h-ground-unit*(size-2),unit*size,unit*size);
                }
                if(players>=2)Actor("可可","可可1",389,341);
                if(players>=3)Actor("卡洛琳","卡洛琳1",195,331);
                if(players>=4)Actor("偶像阿米莉娅","偶像阿米莉娅1",794,341);
                bodies.Add(CostumePart(stage,"Terrias/ModResource/AnimationLib/WuNa/Idle/frame_0022.png",594*w/1600-unit*105.5f,h-ground-unit*196.5f,211*unit,211*unit));
                Actor("活性晶簇","活性晶簇12",1109.5f,421);
                Actor("吞金兽","吞金兽12",1315.5f,421);
                if(fieldMode==0)ComposeFieldActors(surface,bodies,w,h,kind);
                if(fieldMode!=0)ShowReference(stage,true);
                if(fieldMode==1)surface.transform.SetAsLastSibling();

                string file=Path.Combine(Output,"Battlefields",players==1?"BattleHud.png":"TeamHud.png");
                if(File.Exists(file))
                {
                    var hud=ExampleSprite("BattleHud",file,pageAssets).texture;
                    void Slice(int x,int y,int width,int height,float left,float top,float scale)
                    {
                        var uv=new Rect(x/1600f,(900-y-height)/900f,width/1600f,height/900f);
                        Layer("Host",hud,new Rect(left,h-top-height*scale,width*scale,height*scale),uv);
                    }
                    if(players==1)Slice(0,0,528,240,0,0,1.2f);
                    Slice(1182,0,418,80,w-501.6f,0,1.2f);
                    Slice(0,530,317,370,0,h-370*unit,unit);
                    Slice(410,736,740,164,w*.5f-390*unit,h-164*unit,unit);
                    Slice(1350,651,250,249,w-250*unit,h-249*unit,unit);
                    foreach(int x in new[]{594,1109,1315})
                    {
                        Slice(x-123,555,208,91,w*x/1600-123*unit,h-ground,unit);
                        if(x!=594)Slice(x-83,251,165,111,w*x/1600-83*unit,h-ground-304*unit,unit);
                    }
                }
                // The three additional actors use preview health, never a copy of the local character's status effects.
                void Ally(float x,string name,int health,int max)
                {
                    float size=160*unit;
                    var row=Place(stage,"Ally",w*x/1600-size*.5f,h-ground+5*unit,size,48*unit);
                    var title=TextAt(Place(row,"Name",0,0,size,24*unit),name,Mathf.RoundToInt(16*unit));
                    title.gameObject.AddComponent<Outline>().effectColor=new Color(0,0,0,.85f);
                    var plate=Pic(row,"Outline",null,new Color32(245,216,163,255));
                    SceneSurface.Place(plate,0,24*unit,size,21*unit);
                    SceneSurface.Place(Pic(plate,"Track",null,new Color32(46,11,28,255)),unit,unit,size-2*unit,19*unit);
                    SceneSurface.Place(Pic(plate,"Health",null,new Color32(219,42,94,255)),2*unit,2*unit,(size-4*unit)*health/max,17*unit);
                    TextAt(plate,health.ToString(),Mathf.RoundToInt(16*unit));
                }
                if(players>=2)Ally(389,"可可",84,108);
                if(players>=3)Ally(195,"卡洛琳",92,92);
                if(players>=4)Ally(794,"偶像阿米莉娅",75,103);
                var bar=Place(content,"FieldTopBar",0,0,w,125);
                var solo=Place(bar,"SoloHealth",10,1,621,365);solo.gameObject.SetActive(players==1);
                var team=Place(bar,"PlayerStatusList",0,-12,326,222);team.gameObject.SetActive(players>1);
                var buttons=Place(bar,"Buttons",w,10,0,82);
                Place(buttons,"Menu",-502,0,502,82);
                if(players>1)FieldParty(team,players);
                if(fieldSample==4)ShowSheet("Pinned",PinnedFieldScore(),(int)w-402,118,_=>{fieldSample=3;Draw();});
                if(fieldSample!=4)DrawSceneTools();
                if(fieldMode==3)return;
                var badge=FieldBadge(kind,level,bar,solo,team,buttons);
                if(fieldSample>=5)
                {
                    string notice=name switch
                    {
                        "Charged"=>MoonSheet.Charged,"Bloom"=>MoonSheet.Bloom,"Crystal"=>MoonSheet.Crystal,
                        "Canopy"=>CanopySheet.Title,"Moon"=>MoonSheet.Title,"Garden1"=>GardenSheet.Title,_=>""
                    };
                    badge.Notice(notice,!moon||name=="Moon");
                }
            }

            // Flatten the original 27493125 plates locally. Both published effect sheets already
            // contain a UI mockup or a matte, so they must never be used as a live background.
            readonly RenderTexture[,] nativeFields=new RenderTexture[2,2];
            void ShowReference(RectTransform parent,bool front)
            {
                ref var cached=ref nativeFields[cathedral?1:0,front?1:0];
                if(!cached||!cached.IsCreated())
                {
                    var names=cathedral?
                        new[]{"","1","2","3","4","5","6","7","8","9  光线","10  雾气","11","12","13","14","15","16","17","18","19","20","21","22","23"}:
                        new[]{"","1前景左","2前景右","3墙壁","4墙壁后","5枯木","6荷叶1","7荷叶2","8荷叶3","9水面","10建筑1","11树屋建筑2","12远景树木1","13远景树木2","14背景"};
                    int first=cathedral?1:2;
                    if(!cached)
                    {
                        cached=new RenderTexture(1920,1080,0,RenderTextureFormat.ARGB32){filterMode=FilterMode.Point,hideFlags=HideFlags.HideAndDontSave};
                        lifetime.Add(cached);
                    }
                    var active=RenderTexture.active;
                    GL.PushMatrix();
                    try
                    {
                        cached.Create();RenderTexture.active=cached;
                        GL.Clear(false,true,Color.clear);
                        GL.LoadPixelMatrix(0,1920,1080,0);
                        for(int i=front?first:names.Length-1;i>(front?0:first);i--)
                        {
                            string path=Path.Combine(local,"Resources/icon/fight",cathedral?"教廷":"密林遗址",names[i]+".png");
                            if(!File.Exists(path))continue;
                            var image=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point};
                            try
                            {
                                if(!image.LoadImage(File.ReadAllBytes(path),true))throw new InvalidDataException(path);
                                // Native bridge row 840 projects to y=666 in a 1080p frame.
                                Graphics.DrawTexture(new Rect(-384,-174,2688,1404),image);
                            }
                            finally{UnityEngine.Object.DestroyImmediate(image);}
                        }
                    }
                    finally{GL.PopMatrix();RenderTexture.active=active;}
                }
                var plate=Rect(front?"NativeForeground":"Original",parent);Anchor(plate,0,0,1,1);
                var raw=plate.gameObject.AddComponent<RawImage>();raw.texture=cached;raw.raycastTarget=false;
            }

            // The preview has fixed idle sprites, not a running combat scene. Insert them at the real
            // landing plane, behind the foreground. Use the surface's water line and reflection shader.
            void ComposeFieldActors(Component surface,List<RectTransform> images,float width,float height,int kind)
            {
                var quad=new Mesh{name="Idle pose"};
                quad.vertices=new[]{Vector3.zero,Vector3.up,Vector3.one-Vector3.forward,Vector3.right};
                quad.uv=new[]{Vector2.zero,Vector2.up,Vector2.one,Vector2.right};
                quad.colors=new[]{Color.white,Color.white,Color.white,Color.white};
                quad.triangles=new[]{0,1,2,2,3,0};pageAssets.Add(quad);
                var body=new Material(Shader.Find("Sprites/Default"));pageAssets.Add(body);
                Material water=null;
                if(kind!=0)
                {
                    water=new Material(UnityEditor.AssetDatabase.LoadAssetAtPath<Shader>("Assets/Core/GUI/BattlefieldSurface.shader"));
                    pageAssets.Add(water);
                    water.SetVector("_Mood",new Vector4(kind+1,1,2,.8f));
                }
                var poses=new List<(MaterialPropertyBlock Texture,Matrix4x4 Position)>();
                float units=900/height;
                foreach(var item in images)
                {
                    var art=item.GetComponent<Image>();
                    if(!art.sprite)continue;
                    art.enabled=false;
                    var properties=new MaterialPropertyBlock();
                    properties.SetTexture("_MainTex",art.sprite.texture);
                    var top=item.anchoredPosition+Vector2.Scale(item.sizeDelta,Vector2.up-item.pivot);
                    var p=new Vector3(top.x-width*.5f,height*.5f+top.y-item.sizeDelta.y,0)*units;
                    poses.Add((properties,Matrix4x4.TRS(p,Quaternion.identity,new Vector3(item.sizeDelta.x*units,item.sizeDelta.y*units,1))));
                }
                void DrawBodies(CommandBuffer buffer,float clock,float line,float pixel)
                {
                    if(water)
                    {
                        water.SetVector("_Mirror",new Vector4(line,1/(pixel*BattlefieldWaterLayout.ReflectionDepth),0,0));
                        water.SetVector("_Phase",new Vector4(clock,fieldQuiet?0:.8f,0,0));
                        const float scale=BattlefieldWaterLayout.ReflectionScale;
                        var mirror=Matrix4x4.TRS(new Vector3(0,line-105*scale,0),Quaternion.identity,new Vector3(1,-scale,1));
                        foreach(var sprite in poses)buffer.DrawMesh(quad,mirror*sprite.Position,water,0,0,sprite.Texture);
                    }
                    foreach(var sprite in poses)buffer.DrawMesh(quad,sprite.Position,body,0,0,sprite.Texture);
                }
                surface.GetType().GetMethod("SetSubjects",InstanceMethod).Invoke(surface,
                    new object[]{(Action<CommandBuffer,float,float,float>)DrawBodies});
            }

            void FieldParty(RectTransform team,int count)
            {
                // TopBarUI from build 27493125. Keep the disabled template and a non-player sibling in the fixture.
                Place(team,"PlayerStatusPre",1600,0,215,223).gameObject.SetActive(false);
                Place(team,"Wealth",85,220,100,88);
                for(int i=0;i<count;i++)
                {
                    var holder=Place(team,"Member",i==0?0:326+215*(i-1),0,i==0?326:215,223);
                    void Part(string id,Rect crop,float x,float y,float width,float height)
                    {
                        var item=Pic(holder,id,NativeFight+id,Color.clear,crop);
                        SceneSurface.Place(item,x,y+12,width,height);
                    }
                    if(i==0)
                    {
                        CostumePart(holder,"Terrias/Resources/Characters/Wuna/Avatar.png",17,13,177,178);
                        Part("状态",new Rect(199,200,178,179),15,-4,178,179);
                        Part("状态 1",new Rect(6,857,326,223),0,-12,326,223);
                        string plate=Path.Combine(Output,"Battlefields","BattleHud.png");
                        if(File.Exists(plate))
                        {
                            var hud=ExampleSprite("SoloStatus",plate,pageAssets).texture;
                            void Cut(Transform owner,string id,int x,int y,int width,int height,int left,int top,int targetW,int targetH)
                            {
                                var r=Place(owner,id,left,top,targetW,targetH);
                                var img=r.gameObject.AddComponent<RawImage>();img.raycastTarget=false;img.texture=hud;
                                img.uvRect=new Rect(x/1600f,(900-y-height)/900f,width/1600f,height/900f);
                            }
                            for(int k=0;k<6;k++)Cut(holder,"Relic",k==0?169:215,k==0?83:85,43,43,205+k%2*56,23+k/2*48,46,46);
                            Cut(team.Find("Wealth"),"Coins",71,172,81,66,0,0,100,82);
                        }
                        Part("UI2_0",new Rect(0,0,95,30),76,145,174,39);
                        GameLabel(holder,"139 / 139",80,157,166,39,23,true);
                        continue;
                    }
                    string id=new[]{"","可可","卡洛琳","偶像阿米莉娅"}[i];
                    var avatar=Pic(holder,id,"GameResources/Images/Avatar/"+id,Color.clear);
                    SceneSurface.Place(avatar,23,42,124,124);
                    Part("状态",new Rect(603,285,136,137),17,24,136,137);
                    Part("状态",new Rect(398,471,221,170),-3,14,221,170);
                    Part("状态",new Rect(411,285,136,137),17,24,136,137);
                    Part("状态",new Rect(654,594,34,39),169,48,34,39);
                    Part("状态",new Rect(781,594,37,35),168,101,37,35);
                    if(i==2)Part("联机回合结束提示&按键设置",new Rect(191,991,89,89),36,43,97,98);
                    Part("UI2_0",new Rect(0,0,95,30),68,137,136,32);
                    GameLabel(holder,new[]{"","84 / 108","92 / 92","75 / 103"}[i],70,149,132,32,20,true);
                }
            }

            void CaptureBattlefields(Canvas canvas,Camera camera)
            {
                void Assert(bool ok,string label){if(!ok)throw new InvalidDataException("Field badge "+label);}
                BattlefieldBadge Current()=>content.GetComponentInChildren<BattlefieldBadge>();
                void Capture(string file,int width=1920,int height=1080)
                {
                    var badge=Current();badge.Reflow();
                    var rect=(RectTransform)badge.transform;
                    float x=rect.anchoredPosition.x;
                    float right=new[]{631,541,756,971}[PartySize-1];
                    Assert(badge.Wrapped?-rect.anchoredPosition.y>=296:x>=right+11&&x+76<=root.sizeDelta.x-502,"overlap "+file);
                    Assert(content.Find("FieldTopBar").GetComponentsInChildren<BattlefieldBadge>().Length==1,"duplicate");
                    Render(camera,canvas,"GameShowcase-Field"+file,width,height,_=>
                    {
                        var raycaster=canvas.GetComponent<GraphicRaycaster>();
                        var eventData=new PointerEventData(canvas.transform.root.GetComponentInChildren<EventSystem>());
                        foreach(string id in badge.Single?new[]{"Frame"}:new[]{"Frame","Counter"})
                        {
                            var part=(RectTransform)rect.Find(id);
                            eventData.position=RectTransformUtility.WorldToScreenPoint(camera,part.TransformPoint(part.rect.center));
                            var hits=new List<RaycastResult>();raycaster.Raycast(eventData,hits);
                            Assert(hits.Count>0&&hits[0].gameObject.transform.IsChildOf(rect),file+" raycast "+id+" at "+eventData.position+" hit "+(hits.Count>0?hits[0].gameObject.name:"none"));
                        }
                        if(fieldSample==4&&badge.HintVisible)
                        {
                            var hint=(RectTransform)rect.Find("Hint");
                            var point=new Vector3[4];hint.GetWorldCorners(point);
                            var pin=(RectTransform)content.Find("Pinned");
                            var host=(RectTransform)content.Find("FieldTopBar");
                            float top=host.rect.yMax-host.InverseTransformPoint(point[1]).y;
                            Assert(top>=220&&top<=240,"roster and idle clearance "+file);
                            Assert(pin.InverseTransformPoint(point[2]).x<pin.rect.xMin||pin.InverseTransformPoint(point[0]).y>pin.rect.yMax||
                                pin.InverseTransformPoint(point[2]).y<pin.rect.yMin,"DPT obstruction "+file);
                        }
                    });
                }
                try
                {
                    fullView=true;
                    for(fieldSample=0;fieldSample<4;fieldSample++)
                    {
                        Draw();Capture((fieldSample+1).ToString());
                        if(fieldSample==0||fieldSample==3)
                        {
                            Current().OnPointerEnter(null);Assert(Current().HintVisible,"hover");Capture((fieldSample+1)+"-Hover");
                            Current().OnSelect(new PointerEventData(canvas.transform.root.GetComponentInChildren<EventSystem>()));
                            Current().OnPointerExit(null);Assert(!Current().HintVisible,"pointer selection stuck");
                            Current().OnSelect(null);Current().OnPointerEnter(null);Current().OnPointerExit(null);
                            Assert(Current().HintVisible,"pointer stole controller focus");
                            Current().OnDeselect(null);Assert(!Current().HintVisible,"controller focus stuck");
                        }
                    }
                    Draw();Capture("4-Dpt");
                    var last=content.Find("FieldTopBar/PlayerStatusList").GetChild(5).gameObject;
                    last.SetActive(false);Current().Reflow();
                    Assert(Mathf.Abs(((RectTransform)Current().transform).anchoredPosition.x-768)<2,"roster shrank");
                    last.SetActive(true);Current().Reflow();
                    Assert(Mathf.Abs(((RectTransform)Current().transform).anchoredPosition.x-983)<2,"roster restored");
                    var roster=content.Find("FieldTopBar/PlayerStatusList").gameObject;
                    Current().OnPointerEnter(null);roster.SetActive(false);Current().Reflow();
                    var visibility=Current().GetComponent<CanvasGroup>();
                    Assert(!visibility.blocksRaycasts&&!Current().HintVisible&&visibility.alpha==0,"hidden left header");
                    roster.SetActive(true);Current().Reflow();
                    Assert(visibility.blocksRaycasts&&visibility.alpha==1,"shown left header");
                    foreach(var screen in new[]{new Vector2Int(1280,960),new Vector2Int(1680,1050)})
                    {
                        float match=Mathf.Sqrt((screen.x/1920f)*(screen.y/1080f));
                        root.sizeDelta=new Vector2(screen.x/match,screen.y/match);canvas.scaleFactor=match;
                        Draw();Current().OnPointerEnter(null);Capture("4-Dpt-"+screen.x,screen.x,screen.y);
                    }
                    fieldSample=3;
                    root.sizeDelta=new Vector2(1560,1170);canvas.scaleFactor=1280f/1560;
                    Draw();Assert(Current().Wrapped,"narrow");Capture("4-Narrow",1280,960);
                    Current().OnSelect(null);Assert(Current().HintVisible,"focus");Capture("4-Narrow-Hover",1280,960);
                    Current().OnDeselect(null);Assert(!Current().HintVisible,"blur");
                    root.sizeDelta=new Vector2(2520,1080);canvas.scaleFactor=1;
                    Draw();Capture("4-Wide",2520,1080);
                    root.sizeDelta=new Vector2(1920,1080);canvas.scaleFactor=2f/3;
                    Draw();Capture("4-Small",1280,720);
                    canvas.scaleFactor=1;
                    for(fieldSample=5;fieldSample<FieldCases.Length;fieldSample++)
                    {
                        Draw();
                        var badge=Current();
                        string sample=FieldCases[fieldSample].Name;
                        var frame=(RectTransform)badge.transform;
                        Assert(badge.Single==(fieldSample>=9)&&frame.sizeDelta.y==(badge.Single?76:100),"single "+sample);
                        if(fieldSample==5||fieldSample==6||fieldSample>=9)
                        {
                            Assert(frame.Find("Notice").gameObject.activeSelf,"cue "+sample);
                            if(badge.Single&&sample!="Moon")
                            {
                                var flashEdge=frame.Find("Rim0").GetComponent<Image>();
                                var text=frame.Find("Notice/Caption").GetComponent<Text>();
                                string title=text.text;
                                Assert(flashEdge.color.a==0&&!string.IsNullOrEmpty(title),"reaction title only "+sample);
                                badge.Notice(MoonSheet.Title,true);
                                Assert(flashEdge.color.a>0,"entry flash "+sample);
                                badge.Notice(title,false);
                                Assert(flashEdge.color.a==0&&text.text==title,"late entry flash "+sample);
                                badge.Notice("",false);
                                Assert(frame.Find("Notice").gameObject.activeSelf&&text.text==title&&flashEdge.color.a==0,
                                    "reducing motion hid the static reaction "+sample);
                            }
                            Capture(sample+"-Notice");
                        }
                        if(fieldSample<=9)
                        {
                            badge.OnSelect(null);
                            Assert(badge.HintVisible&&!frame.Find("Notice").gameObject.activeSelf,"focus "+sample);
                            Capture(sample+"-Focus");
                            badge.OnDeselect(null);
                            Assert(!badge.HintVisible,"dismiss "+sample);
                        }
                        badge.ClearNotice();
                        Assert(!frame.Find("Notice").gameObject.activeSelf,"cleared "+sample);
                    }
                    ShowGame(8);
                    void Click(string title)=>content.Find("FieldTools/"+title).GetComponent<Button>().onClick.Invoke();
                    void CheckStage(string label,int count,bool icon)
                    {
                        Assert(fields.Count==count&&content.GetComponentsInChildren<BattlefieldBadge>().Length==(icon?1:0),label+" owners");
                        if(fieldMode!=0)Assert(content.Find("FieldFrame/"+FieldNames[FieldIndex]+"/Original").GetComponent<RawImage>().texture,label+" plate missing");
                        Render(camera,canvas,"GameShowcase-Field"+label);
                    }
                    Click("密林原景");CheckStage("Forest",0,false);
                    Click("教廷原景");CheckStage("Cathedral",0,false);
                    Click("灼热天幕");Click("9 层");
                    Click("1 人");Click("2 人");Click("3 人");
                    Click("固定 DPT");CheckStage("Controls",1,true);
                    Click("轮回花庭");Click("5 层");Click("减少动态");CheckStage("Reduced",1,true);
                    Click("月之领域");Click("月绽放");CheckStage("MoonTeam",1,true);
                    var caption=Current().transform.Find("Notice/Caption");
                    Assert(caption&&caption.GetComponent<Text>().text==MoonSheet.Bloom,"preview reaction text");
                    content.Find("PreviewTools/完整画面").GetComponent<Button>().onClick.Invoke();
                    Current().Notice(MoonSheet.Bloom,false);
                    Assert(fullView&&!content.Find("FieldTools")&&!content.Find("PreviewTools"),"full frame");
                    CheckStage("MoonFull",1,true);Back();
                    Click("固定 DPT");Click("减少动态");Click("场地背景");CheckStage("LightOnly",1,true);
                    Click("仅光效");CheckStage("BadgeOnly",0,true);
                    Click("仅徽章");Click("灼热天幕");Click("1 层");
                    content.Find("FieldFrame/toolbox").GetComponent<Button>().onClick.Invoke();
                    content.Find("FieldFrame/Dpt").GetComponent<Button>().onClick.Invoke();
                    Assert(sceneOpen&&content.Find("FieldFrame/Reader")&&content.Find("FieldFrame/Rail"),"toolbox");
                    var reader=(RectTransform)content.Find("FieldFrame/Reader");
                    float top=-reader.anchoredPosition.y;
                    var dock=(RectTransform)content.Find("FieldFrame/toolbox");
                    var corners=new Vector3[4];dock.GetWorldCorners(corners);
                    var dockEdge=reader.parent.InverseTransformPoint(corners[2]);
                    var origin=((RectTransform)reader.parent).rect;
                    Assert(top>=origin.height*.12f-1&&
                        Mathf.Abs(top+reader.rect.height*reader.localScale.y+11-(origin.yMax-dockEdge.y))<1&&
                        Mathf.Abs(reader.anchoredPosition.x+reader.rect.width*reader.localScale.x-(dockEdge.x-origin.xMin))<1,
                        "expanded DPT detached from the toolbox or covered the top bar");
                    CheckStage("Tools",1,true);
                    Back();Click("密林原景");
                    Assert(fields.Count==0&&!Current(),"return after repeated replacements");
                    Debug.Log("[CoreCommon] Field controls, two reference plates, repeated swaps, DPT, reduced, background-off and badge-only passed");
                    Debug.Log("[CoreCommon] Shared field labels, cap, moon reactions, single-tier hit area and notices passed");
                    Debug.Log("[CoreCommon] Field badge solo, 2–4 members, reclamation, focus, DPT, narrow and wide passed");
                }
                finally{fieldSample=0;canvas.scaleFactor=1;root.sizeDelta=new Vector2(1920,1080);}
            }
        }
    }
}
