using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Aura.Gui.Preview;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEditor;
using UnityEditor.SceneManagement;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        const string ShowcaseFolder="Assets/Preview/Components/";
        const string SettingsPath=ShowcaseFolder+"SettingsShowcase.unity";
        const string GamePath=ShowcaseFolder+"GameShowcase.unity";
        const string GalleryPath=ShowcaseFolder+"ComponentShowcase.unity";
        static readonly Dictionary<ShowcaseStage,Showcase> stages=new();

        [InitializeOnLoadMethod]
        static void HookStages()
        {
            ShowcaseStage.Mount=Attach;
            ShowcaseStage.Release=Detach;
            if(Application.isBatchMode)return;
            // During command-line startup the saved editor layout can replace the first delayCall.
            // Wait for a live Game view dock. Leave later user tab changes alone.
            if(!SessionState.GetBool(ViewReady,false)&&Environment.GetCommandLineArgs().Any(arg=>
                arg=="Aura.Gui.Editor.CoreCommonBuilder.OpenSettingsShowcase"||
                arg=="Aura.Gui.Editor.CoreCommonBuilder.OpenComponentShowcase"))
                EditorApplication.update+=FocusAfterLoad;
            EditorApplication.delayCall+=()=>
            {
                foreach(var stage in Object.FindObjectsByType<ShowcaseStage>(FindObjectsSortMode.None))
                    if(stage.isActiveAndEnabled&&!stages.ContainsKey(stage))Attach(stage);
            };
            AssemblyReloadEvents.beforeAssemblyReload+=ReleaseStages;
            EditorApplication.playModeStateChanged+=state=>
            {
                if(state is PlayModeStateChange.ExitingEditMode or PlayModeStateChange.ExitingPlayMode)
                    ReleaseStages();
                else if(state is PlayModeStateChange.EnteredEditMode or PlayModeStateChange.EnteredPlayMode)
                    foreach(var stage in Object.FindObjectsByType<ShowcaseStage>(FindObjectsSortMode.None))
                        if(stage.isActiveAndEnabled)Attach(stage);
            };
        }

        const string ViewReady="Aura.Showcase.GameViewReady";
        static void FocusAfterLoad()
        {
            if(EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode)return;
            var scene=SceneManager.GetActiveScene();
            if(!scene.isLoaded||!scene.IsValid())return;
            var stage=scene.GetRootGameObjects().Select(go=>go.GetComponent<ShowcaseStage>()).FirstOrDefault(s=>s);
            if(!stage)return;
            EditorApplication.update-=FocusAfterLoad;
            Attach(stage);
            Selection.activeGameObject=stage.gameObject;
            var game=typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if(game!=null)EditorWindow.GetWindow(game).Focus();
            else EditorApplication.ExecuteMenuItem("Window/General/Game");
            EditorApplication.QueuePlayerLoopUpdate();
            SessionState.SetBool(ViewReady,true);
            Debug.Log("[Showcase] Display "+scene.path+" in "+EditorWindow.focusedWindow?.GetType().Name+
                " · "+stage.GetComponent<Canvas>().pixelRect);
        }

        static void ReleaseStages()
        {
            foreach(var stage in stages.Keys.ToArray())Detach(stage);
        }

        static void Attach(ShowcaseStage stage)
        {
            if(stages.ContainsKey(stage)||!stage.gameObject.scene.IsValid())return;
            if(EditorSceneManager.IsPreviewScene(stage.gameObject.scene))return;
            var view=new Showcase(stage);
            stages.Add(stage,view);
            stage.Toggle=_=>view.Switch();
            stage.Back=view.Back;
            stage.AfterInput=view.StudioFrame;
            try{if(stage.start==ShowcaseStage.Page.Game)view.ShowGame();else view.Show(stage.start==ShowcaseStage.Page.Components);}
            catch{Detach(stage);throw;}
        }

        static void Detach(ShowcaseStage stage)
        {
            if(!stages.TryGetValue(stage,out var view))return;
            stages.Remove(stage);
            stage.Toggle=null;stage.Back=null;stage.AfterInput=null;
            view.Dispose();
        }

        static void CreateStage(string path,ShowcaseStage.Page page)
        {
            if(File.Exists(path))return;
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,Application.isBatchMode?NewSceneMode.Single:NewSceneMode.Additive);
            try
            {
                var go=new GameObject(Path.GetFileNameWithoutExtension(path),typeof(RectTransform),
                    typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
                SceneManager.MoveGameObjectToScene(go,scene);
                go.GetComponent<Canvas>().renderMode=RenderMode.ScreenSpaceOverlay;
                var scaler=go.GetComponent<CanvasScaler>();
                scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution=new Vector2(1920,1080);
                scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
                go.AddComponent<ShowcaseStage>().start=page;
                var events=new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
                SceneManager.MoveGameObjectToScene(events,scene);
                if(!EditorSceneManager.SaveScene(scene,path))throw new IOException(path);
            }
            finally{if(!Application.isBatchMode)EditorSceneManager.CloseScene(scene,true);}
        }

        [MenuItem("Aura/GUI/设置模拟 _F7",false,1)]
        public static void OpenSettingsShowcase()=>OpenShowcase(SettingsPath);
        [MenuItem("Aura/GUI/组件图鉴 _F8",false,2)]
        public static void OpenComponentShowcase()=>OpenShowcase(GalleryPath);
        [MenuItem("Aura/GUI/游戏场景预览 _F9",false,3)]
        public static void OpenGameShowcase()=>OpenShowcase(GamePath);
        static void OpenShowcase(string path)
        {
            if(EditorApplication.isPlayingOrWillChangePlaymode)
            {
                foreach(var view in stages.Values)if(path==GamePath)view.ShowGame();else view.Show(path==GalleryPath);
                return;
            }
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=path)
            {
                if(!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())return;
                scene=EditorSceneManager.OpenScene(path,OpenSceneMode.Single);
            }
            var stage=scene.GetRootGameObjects().Single(o=>o.GetComponent<ShowcaseStage>()).GetComponent<ShowcaseStage>();
            if(stages.TryGetValue(stage,out var current)){if(path==GamePath)current.ShowGame();else current.Show(path==GalleryPath);}
            else Attach(stage);
            Selection.activeGameObject=stage.gameObject;
            EditorApplication.update-=FocusAfterLoad;
            EditorApplication.update+=FocusAfterLoad;
            EditorApplication.QueuePlayerLoopUpdate();
            Debug.Log("[Showcase] Ready "+path+" "+stages[stage].PageName);
        }

        [CustomEditor(typeof(ShowcaseStage))]
        public sealed class ShowcaseInspector:UnityEditor.Editor
        {
            public override void OnInspectorGUI()
            {
                var stage=(ShowcaseStage)target;
                if(!stages.TryGetValue(stage,out var view))
                {
                    if(GUILayout.Button("载入预览"))Attach(stage);
                    return;
                }
                EditorGUILayout.LabelField("妙妙工具    /    界面预览",EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("在 Game 视图查看。播放后可点击操作，F6 切换展示，Esc 返回。所有更改仅保留在本次预览。",MessageType.Info);
                EditorGUILayout.BeginHorizontal();
                if(GUILayout.Button("设置模拟"))view.Show(false);
                if(GUILayout.Button("组件图鉴"))view.Show(true);
                if(GUILayout.Button("游戏场景预览"))view.ShowGame();
                EditorGUILayout.EndHorizontal();
                var tabs=view.Tabs;
                int chosen=GUILayout.SelectionGrid(view.PageIndex,tabs,2);
                if(chosen!=view.PageIndex)view.Choose(chosen);
                if(GUILayout.Button("返回上层"))view.Back();
                if(GUILayout.Button("重读目录和样张")){Detach(stage);Attach(stage);return;}
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("选择源预制体",EditorStyles.boldLabel);
                var source=Read();
                int index=GUILayout.SelectionGrid(-1,source.components.Select(c=>c.id).ToArray(),2);
                if(index>=0)
                {
                    var asset=source.Prefab(source.components[index].id);
                    EditorGUIUtility.PingObject(asset);
                }
            }
        }
    }
}
