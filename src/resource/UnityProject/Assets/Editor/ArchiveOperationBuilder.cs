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
            var spirit=pack.LoadAsset<GameObject>(Volume).transform.Find("Pages");
            var familiar=pack.LoadAsset<GameObject>(FamiliarVolume).transform.Find("Pages");
            void Need(Transform parent,string key)
            {
                if(!parent.Find(key))throw new InvalidDataException("Missing binding "+key);
            }
            foreach(var path in new[]{"Training/Right/Ascend","Training/Right/Manage","Formation/Right/Swap","Formation/Right/Leave",
                "Inventory/Right/Enhance","Inventory/Right/Equip","Collection/Right/Showcase/Body","Training/Right/Showcase/Body"})
                Need(spirit,path);
            for(int i=0;i<3;i++)Need(spirit,"Inventory/Left/Command"+i);
            for(int i=0;i<4;i++)Need(familiar,"Growth/Right/Stage"+i);
            foreach(var id in new[]{"Rebirth","Blessings"})Need(familiar,id+"/Right/Confirm");
            for(int i=0;i<5;i++)Need(spirit,"Collection/Right/Worn/Part"+i+"/Icon");
            for(int i=0;i<6;i++)
            {
                Need(spirit,"Collection/Left/Roster/Slot"+i+"/Filled/Portrait");
                Need(spirit,"Formation/Right/Roster/Position"+i+"/Slot/Filled/Portrait");
            }
            Debug.Log("[LibraryGUI] Verified editable operation spreads, confirmation and archive control paths.");
        }
    }
}
