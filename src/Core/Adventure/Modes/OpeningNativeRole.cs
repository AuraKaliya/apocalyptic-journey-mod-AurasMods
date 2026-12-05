using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal static class NativeAdventureSave
    {
        // SaveInfo.Save in build 25641160 serializes these same bytes. Replace the file once after the role and its receipt agree.
        internal static void Write(SaveInfo save)
        {
            if(!Mirror.NetworkServer.active||!ReferenceEquals(save,GameSaveManager.GetNowSave())||
                string.IsNullOrWhiteSpace(save.Name)||Path.GetFileName(save.Name)!=save.Name)
                throw new InvalidOperationException("当前主机原存档不可写。");
            string path=AtomicFileStore.Resolve(SaveInfo.SavePath,save.Name+".sav");
            string nativeMode=save.modeType;string json;
            try
            {
                if(NativeModes.Attr(save) is string registered)save.modeType=registered;
                json=JsonConvert.SerializeObject(save,Formatting.Indented);
            }
            finally{save.modeType=nativeMode;}
            byte[] bytes;
            if(GameRuntimeData.isEncrypted)
            {
                using var aes=Aes.Create();
                aes.Key=Encoding.UTF8.GetBytes(GameRuntimeData.key);aes.IV=Encoding.UTF8.GetBytes(GameRuntimeData.iv);
                using var stream=new MemoryStream();
                using(var crypt=new CryptoStream(stream,aes.CreateEncryptor(),CryptoStreamMode.Write))
                using(var writer=new StreamWriter(crypt))writer.Write(json);
                bytes=stream.ToArray();
            }
            else bytes=AtomicFileStore.Utf8(json);
            try{AtomicFileStore.Write(path,bytes);}
            catch(IOException){if(AtomicFileStore.Fingerprint(path)!=AtomicFileStore.Digest(bytes))throw;}
        }
    }
}
