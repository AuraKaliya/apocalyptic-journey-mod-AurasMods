using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Aura.Foundation.Storage;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class EndingStash
    {
        public string Before="",After="",NativeSelection="",Cards="",Relics="";
        private static string Rows(IEnumerable<DataConfig> items)=>JsonConvert.SerializeObject(items,Formatting.None);
        private static string Digest(string cards,string relics)=>AtomicFileStore.Key(cards+"\n"+relics);
        internal string Actual(GameRuntimeData profile)=>Digest(Rows(profile.CardData),Rows(profile.RelicData));
        private static List<DataConfig> Pending(string field)=>(List<DataConfig>)AccessTools.Field(typeof(SafeBoxUI),field).GetValue(null);
        private static string Selection()=>AtomicFileStore.Key(Rows(Pending("OutCardList"))+"\n"+Rows(Pending("InCardList"))+"\n"+
            Rows(Pending("OutRelicList"))+"\n"+Rows(Pending("InRelicList")));
        private static bool EmptySelection()=>Pending("OutCardList").Count==0&&Pending("InCardList").Count==0&&
            Pending("OutRelicList").Count==0&&Pending("InRelicList").Count==0;
        private static List<DataConfig> Project(List<DataConfig> original,string kind)
        {
            var after=new List<DataConfig>(original);
            foreach(var item in Pending("Out"+kind+"List"))after.Remove(item);
            after.AddRange(Pending("In"+kind+"List"));return after;
        }
        internal static EndingStash Capture(GameRuntimeData profile)
        {
            var result=new EndingStash{NativeSelection=Selection()};
            result.Before=result.Actual(profile);
            result.Cards=Rows(Project(profile.CardData,"Card"));result.Relics=Rows(Project(profile.RelicData,"Relic"));
            result.After=Digest(result.Cards,result.Relics);return result;
        }
        internal bool Valid()=>Before.Length==64&&NativeSelection.Length==64&&After==Digest(Cards,Relics);
        internal void Apply(GameRuntimeData profile,bool originalWindow)
        {
            if(!Valid())throw new InvalidDataException("The original safebox evidence cannot be verified.");
            string held=Actual(profile);
            if(held!=Before&&held!=After)throw new InvalidDataException("The personal safebox has changed since the original award.");
            bool same=Selection()==NativeSelection;
            if(!same&&(!EmptySelection()||originalWindow&&held!=After))
                throw new InvalidDataException("The native pending safebox selection changed after the original window was accepted.");
            if(held==Before&&same)SafeBoxUI.SafeboxSave();
            else if(held!=After)
            {
                var cards=JsonConvert.DeserializeObject<List<DataConfig>>(Cards);
                var relics=JsonConvert.DeserializeObject<List<DataConfig>>(Relics);
                if(cards==null||relics==null||Digest(Rows(cards),Rows(relics))!=After)
                    throw new InvalidDataException("The frozen safebox items cannot be resolved by this runtime.");
                profile.CardData.Clear();profile.CardData.AddRange(cards);profile.RelicData.Clear();profile.RelicData.AddRange(relics);
            }
            if(Actual(profile)!=After)throw new InvalidDataException("Native safebox storage differs from the original plan.");
        }
    }
    internal static class EndingProfileFile
    {
        internal static void Replace(GameRuntimeData profile)
        {
            if(!ReferenceEquals(profile,Singleton<GameRuntimeData>.Instance))throw new InvalidOperationException("The original personal profile is unavailable.");
            string previous=profile.md5;
            try
            {
                profile.md5="Invalid";
                profile.md5=GameRuntimeData.Md5(JsonConvert.SerializeObject(profile,Formatting.Indented));
                string json=JsonConvert.SerializeObject(profile,Formatting.Indented);byte[] data;
                if(GameRuntimeData.isEncrypted)
                {
                    using var aes=Aes.Create();aes.Key=Encoding.UTF8.GetBytes(GameRuntimeData.key);aes.IV=Encoding.UTF8.GetBytes(GameRuntimeData.iv);
                    using var stream=new MemoryStream();
                    using(var crypt=new CryptoStream(stream,aes.CreateEncryptor(),CryptoStreamMode.Write))
                    using(var writer=new StreamWriter(crypt))writer.Write(json);
                    data=stream.ToArray();
                }
                else data=AtomicFileStore.Utf8(json);
                string path=GameRuntimeData.savePath;
                try{AtomicFileStore.Write(path,data);}
                catch(IOException){if(AtomicFileStore.Fingerprint(path)!=AtomicFileStore.Digest(data))throw;}
            }
            catch{profile.md5=previous;throw;}
        }
    }
}
