using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private ExpeditionOpening? activeGrantOpening;
        private void CloseGrantOpening()
        {
            if(activeGrantOpening is {} binding)OpeningNativeRole.RetireCallbacks(binding.Role,binding.Order);
            activeGrantOpening=null;
        }
        internal sealed class ExpeditionOpening
        {
            internal readonly RoleTable Role;
            internal readonly OpeningOrder Order;
            internal readonly OriginWriteJournal? Journal;
            private readonly Api.Hosting.ScopeRef scope;
            internal ExpeditionOpening(Api.Hosting.ScopeRef scope,RoleTable role,OpeningOrder order,OriginWriteJournal? journal=null)
            {this.scope=scope;Role=role;Order=order;Journal=journal;}
            internal bool Owns(Api.Hosting.ScopeRef current,string save,RoleTable? role)=>
                scope.Equals(current)&&Order.Save==save&&role!=null&&ReferenceEquals(Role,role)&&role.Id==Order.Player;
            private readonly HashSet<string> delivering=new(StringComparer.Ordinal);
            internal bool MayDeliver(string id)
            {
                var state=OpeningNativeRole.Read(Role,Order);
                return state!=null&&state.Began&&state.Issued&&state.Waiting.Contains(id)&&
                    !state.Children.ContainsKey(id)&&delivering.Add(id)&&(Journal==null||Journal.StartChild(id));
            }
        }
        private static string GrantMark(string id)=>ChoiceColumn+".Member."+id;
        internal static string PhysicalDigest(RoleTable role,string key,string? expected=null)
        {
            var data=JObject.FromObject(role);
            if(data.GetValue("SpecialVarMap",StringComparison.OrdinalIgnoreCase) is JObject marks)
            {
                AdventureModeService.OmitAwardProtocol(marks);
                marks.Remove(OpeningNativeRole.Sync);
                if(key.Length>0)marks.Remove(key);
            }
            return OpeningBaseline.RoleDigests(data).Match(expected);
        }
        private static void AddTag(DataConfig card,string name,bool add)
        {
            var tags=ExpeditionGrant.Tags(card).ToList();if(add){if(!tags.Contains(name))tags.Add(name);}else tags.RemoveAll(t=>t==name);
            card.Vars["Tag"]=string.Join("|",tags);
        }
        private void SettleExpeditionGrants(ExpeditionFloor f)
        {
            if(World.HostAccess.HasLocalPlayer&&RoleTable.Instance is RoleTable local&&local.IsStarted&&local.Id==World.LocalMember)
            {
                var waiting=LocalExpeditionRows().FirstOrDefault(d=>d.Accepted&&d.Members.Contains(local.Id)&&!d.Proofs.ContainsKey(local.Id));
                if(waiting!=null)ApplyPersonal(f,waiting,local);
            }
            if(World.IsRemote)return;
            var active=ChoiceBook(f);
            if(!active.Rows.Values.Any(r=>r.Accepted&&!r.SharedApplied))return;
            var book=active.ForEdit();var members=World.VerifiedFinaleMembers();if(members.Length==0)return;
            bool changed=false;int pressure=0,evolution=0;
            foreach(var row in book.Rows.Values.Where(r=>r.Accepted&&(!r.SharedApplied||r.Members.Any(id=>!r.Proofs.ContainsKey(id)))))
            {
                if(row.CanComplete(members))
                {
                    var terms=row.Effects();pressure=checked(pressure+row.Passive+(row.TeamMissing??0)+terms.Where(e=>e.Kind==ExpeditionEffect.RaisePressure).Sum(e=>e.Count));
                    evolution=checked(evolution+terms.Where(e=>e.Kind==ExpeditionEffect.EvolveEnemies).Sum(e=>e.Count));row.SharedApplied=true;changed=true;
                }
            }
            if(changed)PersistDecisions(f,book,pressure,evolution);
        }
        internal static string StampGrantStep(RoleTable role,string step)
        {
            string key=GrantMark(step);role.SpecialVarMap[key]=PhysicalDigest(role,key);
            return ExpeditionGrant.Fingerprint(role);
        }
        // The local cursor can be one step ahead of the host's last durable checkpoint.
        // Rebuild that result only from a completed setter and all its physical children.
        internal static bool RestoreScriptCheckpoint(string root,ExpeditionDecision row,ExpeditionGrant grant,RoleTable role,
            Func<DataType,string,string> source)
        {
            int index=grant.Cursor-1;
            if(index<0||index>=grant.Steps.Count||grant.Player!=role.Id||!row.OriginalRoles.TryGetValue(role.Id,out var original)||
                !row.Approvals.TryGetValue(role.Id,out var approval)||index>=approval.Plan.Steps.Count)return false;
            var done=grant.Steps[index];
            row.Checkpoints.TryGetValue(role.Id,out var checkpoint);
            if(done.Kind is not (ExpeditionEffect.GiveOrigin or ExpeditionEffect.GiveBlessing)||string.IsNullOrEmpty(done.OriginSite)||done.Opening is not {} order||
                (checkpoint?.Ordinal??0)!=index||approval.Plan.Steps[index].Id!=done.Id||
                done.Started!=(checkpoint?.Digest??original)||ExpeditionGrant.Fingerprint(role,done.Started)!=done.Started||
                order.Intent!=done.Id||order.OperationSuffix!="."+done.Id||order.Player!=role.Id||order.Save!=row.Save||
                order.Mode!=row.Mode||!order.HasSources(source))return false;
            var journal=OriginWriteJournal.Open(root,order,done.OriginSite);
            if(!journal.HasCompletedScript||!OpeningNativeRole.Apply(role,order,journal).IsSuccess)return false;
            return StampGrantStep(role,done.Id)==done.Actual;
        }
        private void ApplyPersonal(ExpeditionFloor f,ExpeditionDecision row,RoleTable role)
        {
            string operation=row.Operation(role.Id),marker=GrantMark(operation);
            string path=AtomicFileStore.Resolve(World.FinaleRoot,"exp/"+operation.Substring(0,32)+".json");
            var g=ExpeditionGrant.Read(path,row,role.Id);
            if(!row.OriginalRoles.ContainsKey(role.Id))
            {
                if(g!=null)throw new InvalidOperationException("角色原单还在，但原房主尚未恢复其原批准。");
                if(RefreshRecipientOffer(row,role))return;
                var planned=ExpeditionGrant.Plan(row,role,World.OpeningSource);
                World.SubmitExpeditionProgress(row,"prepare",0,"",ExpeditionGrant.Fingerprint(role),role,planned.Draws());
                return;
            }
            if(role.SpecialVarMap.TryGetValue(marker,out var completed))
            {
                var proof=JObject.Parse(completed);
                if((string?)proof["operation"]!=operation||(string?)proof["after"]!=PhysicalDigest(role,marker,(string?)proof["after"]))
                    throw new InvalidOperationException("这笔原操作的受益人或已见证的原角色实值已变化，等待原档。");
                if(g==null)throw new InvalidOperationException("原角色携有完成凭据，等待恢复本人原单核实末项。");
                World.SubmitExpeditionProgress(row,"complete",g.Cursor,"",ExpeditionGrant.Fingerprint(role),role);
                return;
            }
            if(g==null)
            {
                if(installedPlan==null||Stamp(installedPlan)!=row.Source)throw new InvalidOperationException("原选择已受理，等待恢复原发布版本再首次准备原件。");
                if(!row.OriginalRoles.TryGetValue(role.Id,out var before)||before!=ExpeditionGrant.Fingerprint(role,before))
                    throw new InvalidOperationException("等待主客同步本次受理的原角色；没有重复施加资产。");
                if(!row.Approvals.TryGetValue(role.Id,out var approval))throw new InvalidOperationException("等待房主冻结本人的逐件清单。");
                g=JObject.FromObject(approval.Plan).ToObject<ExpeditionGrant>()??throw new FormatException("原清单不可读。");
                if(g.Missing!=row.ExpectedMissing[role.Id])throw new InvalidOperationException("主客的目标与无目标分支不同，等待原角色。");
                AtomicFileStore.Write(path,AtomicFileStore.Utf8(g.Encode()));
            }
            void Save()=>AtomicFileStore.Write(path,AtomicFileStore.Utf8(g.Encode()));
            bool PersistProgress()
            {
                if(g.Cursor==0)return true;
                var done=g.Steps[g.Cursor-1];
                if(row.Checkpoints.TryGetValue(role.Id,out var checkpoint)&&checkpoint.Ordinal==g.Cursor&&
                    checkpoint.Digest==done.Actual&&checkpoint.Step==done.Id)return true;
                if(ExpeditionGrant.Fingerprint(role,done.Actual)!=done.Actual&&
                    !RestoreScriptCheckpoint(World.FinaleRoot,row,g,role,World.OpeningSource))
                    throw new InvalidOperationException("原角色和该步物理结果不一致，保留原单等待恢复。");
                return World.SubmitExpeditionProgress(row,"checkpoint",g.Cursor,done.Id,done.Actual,role);
            }
            while(g.Cursor<g.Steps.Count)
            {
                if(!PersistProgress())return;
                var s=g.Steps[g.Cursor];bool scripted=s.Kind==ExpeditionEffect.GiveOrigin||s.Kind==ExpeditionEffect.GiveBlessing;
                if(s.Started.Length==0)
                {
                    string expected=g.Cursor==0?row.OriginalRoles[role.Id]:g.Steps[g.Cursor-1].Actual;
                    string before=ExpeditionGrant.Fingerprint(role,expected);
                    if(before!=expected)throw new InvalidOperationException("原角色已在两步之间改变，保留待核的原单。");
                    s.Started=before;
                    if(scripted)
                    {
                        s.Opening=g.ForScript(row,s,OpeningBaseline.Read(role,expected:before),World.OpeningSource);
                        if(s.Opening.OriginAdds.Any(n=>n>0)||s.Opening.Blessings.Length!=0)
                            s.OriginSite=OriginWriteJournal.Open(World.FinaleRoot,s.Opening,"").Site;
                    }
                    Save();
                    if(!scripted)ApplyAsset(role,s,Save);
                }
                else if(!scripted)
                {
                    if(!role.SpecialVarMap.TryGetValue(GrantMark(s.Id),out var evidence)||evidence!=PhysicalDigest(role,GrantMark(s.Id),evidence))
                        throw new InvalidOperationException("原生调用已受理但其原成果无法核实，保留待核；不会再次调用。");
                }
                if(scripted)
                {
                    var opening=s.Opening??throw new InvalidOperationException("缺少原生本源或祝福单。");
                    if(opening.Intent!=s.Id||opening.OperationSuffix!="."+s.Id||opening.Player!=role.Id||opening.Save!=row.Save||
                        opening.Mode!=row.Mode||!opening.HasSources(World.OpeningSource))throw new InvalidOperationException("原生祝福或阈值来源已换版，保留原单。");
                    var binding=activeGrantOpening;
                    if(binding==null||binding.Order.Signature!=opening.Signature||binding.Order.Intent!=opening.Intent||
                        !binding.Owns(World.ActiveScope,World.CurrentSave,role))
                    {
                        CloseGrantOpening();
                        var journal=s.OriginSite==null?null:OriginWriteJournal.Open(World.FinaleRoot,opening,s.OriginSite);
                        binding=activeGrantOpening=new ExpeditionOpening(World.ActiveScope,role,opening,journal);
                    }
                    try
                    {
                        var done=OpeningNativeRole.Apply(role,binding.Order,binding.Journal);
                        if(!done.IsSuccess&&done.Error.Code==CoreErrorCode.SourceUnavailable)return;
                        if(!done.IsSuccess)throw new InvalidOperationException(done.Error.Message);
                    }
                    finally
                    {
                        // TryAddBless inserts the physical blessing on the following frame.
                        if(ReferenceEquals(activeGrantOpening,binding)&&!OpeningNativeRole.AwaitingChild(OpeningNativeRole.Read(role,opening)))
                            CloseGrantOpening();
                    }
                }
                s.Actual=StampGrantStep(role,s.Id);g.Cursor++;Save();
            }
            if(!PersistProgress())return;
            string last=g.Cursor==0?row.OriginalRoles[role.Id]:g.Steps[g.Cursor-1].Actual;
            if(last!=ExpeditionGrant.Fingerprint(role,last))
                throw new InvalidOperationException("个人原物与原单最后一笔实值不同。");
            var end=new JObject{["operation"]=operation,["original"]=row.OriginalRoles[role.Id],["after"]=PhysicalDigest(role,marker),["missing"]=g.Missing,
                ["steps"]=new JArray(g.Steps.Select(s=>new JObject{["id"]=s.Id,["kind"]=s.Kind.ToString(),["definition"]=s.Definition,
                    ["instance"]=s.Instance,["after"]=s.Actual,["actual"]=new JArray(s.Native)}))};
            role.SpecialVarMap[marker]=end.ToString(Formatting.None);GameSaveManager.UpdateRoles(role);
            World.SubmitExpeditionProgress(row,"complete",g.Cursor,"",ExpeditionGrant.Fingerprint(role),role);
        }
        private void ApplyAsset(RoleTable role,ExpeditionAssetStep s,Action persist)
        {
            var all=ExpeditionGrant.PhysicalCards(role);
            DataConfig Item(string id)=>ExpeditionGrant.MainCards(role).Single(c=>c.InstanceID==id);
            void SameSource(DataType type){if(World.OpeningSource(type,s.Definition)!=s.Rule)throw new InvalidOperationException("已批准的真实来源发生变化。");}
            switch(s.Kind)
            {
                case ExpeditionEffect.LoseEquippedRelic:
                    var relic=role.relicList.Single(c=>c.InstanceID==s.Instance&&c.data["Id"]==s.Definition);role.relicList.Remove(relic);
                    if(role.relicList.Any(c=>c.InstanceID==s.Instance))throw new InvalidOperationException("原生装备未实际移除。");break;
                case ExpeditionEffect.MarkRandomCards:
                case ExpeditionEffect.RemoveCardTag:
                    var card=Item(s.Instance);bool add=s.Kind==ExpeditionEffect.MarkRandomCards;
                    if(add&&(card.data["Id"]!=s.Native[0]||ExpeditionGrant.Tags(card).Contains(s.Definition))||!add&&!ExpeditionGrant.Tags(card).Contains(s.Definition))
                        throw new InvalidOperationException("原卡标签和批准的目标不同。");
                    AddTag(card,s.Definition,add);
                    if(!add)card.Vars["Aura.Expedition.Purified."+s.Definition]=card.InstanceID;
                    break;
                case ExpeditionEffect.GiveCards:
                case ExpeditionEffect.GivePackCard:
                    SameSource(DataType.Card);
                    if(all.Any(c=>c.InstanceID==s.Instance))throw new InvalidOperationException("赠牌的物理实例已存在。");
                    string destination=ExpeditionApproval.CardDestination(s.Kind,role.cardList.Count,role.CardTopCount,
                        role.UnCardList.Count,role.MaxAlCardCount);
                    if(destination=="")throw new InvalidOperationException("主牌组和备用区均已满，原奖励保留。");
                    if(destination!=ExpeditionDeferredCard.Pending)InsertExpeditionCard(role,s.Definition,s.Instance,destination);
                    s.Native=new[]{destination};break;
                case ExpeditionEffect.ChooseRelic:
                    SameSource(DataType.Relic);
                    var granted=new OpeningAsset{Definition=s.Definition,Instance=s.Instance}.Create(DataType.Relic);
                    AccessTools.Method(typeof(Commands),"TryAddRelicToPlayer",new[]{typeof(DataConfig)}).Invoke(null,new object[]{granted});
                    if(!role.relicList.Concat(role.WithoutArmedRelicList).Any(c=>ReferenceEquals(c,granted)))throw new InvalidOperationException("原生遗物未到账。");
                    s.Native=new[]{role.relicList.Contains(granted)?"equipped":"reserve"};break;
                case ExpeditionEffect.EnchantCard:
                    SameSource(DataType.EnchTag);var target=Item(s.Instance);
                    if(role.enchasedDict.ContainsKey(target.InstanceID))throw new InvalidOperationException("原卡已有附魔。");
                    var enchant=new OpeningAsset{Definition=s.Definition,Instance=new Guid(s.Id.Substring(0,32)).ToString()}.Create(DataType.EnchTag);
                    NativeEnchantmentBindings.Attach(role,target.InstanceID,enchant);s.Native=new[]{target.data["Id"],enchant.InstanceID};break;
                case ExpeditionEffect.GiveGold:
                    int before=role.Money,multiplier=role.MoneyMultiplier;
                    string money=ExpeditionApproval.MoneyMark(s.Id);
                    WalletGoldCapture.Add(role,s.Amount,primary=>
                    {
                        if(primary!=ExpeditionApproval.ExpectedMoney(before,multiplier,s.Amount))throw new InvalidOperationException("原生金币 setter 的首次通知不符合原单。");
                        s.Native=new[]{before.ToString(),multiplier.ToString(),primary.ToString(),""};
                        // Persist the primary result before other Money listeners can issue nested changes.
                        persist();role.SpecialVarMap[money]=new JArray(s.Native).ToString(Formatting.None);
                    });
                    s.Native[3]=((int)role.Money).ToString();
                    role.SpecialVarMap[money]=new JArray(s.Native).ToString(Formatting.None);break;
                case ExpeditionEffect.RaiseMaxHealth:
                    int old=role.MaxSan;role.MaxSan=checked(old+s.Amount);role.isDead=false;
                    if(role.MaxSan!=old+s.Amount)throw new InvalidOperationException("原生生命上限未到达原单值。");
                    s.Native=new[]{old.ToString(),role.MaxSan.ToString(),role.San.ToString()};break;
                default:throw new InvalidOperationException("未知的个人原生步骤。");
            }
        }
    }
}
