using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.State.Files;

internal static class NativeProfileFile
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
