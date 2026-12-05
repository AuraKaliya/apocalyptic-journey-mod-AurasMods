using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private void ArchiveExpeditionExit(FinalePhase exit)
        {
            if(World.IsRemote||installedPlan?.Expedition?.Choices==null||exit.Ending!="Evacuation")return;
            var floor=ReadFloor()??throw new InvalidOperationException("尚未读取原楼层，暂不结束已受理的资产。");
            if(exit.Run!=floor.Save||exit.Mode!=floor.Mode||!exit.Expected(World.LocalMember))throw new InvalidOperationException("撤离与真实原存档或房主身份不符。");
            var missing=new JArray();
            foreach(var row in ChoiceBook(floor).Rows.Values.Where(r=>r.Accepted).OrderBy(r=>r.Id,StringComparer.Ordinal))
                foreach(string member in row.Members.Where(m=>!row.Proofs.ContainsKey(m)).OrderBy(m=>m,StringComparer.Ordinal))
                {
                    if(exit.Expected(member))throw new InvalidOperationException("撤离名单仍有在场玩家的确认资产尚未到账。");
                    row.Checkpoints.TryGetValue(member,out var progress);row.Approvals.TryGetValue(member,out var approval);
                    missing.Add(new JObject{["member"]=member,["operation"]=row.Operation(member),["decision"]=row.Id,["floor"]=row.Floor,
                        ["state"]=approval==null?"CancelledBeforeGrant":"NeedsReconciliation",["last"]=progress?.Ordinal??0,
                        ["lastStep"]=progress?.Step,["fingerprint"]=progress?.Digest,["source"]=row.Source,
                        ["plan"]=approval==null?null:JObject.FromObject(approval.Plan),["observations"]=approval==null?null:new JArray(approval.Observed)});
                }
            if(missing.Count==0)return;
            var body=new JObject{["version"]=1,["host"]=World.LocalMember,["save"]=exit.Run,["run"]=floor.Run,["mode"]=exit.Mode,
                ["exit"]=exit.Operation,["members"]=new JArray(exit.Members),["claims"]=missing};
            string path=Path.Combine(World.ExpeditionExitDirectory(),exit.Operation.Substring(0,32)+".json");
            byte[] bytes=AtomicFileStore.Utf8(new JObject{["record"]=body,["sha256"]=OpeningOrder.Hash(body)}.ToString(Formatting.None));
            try
            {
                if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new InvalidDataException("同一撤离已存在不同的资产终态。");
            }
            catch(FileNotFoundException){AtomicFileStore.Write(path,bytes);}
            catch(DirectoryNotFoundException){AtomicFileStore.Write(path,bytes);}
            if(AtomicFileStore.Fingerprint(path)!=AtomicFileStore.Digest(bytes))throw new IOException("离线受益人的结算存档未能回读。");
        }
    }

    internal sealed partial class AdventureModeService
    {
        internal string ExpeditionExitDirectory()
        {
            if(!HostAccess.IsProfileReady||!HostAccess.HasLocalPlayer)throw new InvalidOperationException("请先载入原房主的本机资料。");
            return AtomicFileStore.Resolve(FinaleRoot,"exp/history/"+AtomicFileStore.Key(LocalMember).Substring(0,24));
        }
        internal string[] RecentExpeditionExits()
        {
            if(!HostAccess.IsProfileReady||!HostAccess.HasLocalPlayer)return Array.Empty<string>();
            var result=new List<string>();var dir=ExpeditionExitDirectory();
            string[] files;try{files=Directory.GetFiles(dir,"*.json");}catch(DirectoryNotFoundException){return Array.Empty<string>();}
            foreach(string file in files.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var envelope=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(file)));
                    if(envelope["record"] is not JObject record||(int?)record["version"]!=1||(string?)record["host"]!=LocalMember||
                        (string?)envelope["sha256"]!=OpeningOrder.Hash(record)||record["claims"] is not JArray claims||
                        (string?)record["exit"] is not string exit||exit.Length!=64||Path.GetFileNameWithoutExtension(file)!=exit.Substring(0,32))
                        throw new InvalidDataException();
                    foreach(var claim in claims)
                    {
                        string status=(string?)claim["state"]=="CancelledBeforeGrant"?"撤离前未发出，已取消":"已发出，等待核验原资产";
                        result.Add("第 "+claim["floor"]+" 层 · "+claim["member"]+" · "+status+" · 房主已核 "+claim["last"]+" 步 · 原操作 "+claim["operation"]);
                    }
                }
                catch(Exception e) when(e is IOException||e is FormatException||e is JsonException||e is UnauthorizedAccessException)
                {result.Add("一份本机撤离记录暂时无法读取。");}
            }
            return result.ToArray();
        }
    }

    internal sealed partial class ExpeditionChoicePanel
    {
        private bool historyOpen;
        private ViewRegistration? history;
        private void RegisterHistory()
        {
            var view=views.RegisterView(new ViewDefinition("ExpeditionExitHistory","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Overlay,new ViewRect(.12f,.15f,.88f,.86f)),capturesInput:true),ctx=>
            {
                if(!historyOpen)return Hidden();
                var lines=world.RecentExpeditionExits();var rows=lines.Select((x,i)=>new ViewComponent("L"+i,ComponentKind.Text,x)).ToList();
                if(rows.Count==0)rows.Add(new ViewComponent("Empty",ComponentKind.Text,"这份本机房主资料没有离线成员的撤离记录。"));
                rows.Add(new ViewComponent("Close",ComponentKind.Button,"关闭"));return new ViewComponent("Rows",ComponentKind.Scroll,children:rows);
            },(ctx,action)=>{historyOpen=false;return views.Refresh(history!);});
            if(!view.IsSuccess)throw new InvalidOperationException(view.Error.Message);history=view.Value;
            var icon=views.RegisterView(new ViewDefinition("OpenExpeditionExitHistory","1",ScopeKind.Runtime,
                new MountSpec(ViewSurface.Menu,new ViewRect(.02f,.25f,.18f,.31f))),ctx=>
                world.HostAccess.IsProfileReady&&Directory.Exists(world.ExpeditionExitDirectory())?new ViewComponent("Open",ComponentKind.Button,"循环冒险撤离记录"):Hidden(),(ctx,action)=>
            {
                if(choices.HasPendingInput)return AdventureModeService.No(CoreErrorCode.Conflict,"请先完成当前输入。");
                historyOpen=true;return views.Refresh(history!);
            });
            if(!icon.IsSuccess)throw new InvalidOperationException(icon.Error.Message);
        }
    }
}
