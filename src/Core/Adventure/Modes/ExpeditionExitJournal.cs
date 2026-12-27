using Aura.Core.Api.GUI;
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
            foreach(var card in ChoiceBook(floor).Deferred?.OrderBy(c=>c.Step,StringComparer.Ordinal)??Enumerable.Empty<ExpeditionDeferredCard>())
            {
                var row=ChoiceBook(floor).Rows[card.Decision];
                missing.Add(new JObject{["member"]=card.Member,["operation"]=row.Operation(card.Member),["decision"]=card.Decision,
                    ["floor"]=row.Floor,["state"]=exit.Expected(card.Member)?"DeferredAtExit":"OfflineDeferred",
                    ["last"]=1,["lastStep"]=card.Step,["card"]=JObject.FromObject(card)});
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
            if(AtomicFileStore.Fingerprint(path)!=AtomicFileStore.Digest(bytes))throw new IOException("本次撤离记录未能回读。");
        }
    }

    internal sealed partial class AdventureModeService
    {
        internal sealed class ExpeditionExitEntry
        {
            internal readonly bool Readable;
            internal readonly string Floor,Member,Status,Progress;
            internal ExpeditionExitEntry(bool readable,string floor="",string member="",string status="",string progress="")
            {Readable=readable;Floor=floor;Member=member;Status=status;Progress=progress;}
        }
        internal string ExpeditionExitDirectory()
        {
            if(!HostAccess.IsProfileReady||!HostAccess.HasLocalPlayer)throw new InvalidOperationException("请先载入原房主的本机资料。");
            return AtomicFileStore.Resolve(FinaleRoot,"exp/history/"+AtomicFileStore.Key(LocalMember).Substring(0,24));
        }
        internal static IEnumerable<ExpeditionExitEntry> DescribeExitClaims(JArray claims,string host,Dictionary<string,string> members)
        {
            string Member(string? key)
            {
                if(string.IsNullOrWhiteSpace(key))return "成员";
                if(key==host)return "本人";
                if(!members.TryGetValue(key,out var name))members[key]=name="成员 "+(members.Count+1);
                return name;
            }
            // Each archived card remains individually identifiable on disk. The
            // player-facing table aggregates only within a single exit and floor.
            foreach(var group in claims.GroupBy(c=>(Actor:(string?)c["member"],Floor:c["floor"]?.ToString()??"",State:(string?)c["state"])))
            {
                string member=Member(group.Key.Actor);
                if(group.Key.State is "DeferredAtExit" or "OfflineDeferred")
                {
                    string status=group.Key.State=="DeferredAtExit"?"已确认撤离，赠牌未领取":"离线待领，已保留原单";
                    yield return new ExpeditionExitEntry(true,group.Key.Floor,member,status,"待领 "+group.Count()+" 张");
                }
                else foreach(var claim in group)
                    yield return new ExpeditionExitEntry(true,group.Key.Floor,member,
                        group.Key.State=="CancelledBeforeGrant"?"撤离前未发出，已取消":"已发出，等待到账确认",
                        "已核 "+(claim["last"]?.ToString()??"0")+" 步");
            }
        }
        internal ExpeditionExitEntry[] RecentExpeditionExitEntries()
        {
            if(!HostAccess.IsProfileReady||!HostAccess.HasLocalPlayer)return Array.Empty<ExpeditionExitEntry>();
            var result=new List<ExpeditionExitEntry>();var dir=ExpeditionExitDirectory();
            string[] files;try{files=Directory.GetFiles(dir,"*.json");}catch(DirectoryNotFoundException){return Array.Empty<ExpeditionExitEntry>();}
            var members=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(string file in files.OrderByDescending(File.GetLastWriteTimeUtc))
            {
                try
                {
                    var envelope=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(file)));
                    if(envelope["record"] is not JObject record||(int?)record["version"]!=1||(string?)record["host"]!=LocalMember||
                        (string?)envelope["sha256"]!=OpeningOrder.Hash(record)||record["claims"] is not JArray claims||
                        (string?)record["exit"] is not string exit||exit.Length!=64||Path.GetFileNameWithoutExtension(file)!=exit.Substring(0,32))
                        throw new InvalidDataException();
                    result.AddRange(DescribeExitClaims(claims,LocalMember,members));
                }
                catch(Exception e) when(e is IOException||e is FormatException||e is JsonException||e is UnauthorizedAccessException)
                {result.Add(new ExpeditionExitEntry(false));}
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
                new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Close"),ctx=>
            {
                if(!historyOpen)return Hidden();
                var entries=world.RecentExpeditionExitEntries();
                var headerNodes=new List<ViewComponent>
                {
                    GuiControls.Heading("Title","循环冒险撤离记录"),
                    GuiControls.Label("Subtitle","查看本人和队伍成员撤离时的待领赠牌与结算进度。")
                };
                if(entries.Any(e=>e.Readable))
                    headerNodes.Add(GuiControls.TableRow("TableHeader",GuiControls.Section("ColFloor","楼层"),
                        GuiControls.Section("ColMember","成员"),GuiControls.Section("ColStatus","结算状态"),GuiControls.Section("ColProgress","数量或进度")));
                var bodyNodes=new List<ViewComponent>();
                if(entries.Length==0)bodyNodes.Add(GuiControls.Label("Empty","这份本机房主资料没有待领赠牌或未结清的撤离记录。"));
                else for(int i=0;i<entries.Length;i++)
                {
                    var item=entries[i];
                    bodyNodes.Add(item.Readable
                        ?GuiControls.TableRow("Row/"+i,GuiControls.Label("Floor/"+i,"第 "+item.Floor+" 层"),
                            GuiControls.Label("Member/"+i,item.Member),GuiControls.Label("Status/"+i,item.Status),
                            GuiControls.Label("Steps/"+i,item.Progress))
                        :GuiControls.Label("Unreadable/"+i,"一份本机撤离记录暂时无法读取。"));
                }
                var header=new ViewComponent("Header",ComponentKind.Column,children:headerNodes);
                var body=GuiControls.List("Body",bodyNodes);
                var footer=GuiControls.Row("Footer",GuiControls.Action("Refresh","刷新"),GuiControls.Primary("Close","关闭"));
                return GuiControls.Detail("ExitHistory",GuiDetailLayout.Records,header,body,footer);
            },(ctx,action)=>
            {
                if(action.Key=="Refresh")return views.Refresh(history!);
                historyOpen=false;return views.Refresh(history!);
            });
            if(!view.IsSuccess)throw new InvalidOperationException(view.Error.Message);history=view.Value;
            var icon=((IGuiSource)views).Gui.Register(new GuiEntry("ExpeditionExitHistory","循环冒险撤离记录",GuiArea.Settings,_=>{historyOpen=false;views.Refresh(history!);},order:60,group:"记录与回放"),ctx=>
            {
                if(choices.HasPendingInput)return AdventureModeService.No(CoreErrorCode.Conflict,"请先完成当前输入。");
                historyOpen=true;return views.Refresh(history!);
            },_=>world.HostAccess.IsProfileReady&&Directory.Exists(world.ExpeditionExitDirectory()));
            if(!icon.IsSuccess)throw new InvalidOperationException(icon.Error.Message);
        }
    }
}
