using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string OperationPath=Shared+"ArchiveOperation.prefab";

        // Existing assets are authoritative. Rebuild only the provider bundle when adding interaction layouts.
        public static void Operations()
        {
            string cache=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../../build/gui/bundles"));
            PackageVolumes(cache);
        }

        static GameObject MakeOperation()
        {
            var root=Root("ArchiveOperation",1920,1080);
            root.anchorMin=root.anchorMax=root.pivot=Vector2.one*.5f;
            void Column(string name,float x,float y,float width,float height,bool dialog)
            {
                var panel=Box(root,name,x,y,width,height);
                if(dialog)Pic(panel,"PaperField",false,true).raycastTarget=true;
                L(panel,"Heading",name,24,5,width-48,77,38,Wine);
                Rule(panel,"Rule",28,87,width-56);
                Box(panel,"Body",24,100,width-106,height-128);
                if(dialog)panel.gameObject.SetActive(false);
            }
            Column("Left",263,96,726,805,false);
            Column("Right",1080,96,726,805,false);
            var shade=Fill(Box(root,"Shade",0,0,1920,1080),new Color(.08f,.04f,.02f,.55f));
            shade.raycastTarget=true;shade.gameObject.SetActive(false);
            Column("Confirmation",542,174,836,720,true);
            Ribbon(root,"Back","返回",42,105,178);
            return root.gameObject;
        }

        static void CheckOperations(AssetBundle pack)
        {
            var form=pack.LoadAsset<GameObject>(OperationPath);
            if(!form||form.activeSelf||!form.transform.Find("Back").GetComponent<Button>())throw new InvalidDataException(OperationPath);
            foreach(var id in new[]{"Left","Right","Confirmation"})
            {
                var panel=form.transform.Find(id);
                if(!panel.Find("Heading").GetComponent<TMP_Text>()||((RectTransform)panel.Find("Body")).rect.height<300)
                    throw new InvalidDataException("Missing operation column "+id);
            }
            Debug.Log("[LibraryGUI] Verified archive operation panel and confirmation.");
        }
    }
}
