#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    [ExecuteAlways]
    public sealed partial class ComponentPreview : MonoBehaviour
    {
        public RectTransform page;
        public enum Sample { Normal, LongLabel, Empty, Disabled, Highlighted, Pressed, GeneralSettings, AdventureSettings, DiagnosticSettings }
        public Sample sample;
        public void Show(Sample value){sample=value;Apply();}
        TMP_FontAsset font;
        void OnEnable()=>OnValidate();
        void OnValidate()
        {
            EditorApplication.delayCall-=Apply;
            if(!Application.isBatchMode)EditorApplication.delayCall+=Apply;
        }
        void OnDisable()
        {
            EditorApplication.delayCall-=Apply;
            if(settingsPage)DestroyImmediate(settingsPage);
            if(settingsFont)DestroyImmediate(settingsFont);
            if(font)DestroyImmediate(font);
        }
        void Apply()
        {
            if(!this || !isActiveAndEnabled || !page)return;
            if(settingsPage)DestroyImmediate(settingsPage);
            if(sample>=Sample.GeneralSettings){ShowSettings();return;}
            if(!font&&TMP_Settings.instance)
            {
                font=TMP_FontAsset.CreateFontAsset("Microsoft YaHei","Regular",36);
                if(font)font.hideFlags=HideFlags.HideAndDontSave;
            }
            foreach(var t in page.GetComponentsInChildren<TMP_Text>(true))if(font)t.font=font;
            page.Find("Summary/Name").GetComponent<TMP_Text>().text=sample==Sample.Empty?"暂无精灵":
                sample==Sample.LongLabel?"红心女仆 · 长名称与本地化文字排版示例 · 星海之庭":"红心女仆";
            page.Find("Summary/Details").GetComponent<TMP_Text>().text=sample==Sample.Empty?"尚未收藏":"等级 18　速度 12";
            var b=page.Find("Apply").GetComponent<Button>();
            b.interactable=sample!=Sample.Disabled;
            b.targetGraphic.canvasRenderer.SetColor(sample==Sample.Highlighted?b.colors.highlightedColor:
                sample==Sample.Pressed?b.colors.pressedColor:b.interactable?b.colors.normalColor:b.colors.disabledColor);
        }
    }
}
#endif
