using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        const string StudioRoute="Open/tool:AuraTools/Workshop";
        static readonly (string label,string sample)[] StudioExamples={
            ("基础编辑 · 星盾反击","CardStudio"),("条件分支 · 余晖","CardStudioBranches"),
            ("折叠组合 · 流星连击","CardStudioFolded"),("展开组合 · 流星连击","CardStudioExpanded"),
            ("多入口 · 星流回响","CardStudioOverview"),("检查断线 · 余晖","CardStudioIssues"),
            ("练习试算 · 余晖","CardStudioTrial")
        };
        static readonly (string label,string sample)[] FinishingExamples={
            ("卡牌属性","CardStudioProperties"),("多触发说明","CardStudioTriggers"),
            ("手写与自动对照","CardStudioCompare"),("像素绘制","CardStudioPainting"),
            ("选择素材","CardStudioGallery"),("图片裁剪","CardStudioCrop"),
            ("成品预览","CardStudioPreview"),("制作确认","CardStudioProof"),
            ("长牌名","CardStudioLongTitle"),("目标冲突","CardStudioTarget"),
            ("共用卡图","CardStudioAliases"),
            ("缩小画布","CardStudioResize"),("透明卡面","CardStudioTransparent")
        };
        static readonly (string label,string sample)[] ShelfExamples={
            ("首次进入","CardStudioWelcome"),("创作首页","CardStudioHome"),("我的作品","CardStudioLibrary"),
            ("小窗口陈列","CardStudioLibraryCompact"),("筛选作品","CardStudioFilters"),("作品信息","CardStudioInfo"),
            ("效果待修复","CardStudioIncomplete"),("保存冲突","CardStudioConflict"),("内置模板","CardStudioTemplates"),("我的片段","CardStudioFragments"),
            ("异常作品","CardStudioDamage"),("批量导出","CardStudioExport"),("仅供游戏使用","CardStudioAvailable"),("个人再创作","CardStudioRecreate")
        };
        static readonly (string label,string sample)[] PublicationExamples={
            ("导入预览","CardStudioImport"),("同源对照","CardStudioUpdate"),("缺少依赖","CardStudioMissing"),("重复导入","CardStudioDuplicate"),
            ("文件损坏","CardStudioUnreadable"),("首次发布","CardStudioFirstPublish"),("发布对照","CardStudioPublish"),
            ("加入游戏卡池","CardStudioPool"),("卡面分享受限","CardStudioRestricted"),("版本管理","CardStudioVersions"),
            ("恢复历史内容","CardStudioHistoric"),("停止发布","CardStudioStop"),("已停止发布","CardStudioStopped")
        };
        static readonly (string label,string sample)[] TrialExamples={
            ("分支与执行轨迹","CardStudioTrace"),("战斗快照样例","CardStudioSnapshot"),("练习场景设置","CardStudioScene"),("练习状态选择","CardStudioPracticeStatuses"),("逐步执行","CardStudioStep"),
            ("多段攻击","CardStudioMulti"),("指定随机目标","CardStudioRandom"),("无目标分支","CardStudioEmpty"),
            ("本人选牌","CardStudioChoice"),("部分完成","CardStudioPartial"),("连续出牌","CardStudioCombo"),
            ("查找引用","CardStudioReferences"),("蓝图容量","CardStudioCapacity"),("紧凑试算","CardStudioCompact"),("状态选择","CardStudioStatuses"),("替换对照","CardStudioReplacement")
        };
        static (string label,string sample)[] CreationExamples(int chapter)=>chapter==9?TrialExamples:chapter==7?ShelfExamples:chapter==8?PublicationExamples:FinishingExamples;
        static bool Finishing(string name)=>FinishingExamples.Concat(ShelfExamples).Concat(PublicationExamples).Concat(TrialExamples).Any(e=>e.sample==name);
        static bool IsStudio(string name)=>name.StartsWith("CardStudio",StringComparison.Ordinal);

        // Load only the workspace build, once per editor domain. Unity supplies its own Json.NET.
        // The workshop panel, view bindings, graph, history and gestures all run in the same domain.
        static class StudioRuntime
        {
            const BindingFlags Methods=BindingFlags.NonPublic|BindingFlags.Instance;
            internal static readonly Assembly Api,Core,Tools;
            internal static readonly Type Session,CanvasType;
            internal static readonly Func<string,bool> Available;

            static StudioRuntime()
            {
                var args=Environment.GetCommandLineArgs();
                int option=Array.IndexOf(args,"-auraConfiguration");
                string configuration=option>=0&&option+1<args.Length&&args[option+1]=="Debug"?"Debug":"Release";
                Assembly Load(string project,string dependency=null)=>Assembly.Load(File.ReadAllBytes(Path.GetFullPath(
                    Path.Combine(Output,"../bin",project,configuration,"netstandard2.1",(dependency??project)+".dll"))));
                Load("Aura.Foundation");
                Api=Load("Aura.Core.Api");
                // Mono resolves the RuntimeDiagnostics field types during scope notification.
                // Use Core's own dependency without creating a Harmony instance or installing hooks.
                Load("Aura.Core","0Harmony");
                Core=Load("Aura.Core");
                Tools=Load("AuraTools.Runtime");
                Session=Load("Aura.Content.Tests").GetType("Aura.Content.Tests.StudioPreviewSession",true);
                CanvasType=Core.GetType("Aura.Core.Presentation.DiagramCanvasView",true);
                Available=(Func<string,bool>)Session.GetMethod("Available").CreateDelegate(typeof(Func<string,bool>));
            }

            internal static object ReadDiagram(string file)=>Session.GetMethod("ReadDiagram").Invoke(null,
                new object[]{File.ReadAllText(Path.Combine(Output,file+".json"))});

            internal static Component Bind(RectTransform surface,object model,bool enabled,Font font,Func<bool> allowed,Func<object,bool> send)
            {
                var target=surface.gameObject.AddComponent(CanvasType);
                CanvasType.GetField("PreviewTypeface",Methods).SetValue(target,font);
                CanvasType.GetMethod("Bind",Methods).Invoke(target,new object[]{"Diagram",model,enabled,null,
                    new Color(.94f,.90f,.81f),Gold,allowed,send});
                return target;
            }
            internal static bool Cancel(Component view)=>view&&(bool)CanvasType.GetMethod("CancelActiveGesture",Methods).Invoke(view,null);
            internal static void Rebind(Component view,object model,bool enabled)=>
                CanvasType.GetMethod("Rebind",Methods).Invoke(view,new[]{model,enabled});
        }

        sealed class StudioPlayer:IDisposable
        {
            readonly string id="StudioPlayer-"+Guid.NewGuid().ToString("N");
            readonly string path;
            readonly IDisposable session;
            internal StudioPlayer(string sample)
            {
                path=Path.Combine(Output,id);
                session=(IDisposable)Activator.CreateInstance(StudioRuntime.Session,StudioRuntime.Tools,path,sample,
                    (Func<string,Tuple<int,int,byte[]>>)ReadSampleImage);
            }
            internal object Pixels(string key)=>StudioRuntime.Session.GetMethod("Pixels").Invoke(session,new object[]{key});

            internal void Reopen()=>StudioRuntime.Session.GetMethod("Enter").Invoke(session,null);
            internal string Snapshot()=>(string)StudioRuntime.Session.GetMethod("Snapshot").Invoke(session,null);
            internal bool Visible()=>(bool)StudioRuntime.Session.GetMethod("Visible").Invoke(session,null);
            internal GraphSample Geometry()=>JsonUtility.FromJson<GraphSample>((string)StudioRuntime.Session.GetMethod("Geometry").Invoke(session,null));
            internal object Diagram()=>StudioRuntime.Session.GetMethod("Diagram").Invoke(session,null);
            internal bool Submit(object gesture)=>(bool)StudioRuntime.Session.GetMethod("Submit").Invoke(session,new[]{gesture});
            internal void Send(string key,string value=null)=>
                StudioRuntime.Session.GetMethod("Send").Invoke(session,new object[]{key,value,null});

            public void Dispose()
            {
                session.Dispose();
                // Only the unique, initially absent workspace created for this player may be released.
                var dir=new DirectoryInfo(path);
                if(!dir.Exists)return;
                bool Safe(DirectoryInfo item)
                {
                    if((item.Attributes&FileAttributes.ReparsePoint)!=0)return false;
                    return item.EnumerateDirectories().All(Safe);
                }
                if(dir.Name!=id||dir.Parent?.FullName!=Output||!Safe(dir))
                    throw new IOException("Unexpected workshop preview path "+path);
                dir.Delete(true);
            }
        }

        sealed partial class Showcase
        {
            StudioPlayer settingsStudio,studio;
            Component diagramView,retainedCanvas;
            bool pendingStudio;
            readonly Dictionary<string,float> studioPositions=new();
            readonly Dictionary<string,float> studioWidths=new();

            void ExitStudio()
            {
                if(studio==null)return;
                if(studio!=settingsStudio)studio.Dispose();
                studio=null;
                pendingStudio=false;
                studioPositions.Clear();
                studioWidths.Clear();
                if(retainedCanvas)Object.DestroyImmediate(retainedCanvas.gameObject);
                retainedCanvas=null;
            }
            void ReleaseStudio()
            {
                ExitStudio();
                settingsStudio?.Dispose();
                settingsStudio=null;
            }
            void EnterStudio(string name)
            {
                ExitStudio();
                if(gallery)studio=new StudioPlayer(name);
                else
                {
                    if(settingsStudio==null)settingsStudio=new StudioPlayer(name);
                    else if(!settingsStudio.Visible())settingsStudio.Reopen();
                    studio=settingsStudio;
                }
            }
            void ReturnStudio()
            {
                if(StudioRuntime.Cancel(diagramView))return;
                SendStudio("Close");
            }
            void SendStudio(string key,string value=null)
            {
                studio.Send(key,value);
                RefreshStudio();
            }
            public void StudioFrame()
            {
                // Complete pointer-up and selection callbacks before releasing their controls.
                if(pendingStudio&&studio!=null)RefreshStudio();
            }

            static string StudioSide(string key)=>key=="NodePalette"?"Left":
                key.StartsWith("Inspector/",StringComparison.Ordinal)?"Right":"";

            void RetainStudio(bool keepScroll)
            {
                studioPositions.Clear();
                foreach(var part in sample.Values.Where(p=>p.Kind=="Scroll"))
                {
                    var target=nodes[part.Key];
                    string side=StudioSide(part.Key);
                    if(side.Length>0)studioWidths[side]=target.GetComponent<LayoutElement>().preferredWidth;
                    if(!keepScroll)continue;
                    var scroll=target.GetComponent<ScrollRect>();
                    // ScrollRect.normalizedPosition uses transient bounds while the camera changes
                    // resolution. Preserve the actual offset from the top of this top-pivoted list.
                    float offset=scroll.content.anchoredPosition.y;
                    if(offset>1)studioPositions[part.Key]=offset;
                }
                // Keep Core's mesh and caption pools for the same workshop. Hiding during the
                // surrounding view change cancels any in-flight pointer or temporary overlay.
                if(!diagramView||studio.Diagram()==null)return;
                retainedCanvas=diagramView;
                retainedCanvas.transform.SetParent(staging,false);
            }

            void RefreshStudio()
            {
                pendingStudio=false;
                if(!studio.Visible())
                {
                    ExitStudio();
                    detail="";
                    Draw();
                    if(Application.isPlaying)
                    {
                        if(gallery)content.Find("Open")?.GetComponent<Button>()?.Select();
                        else if(nodes.TryGetValue(StudioRoute,out var gear))gear.GetComponent<Button>().Select();
                    }
                    return;
                }
                bool restore=diagramView&&EventSystem.current&&EventSystem.current.currentSelectedGameObject==diagramView.gameObject;
                RetainStudio(true);
                Draw();
                if(restore&&diagramView&&Application.isPlaying)EventSystem.current.SetSelectedGameObject(diagramView.gameObject);
            }

            void DrawStudio(string file,Transform host,bool live)
            {
                StudioPart model;
                using var fixture=!live&&Finishing(file)?new StudioPlayer(file):null;
                var author=live?studio:fixture;
                sample=author!=null?ParseModel(author.Snapshot(),out model):ReadModel(file,out model);
                // Only the terminal return destination differs in the component gallery.
                // Keep the panel's own "cancel wire", "close checks" and other intermediate hints.
                if(gallery&&sample.TryGetValue("StudioBack",out var back))
                    back.Text=back.Text.Replace("返回妙妙工具","返回组件图鉴").Replace("返回设置","返回组件图鉴");
                if(gallery&&sample.TryGetValue("Close",out var close)&&close.Text=="返回设置")
                    close.Text="返回组件图鉴";
                if(author!=null)foreach(var part in sample.Values)part.Enabled&=StudioRuntime.Available(part.Key);
                bool Active()=>live&&studio==author&&!pendingStudio;
                void Paint(string key,string value)
                {
                    if(!Active())return;
                    author.Send(key,value);
                    pendingStudio=true;
                }
                var screen=DrawModel(library,staging,pageAssets,file,model,sample,nodes,out _,author,Active,Paint);
                Anchor(screen,0,0,1,1,14,14,-14,-14);
                if(live)foreach(var part in sample.Values.Where(p=>p.Kind=="Scroll"))
                    if(studioWidths.TryGetValue(StudioSide(part.Key),out float width))
                        nodes[part.Key].GetComponent<LayoutElement>().preferredWidth=width;
                Skin(screen.gameObject,host,false);
                if(live&&retainedCanvas)
                {
                    var placeholder=nodes["Diagram"];
                    var kept=(RectTransform)retainedCanvas.transform;
                    kept.SetParent(placeholder.parent,false);
                    kept.SetSiblingIndex(placeholder.GetSiblingIndex());
                    nodes["Diagram"]=kept;
                    Object.DestroyImmediate(placeholder.gameObject);
                    diagramView=retainedCanvas;
                    retainedCanvas=null;
                    StudioRuntime.Rebind(diagramView,studio.Diagram(),sample["Diagram"].Enabled);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
                }
                else if(nodes.TryGetValue("Diagram",out var surface))
                {
                    var graph=author!=null?author.Diagram():StudioRuntime.ReadDiagram(file);
                    var owner=studio;
                    bool Current()=>live&&studio==owner&&surface&&surface.gameObject.activeInHierarchy&&!pendingStudio&&
                        nodes.TryGetValue("Diagram",out var actual)&&actual==surface;
                    bool Receive(object gesture)
                    {
                        if(!Current())return false;
                        if(!studio.Submit(gesture))return false;
                        pendingStudio=true;
                        return true;
                    }
                    diagramView=StudioRuntime.Bind(surface,graph,sample["Diagram"].Enabled,font,Current,Receive);
                }
                if(!live)return;
                foreach(var item in sample.Values)
                {
                    string key=item.Key;
                    var target=nodes[key];
                    if(item.Kind=="Button")
                    {
                        Bind(target,()=>{if(target&&studio!=null)SendStudio(key);}).interactable=item.Enabled;
                    }
                    else if(item.Kind=="Search")
                        SearchField(target,item.Text,value=>RefreshStudioSearch(key,value));
                    else if(item.Kind is "Input" or "ConfirmedInput")
                    {
                        var input=Input(target,item.Text);
                        if(key=="Cost")input.textComponent.alignment=TextAnchor.MiddleCenter;
                        if(StudioFinishing.Multiline(key))
                        {
                            input.lineType=InputField.LineType.MultiLineNewline;
                            input.textComponent.alignment=TextAnchor.UpperLeft;
                        }
                        input.interactable=item.Enabled;
                        void Submit(string value)
                        {
                            if(!input||input.wasCanceled||value==item.Text||studio==null)return;
                            studio.Send(key,value);
                            pendingStudio=true;
                        }
                        if(item.Kind=="ConfirmedInput")input.onSubmit.AddListener(Submit);
                        else input.onEndEdit.AddListener(Submit);
                    }
                    else if(item.Kind=="Scroll"&&studioPositions.TryGetValue(key,out float position))
                    {
                        var scroll=target.GetComponent<ScrollRect>();
                        var list=scroll.content;
                        float visible=scroll.viewport?scroll.viewport.rect.height:target.rect.height;
                        var offset=list.anchoredPosition;
                        offset.y=Mathf.Clamp(position,0,Mathf.Max(0,list.rect.height-visible));
                        list.anchoredPosition=offset;
                    }
                }
            }

            // Preserve the actual input object while replacing its filtered list. This also keeps
            // IME composition, the focused control and its clear button on the original edit session.
            void RefreshStudioSearch(string key,string value)
            {
                var retained=nodes[key];
                retained.SetParent(content,false);
                var previous=nodes["CardStudio"];
                studio.Send(key,value);
                RetainStudio(false);
                nodes.Clear();
                DrawStudio(detail,content,true);
                var next=nodes[key];
                retained.SetParent(next.parent,false);
                retained.SetSiblingIndex(next.GetSiblingIndex());
                nodes[key]=retained;
                Object.DestroyImmediate(next.gameObject);
                Object.DestroyImmediate(previous.gameObject);
                LayoutRebuilder.ForceRebuildLayoutImmediate(nodes["CardStudio"]);
                Canvas.ForceUpdateCanvases();
            }
        }
    }
}
