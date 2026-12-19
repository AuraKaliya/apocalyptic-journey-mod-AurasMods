#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Aura.Gui.Preview
{
    // Only these choices are serialized. Data, material instances and listeners are rebuilt on opening.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class ShowcaseStage : MonoBehaviour
    {
        public enum Page { Settings, Components, Game }
        public Page start;
        public static Action<ShowcaseStage> Mount,Release;
        [NonSerialized] public Action<bool> Toggle;
        [NonSerialized] public Action Back,AfterInput;
        void OnEnable()
        {
            if(Application.isBatchMode)return;
            EditorApplication.delayCall-=Attach;
            EditorApplication.delayCall+=Attach;
        }
        void Attach(){if(this&&isActiveAndEnabled)Mount?.Invoke(this);}
        void OnDisable()
        {
            EditorApplication.delayCall-=Attach;
            Release?.Invoke(this);
            Toggle=null;Back=null;AfterInput=null;
        }
        bool editing;
        void Update()
        {
            if(!Application.isPlaying)return;
            var focus=EventSystem.current?.currentSelectedGameObject;
            editing=focus&&(focus.GetComponent<UnityEngine.UI.InputField>()?.isFocused==true||
                focus.GetComponent<TMPro.TMP_InputField>()?.isFocused==true);
            if(Input.GetKeyDown(KeyCode.F6))Toggle?.Invoke(false);
        }
        void LateUpdate()
        {
            // Let the EventSystem finish its input cancellation before navigating.
            if(!Application.isPlaying)return;
            AfterInput?.Invoke();
            if(!editing&&Input.GetKeyDown(KeyCode.Escape))Back?.Invoke();
        }
    }
}
#endif
