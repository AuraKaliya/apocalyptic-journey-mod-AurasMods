using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Files;

internal sealed partial class SystemFileStore
{
    private sealed partial class Api : IPlayerJsonExport
    {
        public Result<string> ExportJson(ScopeRef scope,string displayName,string json)
        {
            var guard=access.CheckWrite(scope);
            if(!guard.IsSuccess)return Result<string>.Failure(guard.Error);
            if(!access.HasLocalPlayer)return Result<string>.Failure(CoreErrorCode.NotAuthorized,"需要先载入本人档案。");
            if(!ValidId(displayName)||displayName.Length>64||displayName.IndexOfAny(Path.GetInvalidFileNameChars())>=0||
                displayName.Any(c=>c=='/'||c=='\\'||c==':')||string.IsNullOrEmpty(json))
                return Result<string>.Failure(CoreErrorCode.InvalidInput,"请检查文件名称和导出内容。");
            var result=Checked(()=>
            {
                var bytes=AtomicFileStore.Utf8(json);
                if(bytes.Length>2*1024*1024||JToken.Parse(json,new JsonLoadSettings{DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error}) is not JObject)
                    return Result<string>.Failure(CoreErrorCode.InvalidInput,"请选择不超过 2 MiB 的 JSON 对象。");
                var identity=new JArray(access.Provider.Value,access.LocalPlayer.Id).ToString(Formatting.None);
                var folder=AtomicFileStore.Resolve(store.root,"Exports/Json/"+AtomicFileStore.Key(identity).Substring(0,16));
                string name=DateTime.Now.ToString("yyyyMMdd-HHmmss-fff",CultureInfo.InvariantCulture)+"-"+displayName+".json";
                string path=AtomicFileStore.Resolve(folder,name);
                string staged=AtomicFileStore.Resolve(folder,"."+Guid.NewGuid().ToString("N")+".tmp");
                try
                {
                    AtomicFileStore.Write(staged,bytes);
                    // Move only after the full document is durable. A colliding export is never replaced.
                    try{File.Move(staged,path);}
                    catch(IOException) when(File.Exists(path)){return Result<string>.Failure(CoreErrorCode.Conflict,"同名导出已存在，请重试。");}
                    return Result<string>.Success(name);
                }
                finally{if(File.Exists(staged))File.Delete(staged);}
            });
            if(result.IsSuccess||result.Error.Code==CoreErrorCode.Conflict)return result;
            return Result<string>.Failure(result.Error.Code,result.Error.Code==CoreErrorCode.InvalidInput
                ?"导出内容无效或超过 2 MiB。":"未能写入导出目录，请检查可用空间和权限。");
        }
    }
}
