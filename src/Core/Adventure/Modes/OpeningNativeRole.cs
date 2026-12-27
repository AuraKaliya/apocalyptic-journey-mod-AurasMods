using System;
using System.IO;
using System.Reflection;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal static class NativeAdventureSave
    {
        // SaveInfo.Save catches validation failures. A transactional caller must receive the failure
        // before acknowledging a receipt. Use its exact validator and the native atomic store.
        internal static readonly Action<string,string> Validate=(Action<string,string>)typeof(SaveInfo)
            .GetMethod("ValidateJson",BindingFlags.NonPublic|BindingFlags.Static,null,new[]{typeof(string),typeof(string)},null)!
            .CreateDelegate(typeof(Action<string,string>));
        internal static void Write(SaveInfo save)
        {
            if(!Mirror.NetworkServer.active||!ReferenceEquals(save,GameSaveManager.GetNowSave())||
                string.IsNullOrWhiteSpace(save.Name)||Path.GetFileName(save.Name)!=save.Name)
                throw new InvalidOperationException("当前主机原存档不可写。");
            NativeWriteReceipt.Check(save);
            string nativeMode=save.modeType;string json;
            try
            {
                if(NativeModes.Attr(save) is string registered)save.modeType=registered;
                json=JsonConvert.SerializeObject(save,Formatting.Indented);
            }
            finally{save.modeType=nativeMode;}
            if(!NativeModes.WriteIndexed(save,json))
                Store(AtomicFileStore.Resolve(SaveInfo.SavePath,save.Name+".sav"),save.Name,json);
        }
        internal static void Store(string path,string name,string json)
        {
            SaveFileStorage.Write(path,json,text=>Validate(text,name));
            if(SaveFileStorage.ReadJson(path)!=json)throw new IOException("原生存档与提交内容不一致。");
        }
    }
}
