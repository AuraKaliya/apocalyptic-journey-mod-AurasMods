# Core 公共接口

Terrias、AuraTools 与第三方 MOD 共用一套 SDK。按当前接口和文件结构开发。公开契约或数据格式断代时，明确拒绝不受支持的输入，保留现行事务恢复、在途操作和动态引用失效处理。

## C# 调用入口与类型

新增契约遵循[内容注册与数据归属](../总体架构/项目结构与运行架构.md#内容注册与数据归属)。明确声明者和消费者、身份与作用域、用途、依赖、读写权、修订、撤回及失败结果。通过会话和已登记句柄校验所有权。内容提供者、个人作者和房间来源分开表达。不得要求工具拼装路径、猜测提供者或伪造本人发布记录才能发现内容。

### 业务能力库（0.1.147 起）

需要此服务的模块在清单声明 `Framework.BusinessCapabilities`，从会话获取 `Aura.Core.Api.Capabilities.IBusinessCapabilities`。旧服务和 Hook 保持原签名。服务键表示目录存在，`List()` 只列当前调用者可绑定的声明。具体业务仍在调用时复核范围、玩家、操作与写权。分类和候选见[业务能力库](../Core/架构/业务能力库.md)。

```csharp
// 在模块初始化时解析，保存成功绑定的委托。调用时传入本场作用域及所属玩家。
var service = session.GetService<IBusinessCapabilities>();
if (!service.IsSuccess) return Result<Unit>.Failure(service.Error);
var deck = service.Value.Bind(GameCapabilities.Cards.GetBattleDeck);
if (!deck.IsSuccess) return Result<Unit>.Failure(deck.Error);
var snapshot = deck.Value(new CardZoneInput(battle, owner));
if (!snapshot.IsSuccess) return Result<Unit>.Failure(snapshot.Error);
if (!snapshot.Value.BattleDeckComplete)
    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "本场牌籍不完整。");
// 使用 snapshot.Value.Cards，按 InstanceId 选原件，保留 Revision。
```

| 入口 | 调用与结果 |
|---|---|
| Cards | GetZones 返回同版快照。GetBattleDeck、GetHand、GetDrawPile、GetDiscardPile 各自投影一项，保留范围、修订和牌籍完整度。需要一次一致读取多个区时只调用一次 GetZones。各次独立调用可能跨修订 |
| Combat | ListDamageTypes 排除治疗。DealDamage 接受单目标单段请求及原意图，通过 Submit 返回行动回执。Complete 为假时按原 Operation 查询 GetActionReceipt。StageDamage 仅向已有操作暂存并返回 StepId，提交者仍负责原操作。用 GetSettlement 读取单段结果及证据 |
| Shop | GetQuote 和 GetRefreshQuote 读取本人报价。Trade、RefreshShelf 提交并返回原单。StageTrade、StageRefreshShelf 只暂存。GetTradeReceipt、ConfirmTrade、CancelTrade 跟随原单状态。GetPendingChoices、ResumeChoice 限本人当前冒险的随机商品货单，含待核对阶段 |

调用成功表示获得该接口承诺的结果。仍须检查交易阶段、行动完整度和实际结算。遇到 NeedsReconciliation，先按原操作对账。禁止以新意图盲目重试。界面退出只结束本次展示，不能据此推断资产已返还。

**自有能力。** 每个独立功能保留一次 CreateFeature 返回的目录。默认 Feature 仅该目录可见，Provider 允许同提供者，Public 允许其他提供者按相同签名绑定。跨 MOD 使用双方可引用的契约类型。主版本单独传入，默认 1。缺失或不可见返回 CapabilityUnavailable，类型错误返回 InvalidInput。核心机制按调用方会话绑定，不能代用提供者的写权。

RegisterRead 登记同步只读的 Query、Selector、Condition 或 Expression。条件返回 bool 或 bool?，空值为未知。Project 声明一个强类型只读来源和结果投影，可串联。先登记来源。绑定检查依赖可见范围、签名和副作用。单条计划最多 64 层。自定义回调只能同步处理获准数据，禁止从回调调用捕获的其他能力委托，改用显式投影。业务模块仍负责自己读取的私有数据与公开字段。普通 C# 回调属于受信任代码。

同作用域、身份、主版本、签名、描述字段、来源与委托相等时重复提交返回原登记。修改传入 replace 原凭据，撤销使用 Unregister。不能借更新换所有者或签名。声明或依赖更换后旧委托返回 StaleRevision，重新绑定即可。模块关闭释放声明，旧会话返回 ScopeClosed。已提交和等待中的交易、战斗步骤由原机制继续按原回执处置。

本版不自动把目录授权传给工坊、联机指令、试算或回放。状态、触发点、限定变换、具名续步和持久写入继续通过各自 SDK 使用。复杂动作组合暂沿现有处理器及事务机制接入。

契约源码在 `src/Core/Public/`，产物为 `Aura.Core.Api.dll`。调用者引用契约，Core 将已核实提供者、模块、加载代次绑定到会话。逻辑接口 `RegisterProvider(manifest)` 由装载器代表本轮实际成功的包调用，第三方在清单登记模块类型，和两个产品一样从 `Activate` 取得会话。业务方法从会话取得服务，调用中省去可由调用者随意填写的提供者 ID。[程序集与装载](../总体架构/项目结构与运行架构.md#程序集与装载)

开发模块可从[作用域与操作](#模块作用域与操作)、[业务 Hook](#声明数据变更与后续步骤)和[公共服务索引](#公共服务索引)定位接口。具体签名按[工坊与资源同步](#工坊与资源同步)、[冒险与战斗](#冒险战斗和机制状态)、[奖励、商店与预设](#战后奖励商店与预设)展开。

### 业务窗口、规则与实牌贡献（0.1.149 起）

完整顺序见[原生接入与规则调度](../Core/架构/原生接入与规则调度.md)。模块按实际使用声明以下服务，现有 Hook 和具名续步可继续使用。

| 服务键 | 会话接口 | 用途 |
|---|---|---|
| Framework.Rules | [IRuleApi](../../src/Core/Public/Registration/RuleContracts.cs) | Windows 列出业务时点、可等待范围、证据和裁决。Register、Update、Unregister 按原句柄和修订管理规则 |
| Combat.CardRules | [ICardRuleApi](../../src/Core/Public/Combat/Cards/CardRules.cs) | 注册版本化卡牌声明或将单选请求绑定到规则 |
| Combat.CardInstances | [ICardInstanceApi](../../src/Core/Public/Combat/Cards/CardInstances.cs) | 查询实牌身份、复制来源及贡献，暂存本方变更 |

**注册。** BusinessRule 绑定 AppendPoint。Match 读取事实，CheckLive 复核当前条件，Execute 只在给定 Staging 内暂存。After 使用同一事实窗口的步骤身份。归一化参数、策略、依赖和语义版本参与等价判断。闭包捕获的业务值必须写入 parameters，行为改变须更新语义版本。旧注册与普通具名步骤共用提供者身份空间。

已取得 rules、cards 和 battle 的模块可直接注册以下规则。

```csharp
var entry = new EntryCostRule("StarDiscount", "Star", add: -1, limit: 3);
var registration = rules.Register(entry.Bind(battle, cards));
```

同一声明也可以交给 Combat.CardRules 的 Register(battle, json)。当前版本支持下列模板。注册时解析，未知字段、重复字段、类型不符和不支持的版本均拒绝。Limit 缺省为 0，表示无限。BeforeLayout 缺省为 false，选择建牌返回后的窗口。

```json
{"Version":1,"Template":"Cards.EntryCost","Id":"StarDiscount","Tag":"Star","Add":-1,"Limit":3,"BeforeLayout":false}
```

**读取与恢复。** Observe(scope, changed) 订阅本模块在该范围的变化，Read(scope, parent) 补读当前历史。回调为只读，退出时释放订阅。RuleStatus 区分提交回执、进度、原因、当前池已用及预留次数。独立分支可能在原调用返回后完成。等待状态的 Ticket 只用于匹配本模块请求。手动等待由后续业务入口调用 Resume，范围、时机或身份不符及重复答复均拒绝。

RegisterChoice(rule, request, eligible) 要求 WaitBefore 为 Choice，最少和最多均为一张。Core 打开选择队列并负责恢复，Execute 的 DecisionValue 是已确认的本场实例 ID。调用方要按业务条件复核目标。手动 Resume 无法越过该请求。

| OnConfirmation 证据 | 受管入手或复制到手 | 受管出牌 |
|---|---|---|
| Submitted、Committed | 当前事务接口在返回提交回执时确认 | 同左 |
| Applied | 批次全部实际入手或替换成功 | 支付确认 |
| Resolved | 全部行已确定结果，含明确未入手 | 出牌操作已返回 |
| Settled | 不支持 | 登记的直属效果全部确认返回 |

后三种原生证据要求子操作内恰有一个能提供对应证据的暂存动作，缺失或歧义在写入前拒绝。Choice、Moment 用于显式等待。等待不能追改原生输入。CardPlayReceipt.Status 说明受理或延迟方式，Settlement 独立说明完成情况。

**实牌。** BattleCardRef 同时包含战斗、所有者和原件 ID。GetIdentity 只在有证据时给出冒险来源或受管复制关系，来源不能授权写入。ListContributions 按稳定身份返回。SetContribution 首次创建可省略修订，等价重复沿用原项。更新及 RemoveContribution 需要本方当前修订。AddTag 与 SuppressTag 同名时抑制优先。DescriptionLine 接收已本地化的一行文字。期限限回合或战斗，模块退出撤回本方贡献。

战斗实牌先读取原生词条，再合入职业、模式和实牌贡献，最后处理抑制。`CardItem.Tags`、手牌及抽弃牌堆的牌面与说明、Core 牌区快照及可唯一定位实牌的 `ScriptExecutor.TagCheck` 共用有效词条。重绘使用临时显示数据，不重跑初始化脚本。仅按数据对象查找却无法区分实牌时保留原生结果。直接读取共享 `CardTags` 表的脚本和排序仍按原值。

一次性词条按实牌和授予来源记录。出牌取值时固定本次可见的来源，确认结算后只消耗这些来源。随后获得的同名词条、固有词条和其他实牌不受影响。复制牌保留取样时的有效词条，单独记录和消耗一次性部分。永久附魔继续使用已有商店等业务入口。普通实牌贡献不会运行附魔装卸脚本。GameCapabilities.Cards 同步提供 GetIdentity、ListContributions、SetContribution、RemoveContribution 和四个新增时点 HandRegistered、HandEntryResolved、PaymentConfirmed、PlaySettled。

### 卡牌与牌区的类型化入口（0.1.148 起）

从同一服务绑定 `GameCapabilities.Cards`。按[原生业务覆盖矩阵](../Core/架构/原生业务覆盖矩阵.md)选择入口。具体签名见[卡牌键](../../src/Core/Public/Capabilities/CardCapabilities.cs)、[输入与回执](../../src/Core/Public/Capabilities/CardInputs.cs)、[选牌组合](../../src/Core/Public/Capabilities/CardSelectionCommands.cs)和[只读观察](../../src/Core/Public/Capabilities/CardSignals.cs)。旧 `ICombatCardApi` 的声明维持兼容。编译目录显示声明，每次调用仍需检查会话、实际主体、权限和结果。

| 需求 | 调用和边界 |
|---|---|
| 本人冒险持牌 | GetAdventureDeck 分开返回 Equipped、Reserve 和附魔关联。IdentitiesComplete 为假时不能按实例号推断唯一。 |
| 本场原件 | GetZones 读取同一修订。GetCard、GetZone、GetDefinitionRef、HasTag 基于当前可见快照。IsInBattleDeck 可返回未知。只按原件身份继续操作，隐藏牌序不由枚举顺序推断。 |
| 容量与移动 | ChangeHandCapacity 使用当前修订和增量，回读宿主实际值，按 GetCapacityReceipt 追溯。Discard 限手牌，Burn 还支持抽弃堆指定原件。Shuffle 按原生普通洗牌处理。GetMovementReceipt 返回当次观测，不承诺动画完成。 |
| 入手与替换 | PreviewHandEntry 无写入。Draw、Acquire、CreateInHand 分别按数量、指定原件、定义提交。RequestHandEntry 在父操作暂存。GetHandEntryReceipt 逐行区分等待、排队和实际结果。ResolveHandReplacement 由原模块在新操作暂存，传原操作和零基行号，空替换目标表示取消。旧入口只处理单行。 |
| 选牌 | Interaction.ChooseCards 只选择。SelectAndAcquire 限抽、弃、先制区单选，明确取原件或复制。GetSelectionReceipt 按原模块、战斗与意图读取。Submitted 后用 Submission.Operation 查入手或变换回执。 |
| 费用与出牌 | GetBaseCost 读有效定义 Expend。GetCostQuote 与 ListLegalPlays 读当时门槛、实扣报价及目标。Play 要用同意图报价。GetPlayReceipt、GetCostConsumption、ListPublishedPlays 分别用于本次操作、受管修正和公开结果。 |
| 复制与变换 | Copy、Transform 独立提交。StageCopy、StageTransform、StagePlay 归父操作提交。复制的最终位置继续查 GetMutationReceipt。 |
| 扩展 | AdjustHandEntry、AdjustPlay 只在输入窗口返回变换。EnteredHand、Played、EffectStarted、EffectResolved 沿既有追加窗口注册。三类脚本进入、CostPaid、PlayAccepted、ZoneChanged 为只读观察，释放返回的订阅即可停止。牌区差异只覆盖检查点，不保证每次往返都可见。 |

独立写入携带稳定意图。相同意图重发同一请求，先读原回执。更换输入应使用新的意图。对 `CardSubmission<T>` 分别检查外层 Result、Receipt.Status 和 Outcome。请求已受理仍可能等待，事后跟踪使用原 Operation。若结果待核对，保留现有身份核查实际状态，避免再次触发原生副作用。以下片段展示如何提交并保留查询身份。

```csharp
var draw = service.Value.Bind(GameCapabilities.Cards.Draw);
var read = service.Value.Bind(GameCapabilities.Cards.GetHandEntryReceipt);
if (!draw.IsSuccess || !read.IsSuccess) return;
var plan = new HandPlan(snapshot.Value.Revision,
    new HandEntryRequest(HandEntryKind.Draw, count: 2), new OverflowPolicy());
var submitted = draw.Value(new CardCommand<HandPlan>(battle, owner, intent, plan));
if (!submitted.IsSuccess) return;
var receipt = submitted.Value.Receipt;
if (receipt.Status != OperationStatus.Committed) return;
var lookup = new CardReceiptInput(battle, owner, receipt.Operation);
var current = read.Value(lookup);
// 按行处理结果。等待或排队时保存 lookup，在后续状态变化后重新查询。
```

### 模块、作用域与操作

```csharp
public interface ICoreModule
{
    Result<Unit> Activate(ICoreSession session);
    void Deactivate(ModuleStopReason reason);
}

public interface ICoreSession
{
    ProviderId Provider { get; }
    ModuleId Module { get; }
    Result<TService> GetService<TService>() where TService : class;
    Result<ScopeRef> GetScope(ScopeKind kind, ScopeRef? parent, OwnerRef owner);
}

public interface IStagingContext
{
    OperationId Operation { get; }
    ScopeRef Scope { get; }
}

public interface IWriteTransaction : IStagingContext { }

public interface IOperationApi
{
    Result<LocalActionRegistration> RegisterLocalAction<T>(
        LocalActionSpec spec, Func<IStagingContext, ActionRequest<T>, Result<Unit>> stage);
    Result<Unit> UnregisterLocalAction(LocalActionRegistration registration);
    Result<OperationId> SubmitAction<TPayload>(ActionRequest<TPayload> request);
    Result<Receipt> GetOperationResult(OperationId operation);
    Result<OperationStart> BeginOperation(OperationRequest request);
    Result<Receipt> Commit(IWriteTransaction transaction);
    Result<Receipt> Cancel(IWriteTransaction transaction, CancelReason reason);
}
```

### SDK 0.1.1 的可调用服务

模块在清单的 `requiredCapabilities` 或 `optionalCapabilities` 声明依赖，在 `Activate` 获取对应的服务。一次加载代次共用一套运行时，句柄携带签发模块和实际生命周期。回调在宿主线程执行。第三方业务程序集的引用为 `Aura.Core.Api.dll` 和基础类库。[完整参考提供者及构包脚本](../../src/tests/Fixtures/Providers/)

| 能力 | SDK 服务 | 可观察的结果 |
| --- | --- | --- |
| `Hosting.ModuleLifecycle` | `IModuleLifecycle` | 提供运行身份、加载代次及模块有效状态。 |
| `Framework.BusinessCapabilities` | `IBusinessCapabilities` | 按调用模块和功能范围列举、绑定、登记、投影、更新及撤销业务能力。 |
| `Hosting.Scopes` | `IScopeLifecycle` | `HasLocalPlayer` 指示实际本机身份是否就绪。`Observe` 先交付父在前的基线，随后实时报告打开与关闭。运行、房间、冒险、战斗、交互及系统文件各有具体身份。按条件匹配到多个交互时，`GetScope` 返回 `Conflict` 和候选 ID。`Find` 返回可选实例，提交时携带选定的 `ScopeRef`。 |
| `Registration.BusinessHooks` | `IRegistrationApi` | 用 `CoreLifecyclePoints.BeforeBattleOpen` 给战斗描述添加标签。`AfterOpen`、`AfterClose` 提供已成立的事实。机制所有者可用 `RegisterContributionPoint` 发布自己的列表、数值或独占节点，由各提供者登记贡献。所有者按同一来源和作用域调用 `ResolveList / ResolveNumeric / ResolveExclusive`。 |
| `Operations.Transactions` | `IOperationApi` | 本地具名动作声明负载类型和版本、作用域、可选目标及处理器。调用方通过返回的 `Kind` 提交并按操作 ID 查询。预期修订使用 `OperationTargets.Table / File / RandomPool` 生成稳定键。提交前重核参与对象，未知目标或陈旧修订以具体错误退回。网络行为指令接入主机解析和连接身份核实。 |
| `State.Tables` | `IStateApi` | `DefineTable` 声明字段可见性、写权限和主机／个人权威。`WriteTable` 按行身份暂存修改。`ReadTable` 指定同一操作句柄时可读取自己的草稿。`Observe` 在提交后按投影返回变化的行，续订错过修订时得到 `Rebased` 和完整基线。 |
| `State.SystemFiles` | `ISystemFileApi` | 按提供者、文件种类、文档和所有者识别文件。登记 schema 和字段默认值后，可打开、读快照、编辑草稿及暂存保存。多个读写句柄共享同一文件作用域，同时只发放一份写权。带新正文的 `SaveSystemFile(staging,file,expected,json)` 允许具名续步在自己的事务中写入，取消时保留进入操作前的草稿。 |
| `State.SystemFileManagement` | `ISystemFileManagementApi` | 本人预设库按文件种类列出可读项及不可读原因。`InspectSystemFile` 在相同读取权限下只核对指定原件，返回当前身份、修订、可读状态与摘要。另存、改名和删除提交列表中的修订与原件摘要，Core 在写锁内复核。已有目标返回冲突；中断的改名只有在原改名意图、源和目标均可证实时才继续。新封装带写入标识，同名同内容重建后的旧确认会过期。[文件管理契约](../../src/Core/Public/Files/SystemFileManagementContracts.cs) |
| `Operations.Random` | `IRandomApi` | `OpenStream` 定位作用域中的提供者随机流。`SetPool` 登记带权候选。`Preview` 不推进游标。`Draw` 为事务预约一次正式抽取，提交后可用 `GetReceipt` 查所选身份、前后游标、次数和失败原因。 |

同一随机流有未结束的抽取时，改池和另一笔抽取返回 `Conflict`。完成或取消之后可重试。正式受理的有限次抽取遇到空池、数量不合法或池修订过期，提交后消耗一次，游标停在原处。同一意图重发依原操作查回执。纯预览、权限拒绝和主动取消均保持次数。公共随机流只服务主动接入的机制。各玩法何时使用原生抽样点由对应业务阶段核实。

系统文件事务先记录意图、对象、旧／新摘要与修订，再逐份原子替换。进程中断后，Core 等待原玩家和必要的主机权限，以文件实值为准补齐缺项。值同时偏离预期旧值与新值时，报告 `NeedsReconciliation` 并保留证据。内存表和持久文件采用不同的恢复边界，混合暂存会返回 `UnsupportedBoundary`。[持久文件、实际所有者与恢复规则](持久事务与恢复.md) · [文件契约源码](../../src/Core/Public/Files/SystemFileContracts.cs) · [事务契约源码](../../src/Core/Public/Operations/OperationContracts.cs)

| 类型 | 必要字段与调用语义 |
| --- | --- |
| `ScopeRef`、`OwnerRef` | 前者是值类型，携带作用域种类、实例 ID、代次，由 Core 核实父子关系。请求运行根时父项可空。后者标识玩家、队伍或系统。数据归属、读者范围及权威写入端分别判定。 |
| `ActionRequest<TPayload>` | 含 `IntentId`、作用域、动作种类、发起玩家、目标、预期修订及该动作规定的负载类型。动作引用提供者限定的注册身份及负载版本。服务将首次意图关联到稳定操作 ID，主机从实际连接核实发起者，按登记的动作种类和 schema 解码并逐笔受理。相同玩家、作用域与意图重发取同一操作，改换负载报告冲突。 |
| `OperationRequest`、`OperationStart` | 权威执行方开始本地写入时携带同一组身份及预期修订。首次返回 `New(transaction)`，重入返回 `Existing(operationId)`，调用者据此查询原回执。单机或个人写入由本机有权的机制执行，客机发起的共享写入经 `SubmitAction` 交主机。 |
| `IWriteTransaction`、`IStagingContext` | 执行该动作的协调者持有可提交句柄。业务步骤只得到单独的暂存对象并提交自己的子步骤。Core 核验句柄的颁发方、调用者、作用域、可写字段和有效期，用户自行构造对象或强转均不能取得写权。 |
| `Result<T>`、`Receipt` | `IsSuccess` 为真可读 `Value`，否则读 `Error` 的代码、字段路径、当前修订及关联对象。提交意图成功仅取得可查询的 `OperationId`。回执含操作、父操作、状态、影响对象、基准及实际修订、每步结果和失败原因。可区分已受理、执行中、已提交、拒绝、冲突、取消、待核对。终态重读不产生副作用。 |
| `Revision`、`DefinitionId`、`IndividualId`、`EntryId` | 修订按对象比较。卡定义、玩家的一张具体卡和本次可领条目各有自己的稳定身份。拥有两张同定义卡或相同遗物的两条奖励时也可单独指定。 |

模块先取得必需服务并登记声明，激活失败时 Core 撤回本轮暂存注册并报告受影响能力。可选服务暂缺时可继续激活其他功能。查询返回只读 DTO 和集合，修改通过新差量或行为请求。宿主读写与视图回调由 Core 调度到所需线程，文件与传输提供异步读取或作业。取消一次等待只结束该观察者的等待；停止作业用 `CancelJob`，已经写入的资产按原操作对账。

`GetScope(kind, parent, owner)` 在恰有一个匹配的有效实例时返回该实例，无匹配返回 `ScopeClosed`。同一玩家在同一奖励会话有两个选牌机会时，三个查询条件可能相同。此时返回 `Conflict`，附调用者可见的匹配身份，业务调用沿用条目、快照或 Hook 交付的具体 `ScopeRef`。界面重建后也按该业务身份重新绑定。

第三方模块可显式调用 `RegisterNetworkAction`，登记提供者限定的动作 ID、负载类型与版本、有效作用域、允许的发起者、具名主机处理器及其回执契约。主机按实际连接核实玩家、校验权限、目标与修订，再执行处理器。未登记动作、版本不兼容、校验失败均返回可识别的失败且不写入。登记、更新及注销沿用本模块的注册所有权，重发沿用原操作回执。

动作的执行处理器成功时返回 UTF-8 最多 8192 字节的单个 JSON 值。主机校验并规范化该值，再提交暂存步骤。返回操作号、原玩家号或摘要等文本时，按 JSON 字符串编码一次。操作号 `00123` 的 `ResultJson` 为 `"00123"`，可读回全部五个字符。无效 JSON 会拒绝整笔提交。

例如模式声明队伍共选时，客机界面提交 `ActionRequest<RewardClaim>`。动作目录把领取动作绑定到 `RewardClaim` 的 schema 和奖励处理器，主机重验归属后把暂存上下文交给 `IRewardApi.ClaimReward`。原生领取按钮先到达时也进入同一会话，按条目和已领状态复核。查询端得到的 `OperationId` 可以早于主机回执，界面在等待期间显示“处理中”。个人皮肤和草稿由本机对应处理器直接执行。[战后领取调用](#两条端到端调用)

### SDK 0.1.2 的内容、设置与界面服务

模块从 `ICoreSession.GetService<T>()` 取服务。清单可在 `requiredCapabilities` 或 `optionalCapabilities` 声明下列能力。模块重载后重新取得服务与注册句柄。

| 能力与接口 | 注册、读取与提交 | 业务边界与可观察结果 |
| --- | --- | --- |
| `Content.Catalog` · `IContentApi` | `RegisterContent` 绑定已有发布包 CSV 行或声明新定义，`ResolveNative` 与 `ResolveContent` 在活动作用域返回带来源及修订的快照。`GetCardTable`、`ListContributions`、`Observe` 支持按所有者与语言浏览。 | 卡牌原生身份沿用游戏包目录前缀。`SetCardTable` 和 `UpdateCardOverride` 按字段应用，实际后写者生效。撤回后重算底层声明。已打开的图鉴、详情、商店保留实例与价格，重绘不会消费随机流。 |
| `Content.Resources` · `IResourceApi` | `RegisterResource` 声明类型、包内相对路径、版本、SHA-256、同步策略和固定版本依赖。`ResolveResource` 可按活动身份或精确版本查询，`ReadPublished` 读取经过校验的历史原件。 | 包内相对路径须与该包的发布清单相符。相同身份和版本出现另一份摘要时拒绝。同一身份换版本可回读旧原件。`GetPublishedManifest` 分列“同步主机”和“同步所有”，由房间握手完成交换。 |
| `Settings.Personal` · `ISettingsApi` | 注册设置及字段约束，以实际场景查询声明、玩家覆盖、生效值与来源。`SetPlayerOverride`、`ClearPlayerOverride` 和 `ApplyPreset` 通过操作事务提交。 | 玩家选择的资源消失时保留引用，依次尝试提供者默认和宿主兜底。恢复来源后沿用玩家选择。个人与主机共享的预设分组单独预览、确认并回读实际回执。作用域变化废弃过期预览。宿主图片与音频可由 `GameMedia.Sprite` 或 `GameMedia.Audio` 引用。 |
| `GUI.Components` · [IGuiApi](#gui-组件与入口) | 注册原生区域入口、组合页、跨 MOD 展示组件及资源槽。 | Core 按会话管理句柄，校验发布者、版本、可见性及操作时的真实作用域。 |
| `Presentation.Views` · `IViewApi` | `RegisterView` 指定菜单、设置、图鉴、战斗 HUD 或覆盖层，声明挂点路径、锚点、像素偏移、主题和控件树。`Refresh` 使原回调代次失效。`UpdateView` 与 `Unregister` 校验句柄。 | 第三方可自定 HUD 位置、组合与替换关系。竞争时按优先级选用有可用挂点的控件。最高优先级同分时保留上一次有效结果并记录提供者；撤销替换后恢复原控件。输入控件会回传自身稳定键及文本值。 |
| `Presentation.Choices` · `IChoiceApi` | `Request` 传入父作用域、选项、目标失效后是否能重选以及是否允许取消／查阅。`RegisterInspector` 给活动请求增加查阅按钮，`OpenReadOnly` 返回关闭时释放的句柄。 | 同一时刻至多有一个可提交请求。查阅时暂停原请求，释放后回到仍有效的请求。手柄确认绑定当前请求，下一项须松开再按。请求父域关闭后原回执失效。 |

`AtlasA` 和 `AtlasB` 是使用公开 SDK 的可编译参考案例。正式包不附带这两个测试 MOD。[内容与资源源码](../../src/Core/Public/Content) · [设置契约](../../src/Core/Public/Settings) · [界面契约](../../src/Core/Public/Presentation) · [两个参考 MOD](../../src/tests/Fixtures/Atlas)

### SDK 0.1.3 的房间与联机服务

| 能力 | 可调用操作 | 运行规则 |
| --- | --- | --- |
| `Networking.Actions` · `INetworkActionApi` | `RegisterNetworkAction<T>` 显式声明动作、负载版、作用域、允许的发起者、校验及执行业务。客户端以 `SubmitNetworkAction<T>` 发送，在 `GetNetworkResult` 查询回执。房间仍有效且原模块持有票据时，重连后可用 `RefreshNetworkResult` 向主机只读取回已受理的结果。 | 主机用已认证的 Mirror 连接确认玩家。写入交给主机事务；回执含受理顺序、操作 ID、玩家、结果或拒绝原因。同意图同负载返回原回执，改负载返回冲突。房间与作用域代次不同的命令失效。 |
| `Networking.Consistency` · `IRoomConsistencyApi` | 在 Lobby 作用域读 `GetSessionConfiguration` 和 `CompareSessionConfiguration`。资源作业用 `RequestResourceSync`、`GetJob`、`RetryJob`。包作业接受明确选项及同意，经 `RequestPackageSync`、`GetPackageJob` 和 `RetryPackageJob` 返回每包实况。 | 包比对区分磁盘清单、待重启时已知的运行目标和证据缺项。资源按房主或全员目标组装并验证摘要。入房时按稳定身份取得已核实的房间版本；离开后个人偏好和本机发布选择继续生效。DLL 来自可核实的发布来源，房间里的受管资源传输只交换登记的发布资源。 |
| `Settings.Personal` · `ISettingsApi.RequestSharedPreset` | 用已预览的预设、共享组和稳定意图 ID 向主机申请。个人组使用原有本地事务，客户端按 `NetworkTicket` 查询共享申请。 | 主机复查字段可见性、声明版本、权限与实际修订。任一共享项过期则拒绝该组并回传当前修订。重新预览后可只申请共享组，个人组保持原回执与修订。 |

在实际游戏中，从整备房间的【MOD 一致性检查】读取差异、勾选需安装的发布包并明确确认。房间成员的原生准备、退出和开局由游戏决定。工坊安装维持本机原生启停状态，校验磁盘文件后，分别显示已安装、仍需本机启用或须重启生效。[契约源码](../../src/Core/Public/Networking) · [单机与房间设计](联机配置与共享数据.md)

### SDK 0.1.4 的战后奖励、商店和本机库存

| 模块清单能力与服务 | 常用操作和实际写入 |
| --- | --- |
| `Rewards.Battle` · `IRewardApi` | 通过 `GetBattleRewardEntries(new RewardQuery(adventure))` 取得来源、接收玩家与真实奖励行。注册的卡池可设候选权重和刷新次数。提供者在 `EditEntries` 修改尚待领取的条目，在 `EntriesReady` 追加自己的步骤。领取、刷新或放弃传原条目 ID、修订与所属交互事务。只有已展示的卡位和定义均相符时才能交付所选实例。 |
| `Adventure.Shop` · `IShopApi` | `GetShops → GetShopEntries → GetQuote` 返回原货单、条目和玩家看到的价格。购买与刷货须提交原报价和意图 ID。回执分列所见价格、实付、余额及发放的实例。附魔在选定目标后扣款，已付款的随机商品可从 `GetPendingChoices` 找回，用原操作 ID 调用 `ResumeChoice` 恢复选择。 |
| `Adventure.Inventory` · `IInventoryApi` | `GetInventory(adventure, localPlayer)` 返回牌组、未装备卡、已装备及未装备遗物、两类保险箱物品和本机场景食物。快照含修订、钱包、保险箱余额、原生次数以及生命值。存取用打开的原生保险箱和具体物品 ID，取出的实际去向由游戏决定。`ConsumeFood` 按提供的实例顺序调用本机进食入口。每份食物都返回受益者所属回执、前后生命与生命上限。 |

取得冒险作用域时，先取 Runtime，再将它用作 `GetScope(ScopeKind.Adventure, runtime, OwnerRef.System)` 的父对象。各次领取和购物都应保留原报价或快照再提交。旧 UI 按钮、旧修订和来自另一玩家的操作分别返回原因。战后奖励、选牌、商店、保险箱、休整和地图均提供独立的 `ViewSurface` 挂载点。[奖励契约](../../src/Core/Public/Rewards/BattleRewardContracts.cs) · [商店契约](../../src/Core/Public/Shop/ShopContracts.cs) · [库存契约](../../src/Core/Public/Inventory/InventoryContracts.cs)

保险箱存入会调用游戏的 `DataConfig.ReSetVars`。回执的 `InstanceId` 指向来源实例，`DestinationInstanceId` 指向同一对象在原生重置后的标识。普通关窗保留暂存，原生地图推进或成功退出时执行 `SafeboxSave` 并保存，返回主菜单则走原生丢弃暂存的路径。可以使用意图 ID 直接提交，也可以先在冒险事务中暂存，再以相同操作 ID 调用 `GetReceipt` 查询各项结果。原生写入中断时，`Reconcile` 在原存档和玩家下核对实例去向，有歧义的动作保留待核对状态。读取不到写后实值时 `AfterObserved` 为假。[库存实现](../../src/Core/Inventory/InventoryService.cs) · [原生保险箱与进食接点](../../src/Core/Inventory/NativeInventoryHost.cs)

奖励写入后，可按原操作 ID 调用 `GetGrantReceipt`。`Observed` 表示当时实际观察到原生钱包或物品变动，`VerifiedAfterReopen` 表示重开存档后按原接收者和具体实例核实，`NeedsReconciliation` 表示仍缺少判定依据。`WalletNow` 和 `InstancesNow` 反映查询时的实值，可能已经受后续花费或移除影响。保留原操作凭据供对账，遇到待核状态时避免重复发放。[奖励写入凭据](../../src/Core/Rewards/RewardGrantJournal.cs)

### SDK 0.1.5 的战斗牌区、效果与试算

| 能力 | 从公开接口完成一次操作 |
| --- | --- |
| `Combat.Cards` · `ICombatCardApi` | 从冒险取得 `Battle` 作用域，以 `GetCardZones(battle, localPlayer)` 查询牌区、排队占位、容量及修订。`GetLegalCardActions` 返回每张真实手牌的可用性、允许目标、支付门槛和实际费用报价。保存 `BattleCardId` 以跨手牌、结算和弃牌定位该牌。`NativeInstanceId` 可用于原生数据对账。原位替换后，两张手牌可以共用同一份原生数据。 |
| `Combat.Effects` · `ICombatEffectsApi` | `GetCombatSnapshot` 返回现场单位和层数归属，`SubscribeEvents` 订阅实际结算。`Submit` 按意图提交有序效果，已有事务也可暂存 `DealDamage`、`Heal`、`AddBuff` 或 `RemoveBuff`。以 `GetSettlement(battle, operation, step)` 读回某一段，以 `GetActionReceipt` 查询整组。核对实际变化时分别使用护盾、生命、层数的写前和写后值。 |
| `Combat.Simulation` · `ISimulationApi` | 调用 `CaptureBattle(battle, localPlayer)` 捕获本机可见手牌与单位，牌堆公开数量。`CreateSimulation` 基于快照创建私有会话，`ListCandidates` 给出当前步可用的牌与目标。将候选和已知随机目标按顺序传给 `StepSimulation`。返回新快照、变化明细及实际使用的随机输入。遇到 `FirstGap` 时保留上一个完整状态，可用 `CompareStep` 和同一局的实况比对。退出用 `CloseSimulation` 释放。 |

**出牌与入手。** 预览使用 `GetCardCostQuote`，提交时用同一报价创建 `CardPlayRequest`，在战斗事务中调用 `PlayCard`。提交后按原操作查询 `GetPlay`，取得一次 `PlayId`、实际能量差与各次效果步骤。指定取牌或生成牌可先 `PreviewHandEntry`，再用 `RequestHandEntry` 暂存，并通过 `GetHandEntry` 逐项核实实际去向。满手可沿用原生、保留来源、拒绝、改道、指定换出、限期等待、本场移除或指定已注册的具名策略。[牌区与费用契约](../../src/Core/Public/Combat/Cards/CombatCardContracts.cs)

**费用与归属。** 修改费用时提交具名来源、目标列、选择器和时效。两列各自先合并加减，再将倍率相乘后向零取整一次，然后处理最高优先级固定值与上下限。同列冲突可从报价读取，取消或支付后按实际受理结果核销。对 Buff 逐笔比较请求和实加层数；一次伤害可以同时破盾和损血，同一张牌的复奏也可以对应多段实值。`DrawCounted` 对正式计次失败保留可查询回执。[战斗结算契约](../../src/Core/Public/Combat/Effects/CombatEffectsContracts.cs)

**副本与联机可见性。** 用 `GetCardMutation` 查变换后的原位身份，或查副本的新身份及实际去向。等待中的副本使用受理时的源定义。用 `GetCostConsumption` 查询本机玩家在这场战斗里的核销记录，按出牌 ID 核对本次费用来源。房间成员以 `GetPublishedPlays` 读取经主机确认的玩家、出牌 ID、定义、实际支付与已执行段数。手牌实例、私人报价和当前能量由所属玩家读取。[牌区与费用契约](../../src/Core/Public/Combat/Cards/CombatCardContracts.cs)

**试算的证据边界。** 模拟冻结已读牌脚本、资格、实扣与单位参数。支持的字面效果逐段推进，缺少触发器、宿主续步或已知随机选择时返回第一个缺口和原因。每个会话只接受自己当前步骤生成的候选。原战斗结束后，只要同一模块和本机玩家仍有效，冻结快照仍可用于逐步比对。差异包括实值、目标、可用性、手牌位置与 Buff 变化。[隔离试算契约](../../src/Core/Public/Simulation/SimulationContracts.cs)

### SDK 0.1.6 的模式、地图、事件与共享库存

| 能力 | 调用顺序与所有者 |
| --- | --- |
| `Adventure.Modes` · `IAdventureModeApi` | 提供者以 `RegisterMode` 登记稳定的模式身份及原生基础模式，以 `RegisterModeHandler` 登记具名处理器。模式可分别继承、修改或替换开局、地图、节点等环节。`GetModePlan` 读取本局实际使用的计划。通过 `GetStartOptions` 获取本人的角色、使魔、卡组和遗物选项，携带修订提交。房间客机用 `RequestStartChoice`，入局后用 `GetStartResult` 查房主收下的结果。已有角色按原生读档路径恢复。详见[模式与开局契约](../../src/Core/Public/Adventure/Modes/AdventureModes.cs)。 |
| `Adventure.Map` · `IMapApi` | `GetMap` 返回当前冒险的层数、节点、可达性及修订。房主在 `BeforeNodes` 的编辑令牌有效期间可用 `SetMapNodes` 修改候选。每位成员可用同一快照的节点 ID 与自己的意图调用 `AdvanceNode`。该操作先取得本人的准备回执，原生地图实际推进后 `GetAdvance` 才有已到层数。详见[地图契约](../../src/Core/Public/Adventure/Map/AdventureMapContracts.cs)。 |
| `Adventure.Events` · `IEventApi` | `GetEventOptions` 读取本人的当前页面。提供者在 `BeforeOptions` 期间通过 `SetEventOptions` 增删、重排选项，保留原生脚本索引，新增项使用提供者前缀。原生每页四项，第五项起翻页。显式清空时声明进入原生入口、跳指定事件或显示禁用原因。个人选择用 `Choose`，用 `GetChoiceReceipt` 查当时钱包及操作结果。队伍事件以 `SubmitTeamChoice` 向主机交票，调用者通过 `INetworkActionApi.GetNetworkResult` 查票据。达成队伍条件前可用新意图改票。房主提交一次共享分支，其他成员收到结果后经原生等待流程退出。详见[事件契约](../../src/Core/Public/Adventure/Events/AdventureEventContracts.cs)。 |
| `Adventure.SharedInventory` · `ISharedInventoryApi` | 提供者用 `RegisterStock` 登记可领实例，玩家通过 `GetInventories`、`GetBeneficiaries` 选择实例及领取对象。携带原快照、具体实例、受益者和意图调用 `Claim`。主机按受理顺序分配每一份，`GetResult` 读请求结果，`GetClaim` 读扣库存及受益者实收证据。AuraTools 的地图、休整页展示可用份数、接收者与分项回执。详见[共享库存契约](../../src/Core/Public/Adventure/SharedInventory/SharedInventoryContracts.cs)。 |

`EventChoiceState.Submitted` 表示本次分支已交给原生脚本。事件可以继续在同一页选择、打开商店、进入子事件或战斗。同页继续时，重新调用 `GetEventOptions` 获取当前修订和锁定状态，再用新意图调用 `Choose`。重试同一选择时沿用原始快照和原意图。开发者可通过原操作号追溯当时的选择及钱包值，并通过商店、库存和地图接口分别查询后续实值。读档后仅恢复离开入口时不会重复触发 `AfterChoice`。收齐两名成员的准备也需等游戏实际改变地图层数，才触发 `AfterAdvance`。[事件与节点流程](事件选项与节点推进.md)

### 声明、数据变更与后续步骤

```csharp
public interface IRegistrationApi
{
    Result<RegistrationHandle> RegisterHook<TSnapshot, TChange>(
        HookDeclaration declaration, TransformPoint<TSnapshot, TChange> point,
        Func<TransformContext<TSnapshot>, Result<TChange>> transform);
    Result<RegistrationHandle> RegisterHook<TFact>(
        HookDeclaration declaration, AppendPoint<TFact> point,
        Func<FactContext<TFact>, Result<StepPlan>> append);
    Result<RegistrationHandle> RegisterHandler<TArgs>(
        HandlerSpec<TArgs> declaration, Func<StepContext<TArgs>, Result<Unit>> execute);
    Result<RegistrationHandle> UpdateRegistration(
        RegistrationHandle handle, Revision expected, RegistrationDefinition replacement);
    Result<Unit> Unregister(RegistrationHandle handle, Revision expected);
}

public partial interface IStateApi
{
    Result<Subscription> Observe<TSnapshot>(
        StateQuery<TSnapshot> query, Cursor? after, Action<StateUpdate<TSnapshot>> listener);
}
```

注册身份由提供者、注册类别、本地 ID 及注册作用域确定。`HookDeclaration` 明确过滤条件、范围、顺序约束和具名处理方案的身份与语义版本。内容等价比较使用规范化字段。已登记身份改变语义时显式更新，返回新修订；更新回调实现和具名方案版本一同登记。已开始的动作沿用冻结的声明。声明之间的硬依赖在注册时检查，实际 `StepPlan` 在执行前再次拓扑排序，环返回涉及的步骤链。

Core 在写入入口按当前提供者、执行阶段及具体操作重新检查权限。即使 `Transform` 或生成 `StepPlan` 的回调持有模块激活时缓存的 `IOperationApi`，也不能另启事务、提交预存事务，或发起会另行写入的行为指令。上述重入返回 `NotAuthorized`，不产生第二个操作。已交回的编辑权在该次回调结束时失效。Core 之后执行获准的具名子步骤时，发放该子操作自己的暂存上下文。

| 上下文 | 调用者可读取和返回什么 | Core 何时处理 |
| --- | --- | --- |
| `TransformContext<TSnapshot>` | 当前基线快照、来源、修订和限时 `EditToken`。例如 `SetBattleRewardEntries` 校验编辑范围并生成规范化差量，处理器将其作为唯一的 `TChange` 返回。 | 在对应消费者读表前，或经核实可接管的已生成条目窗口内，一次合并和应用差量。生成差量时没有发奖、扣款或第二次隐式写入。 |
| `FactContext<TFact>`、`StepPlan` | 已提交事实、来源和父操作。只返回本提供者的具名步骤、参数及依赖，也可返回空计划。具体执行 `StepContext<TArgs>` 只开放本子操作的暂存对象。 | 父事实成立后，由 Core 为各步分配子操作身份并执行。失败记入子回执，重发核对既有结果。 |
| `StateUpdate<TSnapshot>`、`Subscription` | 首次收到基线和同一点的游标，后续收到前后修订及可见变更。游标失效时给出新基线。`Cursor` 为值类型，空值表示首次订阅。 | 只在目标状态提交后通知。订阅实现 `IDisposable`，关页或结束作用域撤订。界面重建按业务实例重新绑定。 |

### 公共服务索引

下列目录均相对 `src/Core/Public/`。每行给出接口所有者和典型调用，参数含义、宿主时机及完整逻辑操作见同一文档相应业务表。

| 契约目录及接口 | 主要操作 | 实现与写权 |
| --- | --- | --- |
| `Capabilities/IBusinessCapabilities` | List、Bind、CreateFeature、RegisterRead、Project、Unregister | 每次运行共享声明，按调用会话绑定，领域系统保留唯一写入路径。 |
| `Hosting/ICoreSession`、`Registration/IRegistrationApi`、`Operations/IOperationApi` | 获取作用域与服务、注册与更新 Hook、提交行为、查询回执。 | `ModuleHost`、`RegistrationRegistry`、`OperationCoordinator` 校验来源、注册所有权和运行代次。 |
| `State/IStateApi`、`State/ISystemFileApi` | `DefineTable / ReadTable / WriteTable / Observe`，创建、打开、保存系统文件。 | `TableStore` 管表和订阅，`SystemFileStore` 按文件种类与所有者写入。 |
| `Content/IContentApi`、`IResourceApi`、`IWorkshopApi` | `RegisterContent / GetCardTable / SetCardTable`，注册资源、解析版本，保存与发布作品。图鉴展示清单也归内容目录。 | `ContentCatalog`、`CardDefinitionStore`、`ResourceManager`、`WorkshopPublisher` 区分声明所有者、原生定义和作者。 |
| `Settings/ISettingsApi` | `RegisterSetting / GetEffectiveSetting / ClearPlayerOverride / PlanPresetImport / ApplyPreset`。 | `SettingsService` 与 `PresetImportPlanner` 返回各项写入方、约束和提交边界。 |
| `Multiplayer/ILobbyApi`、`IResourceSyncApi`、`Operations/IJobApi` | 查房间成员与原生准备，检查工坊、计划及执行发布包同步；计划及执行受管资源同步，查询或取消作业。 | `LobbyAdapter`、`PackageSyncService`、`ResourceSyncService` 分别掌握证据。长期任务按作业 ID 报告阶段、逐项结果与是否待重启。 |
| `Adventure/IModeApi`、`IMapApi`、`IEventApi` | 注册模式、确定开局，查地图和可达节点、编辑选项、提交推进。 | `ModeService` 在当前冒险选择原生或扩展环节，`MapAdapter` 和 `EventSession` 保留模式声明的个人／队伍决策方式。 |
| `Adventure/IRewardApi`、`IShopApi`、`IInventoryApi` | 查改待领奖励，领取和刷新选牌。商店查改货单、报价、交易和刷货。库存转移、保险箱与美餐分别沿原生入口。 | `RewardSession`、`ShopSession`、`InventoryService` 分别持会话，以实际接收者、库存、钱包、容器和退出账目核对。 |
| `Combat/ICombatApi`、`ICardPlayApi`、`ICompanionApi` | 选择合法动作，提交效果与 Buff；查牌区、改费、指定入手；登记伙伴、投影、临时控制、捕获。 | 战斗实值由 `SettlementCollector` 等接点采集。捕获成功由退场与收藏两个已证实的步骤共同决定，共享动作经主机。 |
| `Presentation/IViewApi`、`IPresentationApi` | 组件、布局、主题、挂载、绑定、预览与选择请求，播放、停止指定音画。 | `ViewHost` 对每位本机玩家管理可提交请求，`PlaybackService` 按受众和视图寿命调度表现。 |
| `Records/IRecordApi`、`IReplayApi`、`ISimulationApi`、`Diagnostics/IDiagnosticsApi` | 封存记录、汇总 DPT、按时间定位回放及导出视频、在隔离快照中逐步模拟，查询能力与诊断。 | 记录取已提交事实，回放和模拟只读允许的视角及规则；诊断返回证据覆盖、首个失败和关联操作。 |

公开类型仅依赖基础类库。包版本、Core 实现版本、API 契约版本、文件 schema 和业务对象修订分别比较。装载时核对 [API 代际](../../src/Core/Hosting/ApiGeneration.cs)、提供者声明范围与必需能力。重构发布前删除废弃接口，直接调用方一起编译。持久文件只接受当前格式。拒绝不支持的版本时保留原件。当前最低代际为 0.1.224。旧工具包和旧内容包都应升级到同一代际，避免重复发布或调用已移除的接口。

### 工坊与资源同步

[提供者案例](../../src/Core/Public/Workshop/WorkshopExamples.cs)通过 `WorkshopExamples.Describe` 创建声明，交给调用会话的 `IResourceApi.RegisterResource`。包路径为 `Resources/Workshop/<稳定 ID>.json`，正文身份、版本、摘要、用途和依赖须与声明一致。原件和清单由 Core 管理，房间按主机选定集合生效。

- 像素表情使用作品格式 4，显式声明 `copy`。通过 `ListAvailable`、`ReadRelease` 浏览。读回提供者案例时复核当前版本，收藏按本人保存精确引用。
- 卡牌模板使用格式 1，包含可复制授权、分类、顺序、组合用途、可选预览身份和版本化蓝图。`IWorkshopExamples.ListCardTemplates` 只返回当前本机可复制的模板。模板不会注册原生卡或进入卡池。
- 两类变更均通过 `ObserveAvailable` 通知。`CopyExample` 再验证本机的相同声明和复制权限，分配全新的个人草稿身份。由作者决定是否保存和发布。
- `IScenePresentationApi.RegisterScenePresets` 接受本提供者已登记的场景配置，Core 校验信号、布局与原生槽位。工具通过 `BindSceneEditor` 绑定输入与个人设置。`ILobbyStatusControl` 绑定工具会话自己的大厅开关，随会话撤销。

同一 `IWorkshopApi` 可以转为 [ICardCollection](../../src/Core/Public/Workshop/CardCollection.cs) 和 [IWorkshopExchangeApi](../../src/Core/Public/Workshop/WorkExchange.cs)。所有个人操作按提供者与当前本机作者隔离。作品文件选择绑定会话、作者切换代次和完整文件摘要。详见[作品库与交换](../AuraTools功能/自制卡作品交换.md)。

工具通过 `ICardMaterialPresetBinding.BindMaterialPreset` 绑定本人预设字段。提交参数时复核本次预览中的有效原件、声明与个人修订。宿主只在本机档案下核实旧版媒体与依赖的用途、版本、摘要、唯一目标和授权均一致后，才提交新的偏好并读回。材质预设另核对完整声明和参数范围。缺失或冲突时保留原值，房间快照、已发布作品与回放沿用当时的精确引用。

从 Core API 0.1.197 起，`WorkDiagnostic.Kind` 标记通用问题、未接入节点和状态来源变化。编辑器根据问题类型与路径提供操作，保留 `Message` 作为说明。状态引用在选择、对照和实际替换时核对有效来源。

| 操作 | 读取、提交与恢复 |
| --- | --- |
| 浏览和收藏 | `ListDrafts` 返回独立作品名、牌名、保存修订、创建和最后保存的 UTC 时间以及收藏标记。按保存修订调用 `SetFavorite`，收藏不修改正文。 |
| 文件预览与导入 | `ChooseCards` 允许多选，`InspectCard` 只读，`ImportCard` 重读原件后建立独立工作区。来源与编辑历史共同持久化，`SaveEditor` 才写入正式个人稿与索引。显式导入并保存的 `ImportWork` 按目标身份、文件和行号识别重试，像素表情沿用它。 |
| 设计稿与原件 | `ExportDraft` 保留蓝图和编辑注释，`ExportWithoutArt` 只移除图像。两者均检查作者授权。通过 `ExportOriginal` 或 `ExportImportedOriginal` 取回收到的原件，通过 `ExportRelease` 取回本人发布的确切字节。 |
| 片段 | `PreviewFragment` 检查格式和连线，`ImportFragment`、`RenameFragment`、`ExportFragment` 面向个人片段库。粘贴时为新增节点分配独立身份。 |
| 发布 | `PublishCard` 将公开说明、再创作权限和是否进入普通卡池随版本一并冻结。默认仅共享、仅供游戏使用。原件采用结构 4。保存修订、手稿复核、状态来源、素材分享资格、原件与依赖在提交前核实。 |
| 版本 | `Editions` 区分本机记录和当前有效版本。`SetPublishing` 按本人最新原件启停。停发撤出后续本机发布清单，不抹掉原件和实牌，已核实的房间继续按同步结果运行。`RestoreRelease` 仅恢复到同身份编辑区，`CopyRelease` 创建新身份并沿用再创作限制。 |

第九阶段提供 `Workshop.Works`。第三方模块从自己的会话取得 `IWorkshopApi`。草稿身份包含调用提供者、当前本机作者、作品种类和本地 ID。新建只取得修订 0 的草稿，`SaveDraft` 比较打开时的修订并返回已保存的新修订。接口在宿主线程返回结果。节点或连线未完成时仍可保存，发布会重新打开原修订并拒绝尚未保存的修改。[工坊 SDK](../../src/Core/Public/Workshop/WorkshopContracts.cs)

#### 卡面预览与再创作

在宿主线程从同一 `IWorkshopApi` 取得 [IWorkshopArtworkApi 和 IWorkshopImageFiles](../../src/Core/Public/Workshop/WorkshopImageContracts.cs)。浏览素材只显示预览。转换返回独立的单帧 `PixelArt`，调用方接受转换结果后再通过编辑历史替换卡面，取消时保留原稿。

| 来源 | 选择与转换 |
| --- | --- |
| 卡图目录 | `ListCardArt(locale)` 从当前卡表和已登记的再创作资源生成目录，共用原件合并关联名称。原生卡图须有本人可用的游戏原始卡行，按原图判断基础或 DLC 来源。MOD 由发布者明确授予 `CardRecreation` 用途和 `Creator` 可见范围。随作品分享还要在同一对象与有效版本上核实 `CardSharing` 用途和 `Creator` 可见范围。 |
| 试装与应用 | `PreviewCardArt(item, size)` 核对来源及版本，借用原件，生成 64 或 128 像素的独立样本并归还租约。`AcceptCardArt(preview)` 复核当前账号、会话、原件和资格。预览仅可接受一次。换档或素材更新后须重新选择。 |
| 本人选择的文件 | `ChooseReference` 读取本人选择的 PNG 或 JPEG。卡牌图片最多 8 MB，宽高分别不超过 4096 像素。`IWorkshopReferenceImage.ConvertArt(size, fit, zoomPercent, offsetX, offsetY)` 输出 64 或 128 像素方形预览。`Contain` 等比完整显示，`Cover` 等比填满并允许 100%–800% 缩放，`Stretch` 拉伸填满。偏移按目标画布像素计算，向右、向下为正，限制在相应布局的边界内。更换来源或结束编辑时调用 `Dispose`，换档或会话关闭时 Core 释放图像。表情参考图沿用 `Sample`。 |

卡图转换保留透明边距。两类来源均采用透明度加权双线性采样。8 位透明通道小于等于 76 时取透明色，其余映射到 `WorkshopPalette.Colors` 中 RGB 最接近的 31 种不透明色之一。返回的数据从左上角逐行排列，不包含原文件路径、图集或宿主纹理。

#### 卡面说明与个人制卡

从当前会话取得的 `IWorkshopApi` 可以转换为 [IWorkshopDescriptionApi](../../src/Core/Public/Workshop/WorkshopContracts.cs) 和 [IWorkshopCraftApi](../../src/Core/Public/Workshop/WorkshopCraft.cs)。两个操作都在宿主线程核对提供者和本机作者，只接受本人的卡牌草稿。

| 玩家的操作 | 调用与结果 |
| --- | --- |
| 预览效果说明 | `InspectCardText` 返回自动稿、效果标识与诊断。`DescribeCard` 按[编译后的规则](../../src/Core/Workshop/Graph/CustomCardDescription.cs)生成说明。`UseCustomDescription` 决定牌面是否读取 `CustomDescription`，`ReviewedEffects` 记录核对过的实际效果。切换模式保留未启用的手稿，成品只冻结生效文字。 |
| 编辑器确认 | `CraftEditor` 核对当前编辑修订、正文、蓝图效果以及预览时所见说明。重试以账号、作品和成品内容恢复原操作，换视口或重开窗口后仍按原回执核对。成功后再次确认可另做一张。 |
| 制作到仓库 | `CraftCard(draft, operationId) → Result<string>` 冻结当前有效的编辑内容，允许尚未主动保存的修改。成功后本机账号仓库增加一张实牌，返回成品原生定义 ID。每次有意再制一张须使用新的操作 ID，多个实例可以共用同一份定义。作品库、公开候选、商店和战斗奖励均保持原状。 |
| 保存或发布 | 保存只更新作品库。发布需要已保存的修订和显式版本。制作和发布分别冻结当时的卡面、效果说明与可执行规则。后续编辑不会改写既有成品。 |

[制作流程](../../src/Core/Workshop/WorkshopCraft.cs)先校验蓝图、卡图、状态来源和依赖，保存作者私有原件。[原生仓库](../../src/Core/Workshop/WorkshopWarehouse.cs)将卡牌实例和操作回执一起写入账号存档。操作 ID 须为 1 至 128 个字符，不能全为空白或含控制字符。重试须使用同一操作 ID 和原内容，内容变化返回冲突。原实牌已被取走或消耗时也不会重发。遇到 `NeedsReconciliation` 应先核对原仓库和回执，避免通过新操作重复授予。

重开时凭本机回执恢复成品的卡图与战斗定义。原件不可用时保留原记录，禁止用较新的草稿替代。个人制作不会自动发布或传输草稿。联机时，受益方执行跨玩家蓝图步骤，需要持有匹配的成品定义，或已通过显式发布取得同一作者、作品、内容与依赖的原件。仅凭卡名相同无法核验。

#### 作品管理与发布

| 调用 | 生效时点与失败结果 |
| --- | --- |
| `RegisterScheme`、`ValidateDraft`、`PreviewCard` | 提供者登记具名版本的声明式效果，同一版本内容不等返回冲突。校验指出具体字段、节点或端口。每个使用、抽到、丢弃入口可以串联伤害、护盾、治疗或具名节点，每条路径最多展开 64 个效果。旧入口默认使用时触发。`PreviewCard` 使用本机快照或工坊样例、目标和已知随机结果，返回用牌差量或首个规则缺口。 |
| `IWorkshopTriggerPreview.PreviewTrigger` | 从同一工坊服务取得扩展接口，显式选择 `Use`、`Draw` 或 `Discard`。抽到及丢弃的输入为原动作移动卡牌后的快照，试算使用该时点的角色和随机输入，保留已有能量与牌区。选中目标只在使用时有效。 |
| `IWorkshopBlueprintApi.GetNodeCatalog / CreateNode` | 从同一工坊服务取得 76 项节点的稳定类型 ID、版本、端口方向与类型、可设置的对象及原状态要求。提供调用方指定且在本图唯一的节点 ID，创建可编辑的独立实例。 |
| `IWorkshopBlueprintApi.ConvertGraph` | 核对本机作者和草稿，返回类型化副本。简单图沿原入口转换并展开原具名方案。调用者可将副本写入 `WorkContent.Blueprint` 并清空简单节点与连线，再按原草稿修订保存。历史发布始终用原身份、版本和摘要读取。 |
| `PublishDraft` 的两个重载 | 可在作者的现有事务中暂存，也可单独发布。个人原件和作者来源索引共同提交。卡面、图、固定版本的具名方案及精确依赖组成同一个摘要。提交后投影原生卡表和脚本缓存，再由大厅资源检查使用“同步所有”。收到的副本只进原件缓存。 |
| `ListAvailable`、`ObserveAvailable`、`ReadRelease` | 新候选取当前有效发布。每一版有自己的原生卡 ID，历史牌可按原 ID 实例化。普通奖励和商店按原生卡包筛选只纳入当前版。按发布身份、版本、SHA-256 读取发布原件。当前仅接受结构 4，未知结构报告不支持的版本，损坏的必需字段给出解析错误。卡牌名称、说明、费用、节点与边须存在。 |
| `ListFavoriteEmojis`、`SetFavoriteEmoji`、`SendEmoji` | 收藏记录当前玩家选中的精确版本。发送当前可用表情时传递发布引用、序号和房间时钟。接收端检查成员代次、时间、重复及本机显示偏好，按原生对话框显示 RGBA 帧。送达回执区分各端已提交和发送失败。 |

```csharp
public partial interface IContentApi
{
    Result<RegistrationHandle> RegisterContent(ContentDefinition definition);
    Result<CardTableSnapshot> GetCardTable(CardTableQuery query);
    Result<CardTableChanges> SetCardTable(EditToken edit, Revision expected, CardTableChanges proposed);
}

public partial interface IResourceApi
{
    Result<RegistrationHandle> RegisterResource(ResourceDescriptor descriptor);
    Result<ResolvedResource> ResolveResource(ResourceRef resource, ScopeRef scope);
}

public interface IWorkshopApi
{
    Result<WorkDraft> OpenDraft(WorkKind kind, string localId, bool create = false);
    Result<WorkDraft> SaveDraft(WorkDraft draft);
    Result<IReadOnlyList<WorkDiagnostic>> ValidateDraft(WorkDraft draft);
    Result<PublishedResourceRef> PublishDraft(IStagingContext write, WorkDraft draft, Version version);
    Result<WorkRelease> PublishDraft(WorkDraft draft, Version version);
    Result<WorkRelease> ReadRelease(PublishedResourceRef reference);
}

public enum ResourceSyncPolicy { SyncFromHost, SyncFromAllMembers }

public partial interface ILobbyApi
{
    Result<SessionConfiguration> GetSessionConfiguration(LobbyRef lobby, PlayerId member);
    Result<Readiness> GetReadiness(LobbyRef lobby);
    Result<PackageSyncPlan> PlanPackageSync(SessionConfiguration host, LocalInstalls local);
    Result<JobId> RequestPackageSync(PackageSyncPlan plan, PackageSelection selected, PlayerConsent consent);
}

public interface IResourceSyncApi
{
    Task<Result<ManagedResourceManifest>> GetManagedResourceManifestAsync(
        LobbyRef lobby, PlayerId member, CancellationToken cancel);
    Result<ResourceSyncPlan> PlanResourceSync(
        LobbyRef lobby, IReadOnlyList<ManagedResourceManifest> manifests);
    Result<JobId> RequestResourceSync(ResourceSyncPlan plan);
}

public interface IJobApi
{
    Result<JobState> GetJob(JobId job);
    Result<JobState> CancelJob(JobId job);
}
```

| 类型或时点 | 输入、所有者及返回 |
| --- | --- |
| 受管资源声明 | `ResourceDescriptor` 由提供者登记稳定资源身份、种类、发布版本、解析键、摘要、依赖和适用的同步策略。普通包保留原生的 Data／Text 装载方式；采用 Core 资源管理器的 MOD 才为其受管集合提供资源同步清单。`ResolveResource` 在作用域和修订中返回解析状态及只读引用，缺少来源或依赖时给出具体身份。 |
| 草稿与发布 | `DraftRequest` 标明新建或打开，以及作品种类、作者及稳定作品 ID。`DraftEdit` 包含节点／端口、依赖、资源引用和可编辑字段。保存比较修订；校验把诊断定位到字段、节点或边。发布在权威作者的本机事务中再次读取指定草稿修订，检查引用、端口和预算。`StagedRelease` 给出拟发布身份、步骤与摘要，`Commit` 成功才产生可被房间看见的发布记录。 |
| 资源身份与清单 | `ManagedResourceId` 含提供者、种类、稳定本地 ID；玩家作品还含作者和作品 ID。`ReleaseRef` 将资源身份、发布版本和内容摘要绑定。每项另有同步策略、依赖的发布引用、可分发文件的键／摘要／大小。清单含房间、成员、成员代次和清单修订。相同显示名不影响身份。 |
| 合并与换版 | `SyncFromHost` 取房主登记的有效资源集，`SyncFromAllMembers` 汇合每位当前成员登记的有效发布项，自制卡固定用后者。下载副本不自动变成新来源。相同身份、版本和摘要只传一次。同一身份版本出现不同摘要，或对同一有效版本的来源不能消歧时，报告冲突来源并保留原有效版本。作者换版后新操作使用复核成功的新修订。所有历史自制卡发布原件均保留，不主动清理。在途选择、旧冒险、待办及记录按原身份、版本、摘要查件。可解析且字段允许缺失时填入定义的默认值，结构不支持或必需字段损坏时报告解析失败并保留原件。确实缺件时返回所缺版本、摘要与受影响的引用。 |
| 计划、作业与运行可用 | `ResourceSyncPlan` 含房间与成员代次、各端清单修订、每项预期发布身份、来源、目标、已有／需取／冲突或缺依赖。建计划时核实成员清单的来源，执行只接受 Core 为本房间签发且当前调用方有权限的计划。成员或发布清单换代返回 `StaleRevision` 并重算。执行按内容摘要校验后装入目标修订，逐项报告。中断重试复用已核实副本。卡定义表、实例缓存和效果均能解析时才标为可用。 |

### 冒险、战斗和机制状态

```csharp
public partial interface IStateApi
{
    Result<TableKey<TRow>> DefineTable<TRow>(TableSchema<TRow> schema);
    Result<TableSnapshot<TRow>> ReadTable<TRow>(TableQuery<TRow> query);
    Result<StepId> WriteTable<TRow>(
        IStagingContext write, TableTarget<TRow> target, Revision expected, TablePatch<TRow> changes);
}

public partial interface IModeApi
{
    Result<RegistrationHandle> RegisterMode(ModeSpec declaration);
    Result<ModePlan> GetModePlan(RunId run);
    Result<StartOptions> GetStartOptions(ScopeRef scope, OwnerRef owner);
    Result<StepId> SetStartChoice(IStagingContext write, StartChoice choice);
}

public partial interface ICombatApi
{
    Result<StepId> AddBuff(IStagingContext write, BuffApplication application);
    Result<StepId> DealDamage(IStagingContext write, DamageRequest damage);
    Result<StepId> DrawRandom(IStagingContext write, DrawRequest draw);
    Result<Settlement> GetSettlement(Receipt receipt, StepId step);
}

public partial interface ICompanionApi
{
    Result<CapturePreview> PreviewCapture(CaptureQuery query);
    Result<StepId> RequestCapture(IStagingContext write, CaptureRequest capture);
    Result<StepId> ProjectUnit(IStagingContext write, ProjectionRequest projection);
}
```

| 调用实例 | 可落到文件和回执上的规则 |
| --- | --- |
| 洛奈尔星谱 | `TableSchema` 声明主键、字段、默认值、寿命、所有者和访问范围。目标 `TableTarget` 同时绑定表键、本场和玩家。Terrias 按实际出牌的 `PlayId` 暂存进度。另一位玩家及下一场战斗各有自己的表，AuraTools 用 `Observe` 订阅有权读取的字段。 |
| 专属模式和开局 | `ModeSpec` 逐环节声明沿用、修改或替换及必需能力。`ModePlan` 固定当前冒险的生效模式和声明修订。`StartChoice` 指到具体玩家、槽位、选项和开局修订。主机在对应原生消费点校验。进入已有房间、成员离开或战斗重置，均沿游戏对应生命周期处理。 |
| 多来源 Buff 与伤害 | `BuffApplication` 含战斗、目标单位代次、Buff 定义、来源和请求层数。按同目标同 Buff 的受理顺序施加，以 `StepId` 查每笔实际增量。`DamageRequest` 标明出手者、来源、目标、基础量和类型。统计使用 `Settlement` 中已经证实的生命、护盾差量和当时的归属。 |
| 正式随机抽取 | `DrawRequest` 标明随机流、候选及其修订、个数、是否允许放回和适用的次数规则。预览在隔离输入上进行。正式请求受理后校验失败，回执包含失败原因、实际核销的次数和游标，队列继续处理后续操作。 |
| 精灵收藏与投影 | `CaptureRequest` 绑定目标代次、接收玩家、规则及收藏文件。`ProjectionRequest` 指定来源、出战槽和控制者。捕获取得玩家文件的落盘证据与主机退场结果后才成功；同一捕获重发读取原掷骰与两方实值。投影在本次出战固定装备和训练修订。 |

### 战后奖励、商店与预设

```csharp
public partial interface IRewardApi
{
    Result<RewardSnapshot> GetBattleRewardEntries(RewardQuery query);
    Result<RewardEntryChanges> SetBattleRewardEntries(
        EditToken edit, Revision expected, RewardEntryChanges proposed);
    Result<StepId> ClaimReward(IStagingContext write, RewardClaim claim);
    Result<StepId> RefreshChoice(IStagingContext write, ChoiceRefresh request);
}

public partial interface IShopApi
{
    Result<Quote> GetQuote(ShopRef shop, EntryId entry, PlayerId actor);
    Result<StepId> RefreshShop(IStagingContext write, ShopRef shop, RefreshQuote quote);
}

public partial interface ISettingsApi
{
    Result<PresetPlan> PlanPresetImport(PresetData data, ScopeRef scope);
    Result<StepId> ApplyPreset(IStagingContext write, PresetPlanRef plan, PresetGroupSelection group);
}
```

| 方法或 DTO | 生效边界与失败结果 |
| --- | --- |
| `RewardQuery`、`RewardSnapshot` | 查询绑定奖励会话、接收者、来源和过滤范围。结果含条目 ID、种类、状态、归属、候选及修订、未领责任。查“精英奖励”得到的是筛选结果，整表替换要另行明确目标范围。 |
| `SetBattleRewardEntries`、`RewardEntryChanges` | 处理器逐条指定添加、删除、替换、改值或排序及目标条目 ID。有效编辑权绑定奖励会话和此次可写阶段，Core 接管旧回调、原生余额与关闭折算后发布新修订。竞争时过期修订得到 `StaleRevision` 或已领取结果。 |
| `RewardClaim`、`ChoiceRefresh` | 领取带会话、稳定条目、接收者及适用时的候选实例与候选修订。刷新带选牌会话及玩家看见的次数／费用报价修订；Core 查实际次数、费用与可用能力。有效权威方暂存子步骤，按实际入账或刷新结果写回执。普通战后按人领取，显式共选按主机受理顺序。容量不足沿用原生整理入口。 |
| `RefreshShop`、`RefreshQuote` | 商店会话的刷新报价来自当前货单快照，包含报价身份、店铺／货单代次、预期费用和剩余刷新条件。Core 对照原生 `Flushed` 的实扣与新货单再回执。商品报价供 `Trade` 使用，战后刷候选使用 `RefreshChoice`。 |
| `PresetPlan`、`PresetGroupSelection` | 每个字段返回来源、当前／拟议值、写入方、修订、是否可选及原因。按现有机制可一并提交的边界分组，每组选定的字段一次校验、一次提交。玩家保留原有确认方式，个人设置由本机保存，共享设置经行为指令请主机校验。结果关联计划、组和操作 ID；重试失败组使用最新实值和新的意图，查询或重发原意图只返回原结果。 |

例如导入预设时，个人组把皮肤改为 B 并提交成功，共享奖励组因主机侧修订已变化而被拒绝。界面随即显示皮肤 B、主机当前的奖励值及失败原因。玩家重新预览共享组并确认时，只为它提交新意图。两组分别沿用各自原有权限、确认和回执。

### 两条端到端调用

**玩家自制卡发布，再和一位朋友联机。** 作者可以先保存半成品。即使正在同一房间，本机草稿也要经过显式发布才进入下一次一致性检查。

```mermaid
sequenceDiagram
    participant E as AuraTools 制卡界面
    participant W as 本机工坊与操作服务
    participant R as 房间资源同步服务
    participant H as 房主 Core
    participant C as 客机 Core
    E->>W: SaveDraft，按草稿修订保存
    E->>W: ValidateDraft，再暂存 PublishDraft
    W->>W: Commit 定义、效果、依赖和已发布清单
    H->>R: 提供房主发布清单及包版本
    C->>R: 提供客机发布清单及包版本
    R->>R: 在同一阶段核对主机包和两端受管资源
    R-->>H: 本机已有卡 A，需取客机卡 B
    R-->>C: 本机已有卡 B，需取房主卡 A
    H->>H: 校验 B 并解析定义与效果
    C->>C: 校验 A 并解析定义与效果
    R-->>E: 各端按本轮修订报告可用或具体失败项
```

代码入口是 `CardEditorPresenter → IWorkshopApi → WorkshopPublisher`，同步由 `ResourceSyncPresenter → IResourceSyncApi → ResourceSyncService` 发起。Core 在已验证的卡表与脚本缓存发布窗口接入。宿主 `DataConfig(string, DataType)` 实例化时读取对应缓存。找到文件但缺失效果依赖，作业会指出哪一项仍不可用；同一作业重试复用成功项。客机进房后若宿主已按玩家 ID 恢复角色，对齐资源后继续使用本轮角色和准备状态。[宿主装载与缓存](启动与模块装载.md) · [进房与资源同步](联机配置与共享数据.md#同阶段检查受管资源)

**精英战后打开一次选牌，再领取或关闭。** Terrias 激活时登记精英条件与池声明，Core 在本场奖励实例取得有效修订。场景和候选条件由声明提供，原生账目与到账证据由 Core 采集。

```mermaid
sequenceDiagram
    participant T as Terrias 奖励方案
    participant R as Core 奖励会话
    participant G as 游戏奖励窗与角色表
    participant P as 玩家
    G->>R: 生成实际待领条目
    R->>T: 在 EntriesReady 对待领条目发放编辑权
    T-->>R: 返回当前作用域的一份差量
    R->>G: 更新条目、旧点击回调和未领账目
    P->>G: 打开选牌，原生先扣一次选牌机会
    G->>R: CardChoiceUI.Start 即将消费本次候选池
    R->>T: CardPool.BeforeDraw 提供本次候选及权重
    T-->>R: 返回池差量，Core 校验后交原生抽样
    G->>R: 关联实际展示候选及本次修订
    alt 选择且容量足够
        P->>R: 提交本条目和所选候选的领取意图
        R->>G: 经原生领取接点处理一次
        G-->>R: 所选实例已写入接收者 UnCardList
        R-->>T: Claimed 事实，可返回自己的具名续步
    else 退出或放弃
        G-->>R: 按实际入口与剩余项核对原生退出折算
    end
```

调用落在 `BattleRewardAdapter → RewardSession → RewardLedger`。Steam 构建 `25641160` 的 `Witch.dll` 中，`BattleRewardsUI.RandomSetCard` 的点击先减 `CardCount`，`CardChoiceUI.Start` 抽取，`CardChoiceUI.Select` 才写所选 `DataConfig` 到 `RoleTable.Instance.UnCardList`。重复点击或重发原意图只查同一份入账证据。`BattleRewardsUI.OnDestroy` 按实际剩余的金币、机会和遗物折算。正式计次抽取已受理后校验失败，提示原因并记本次消耗；原生入口已经扣过的次数归到同一操作。商店的 `ShopUI.SetShopItems` 可以读取同一张卡的生效定义，商店自身的选货、报价及库存继续由 `IShopApi` 管理。上述宿主读写点已静态核对，运行中替换缓存、已生成条目和回调的效果均待对应场景实机验收。[战后原生时序与接点](战后卡牌奖励.md) · [商店货单与交易](商店货单与交易.md)

## 已确认的业务范围

- **全局卡表可写。** MOD 可声明对主体卡牌字段的全局覆盖，生效结果进入奖励、商店、图鉴及其他读取该定义的业务。资源沿用 MOD 名称前缀。多份有效声明实际写入同一全局字段时采用后应用值。提供者仍拥有自己的声明，更新、注销或恢复默认时按实际应用顺序重算仍有效的覆盖。
- **原生奖励生成后可改。** 已生成的原生金币和遗物条目必须支持删除与替换。验收同时核对条目身份、旧点击回调、待领余额、实际入账与离场折算。
- **MOD 提交，Core 执行。** `Transform` 只提交数据变更。 `AppendStep` 只提交自己的后续步骤。校验、冲突裁决、排序、去重和执行归 Core。可编辑数据包括宿主原信息与 Core 提供的机制工作表。
- 已有业务按宿主提供的完整能力盘点。缺少公开 setter 时，Core 负责设计完整接入与验收。需要创造新玩法或新机制的项目另开专题。

## 调用者共用的数据约定

| 值 | 约定 |
| --- | --- |
| 注册身份与句柄 | 提供者、类别、本地 ID 标识声明。句柄标识本次有效注册，可查询、显式更新或注销。目标身份与声明所有者分开，例如 Terrias 可以拥有一份指向主体卡的覆盖。 |
| 作用域 | 运行、冒险、战斗、奖励实例或一次具体选牌。绑定接收者及宿主来源。窗口重建可以换视图，业务实例身份保持。作用域结束时释放订阅和编辑权。 |
| 读取快照 | 返回数据行／条目、来源、有效值、修订和覆盖范围。合法空表返回空列表。读取不抽样、不修改宿主行、不发送领取动作。 |
| 编辑上下文 | Core 为登记操作或某个可写业务节点发放，绑定提供者、目标范围、阶段及有效期。变更包含增、删、修改或范围内替换，整表替换必须显式指明范围。 |
| 写入结果 | 区分已暂存、已提交、沿用已有结果、拒绝、冲突、取消与待核对。包含操作标识、生效修订、受影响 ID 或失败原因。过期修订返回当前修订；可能已写入宿主时先对账。 |

## 卡表与战后奖励契约

Terrias、AuraTools 或第三方 MOD 先用提供者身份登记计划，再由 Core 在约定节点发放编辑上下文。全局覆盖以“提供者、覆盖声明 ID、目标卡及字段”定位，可通过登记句柄更新或撤销。查询过滤条件只裁剪返回内容。一次“只看精英奖励”的查询不能隐式删除作用域内的其他条目。

| 接口（拟名） | 输入 → 返回 | 谁负责写入、何时生效 |
| --- | --- | --- |
| `RegisterHook(providerId, hookId, point, kind, filter, handler)` | 业务节点、处理种类、所需上下文和处理方案 → 句柄或冲突原因 | 调用者注册自己的声明。Core 按生命周期共享底层接入。等价重复注册返回原结果，同身份内容有差异时须显式更新。等价字段见下文的注册契约。 |
| `UpdateRegistration(handle, expectedRevision, declaration)`、`Unregister(handle, expectedRevision)` | 所有者句柄、修订及新声明 → 更新／注销结果 | 后续操作取新声明，已开始的操作用其起始版本完成或明确取消。注销全局覆盖时重算剩余覆盖和宿主基线。 |
| `GetCardTable(query)` | 定义目录、提供者声明集或某次选牌池；可按卡包、类型、稀有度、解锁、来源等筛选 → 有序卡牌快照 | 定义行返回宿主 ID、来源、基线／生效字段；抽样行还含本次权重。上下文相关条件须能定位接收者和模式。 |
| `SetCardTable(edit, expectedRevision, change)` | 编辑权、修订、目标行及字段／成员变更 → 暂存与最终结果 | 支持自己的定义、主体卡全局字段覆盖及一次抽样池变更。全局覆盖经 Core 重算并发布一致修订；池变更在对应原生消费前交回。宿主 ID 用于定位，更换身份按新增／迁移的独立操作设计。 |
| `GetBattleRewardEntries(session, filter)` | 奖励实例、接收者及过滤器 → 有序条目、状态、结算所有者、修订 | 覆盖生成草稿和已生成的实际条目。金额采用宿主原始待领金额，另列显示／预计到账值。遗物定位到本次条目及实例，允许出现同种遗物。 |
| `SetBattleRewardEntries(edit, expectedRevision, change)` | 奖励编辑权、基准修订及按条目身份提交的增删、替换、改值、排序 → 新清单或失败原因 | 支持生成阶段及已生成、尚待领取的原生金币与遗物。Core 同步更新条目、监听、原生记账和关闭时折算。与领取竞争时只提交一个胜者；已完成的领取可查其结果。 |
| `GetOperationResult(operationId)` | 本次操作身份 → 所处阶段、最终结果与原因 | 拟由 Core 提供，供玩家界面、主客机与验收日志对照。读取待核对结果不触发再次发奖。 |

### 两条写入流程

一次操作从同一份基线与声明修订出发。列表贡献按注册身份并存，数值按机制的覆盖传回规则求值，独占位置按机制规则选出唯一提供者。遇到无法裁决的竞争时报告涉及的提供者并保留上一次有效状态。随后 Core 按已提交结果调度 AppendStep，以奖励实例、提供者和步骤身份识别重复执行。全局定义覆盖、一次奖励池编辑和玩家偏好分别保存，恢复某一层时重算仍有效的其余声明。

```mermaid
flowchart LR
    A["MOD 声明对主体卡的全局覆盖"] --> B["Core 按字段合并基线与各提供者的有效声明"]
    B --> C{"校验字段、冲突和修订"}
    C -->|"通过"| D["发布有效卡表及对应实例缓存"]
    C -->|"冲突"| E["保留上次有效值并报告来源"]
    D --> F["战后抽样读取"]
    D --> G["商店选货与商品展示读取"]
    D --> H["图鉴建表与详情读取"]
    I["提供者更新或注销覆盖"] --> B
```

全局覆盖对使用该定义的消费者生效。商店与战后选牌各自执行卡包、解锁和抽样规则，图鉴按其规则列卡。已开商店沿用主体的陈列与定价路径。只读查询取得商品现有标价，普通购买使用点击时该商品的标价，刷货会重建商品。详见[商店货单与交易](商店货单与交易.md)。脚本、文本、美术字段的缓存和其他窗口的刷新时点仍须逐类验证。

```mermaid
sequenceDiagram
    participant M as MOD
    participant C as Core
    participant W as 宿主奖励窗口
    participant P as 玩家
    W->>C: 本次金币或遗物条目已生成
    C->>M: Transform，提供清单修订和编辑范围
    M-->>C: 提交删除或替换指定条目
    C->>C: 校验条目身份与领取状态，裁决并去重
    C->>W: 停用旧回调，调整未领账目与视图，绑定新修订
    alt 成功
        C-->>M: 返回受影响条目及新修订
        P->>W: 领取新条目或关闭窗口
        W->>C: 对账，记录唯一发放或折算结果
    else 提交途中失败
        C->>W: 恢复可核对的前态或隔离未决条目
        C-->>M: 返回失败或待核对结果
    end
```

已核对的宿主入口为 Steam 构建 `25641160` 中的 `GameConfigManager.LoadResourceTable / PreCompileScripts`、`DataConfig(string, DataType)`、`ShopUI.SetShopItems`、`DictionaryUI.CreateItem / CreateData` 和 `BattleRewardsUI.SetMoney / RandomSetRelic / OnDestroy`。这些入口用于查证读写链。表和缓存换版、已生成按钮及余额接管的实现仍需实机验证。原生时序、冲突复现与手验用例见[战后卡牌奖励](战后卡牌奖励.md)。


## 公共类型、权限与提交

**已确认的调度边界。** MOD 通过 `AppendStep` 登记具名业务续步，通过 `Observe` 订阅已提交状态，通过表现接口播放视图动画。Core 负责逐帧执行和作用域结束时的清理。例如，星谱进度由出牌结算推进，谱位点亮动画按本机帧率播放。关闭面板会结束动画，已提交的谱句仍可查询。

本文是面向两个产品及第三方 MOD 的同一份接口设计。下列为可用于评审与编写契约测试的逻辑签名。`CoreSession` 绑定已注册的提供者及协议版本，后续接口隐含这个调用者。`DefinitionId` 标识定义，`IndividualId` 标识拥有的个体，`RunId`、`BattleId`、`UnitId` 标识冒险、战斗及该战斗内某一代单位。窗口或场景的对象引用均由 Core 持有。`ScopeRef` 带生命周期实例，`OwnerRef` 表达玩家、队伍或系统归属，`Audience` 表达哪些观察者可读。多人写权由机制声明的数据类别决定，个人归属也可以是主机权威。

| 公共操作 | 输入与返回 | 契约 |
| --- | --- | --- |
| `RegisterProvider(manifest) → CoreSession`、`GetScope(kind, parent, owner) → ScopeRef` | 清单含产品 ID、所需 API 范围、版本、安装身份、元信息；作用域可定位运行、大厅、冒险、战斗、交互及系统文件 | 校验版本，找不到活动实例返回 `ScopeClosed`。同一生命周期的同一系统复用实例。释放作用域时关闭订阅、编辑权及视图。 |
| `RegisterHandler(id, version, inputs, outputs, planFactory) → Handle`、`RegisterHook`、`UpdateRegistration`、`Unregister` | 身份为提供者、类别、本地 ID、注册作用域。规范化的字段、过滤、节点、顺序约束、权限和具名方案身份／语义版本参与等价；不比较委托地址 | 等价重报复用句柄，内容不同返回 `Conflict`。更新、注销验所有者和修订。业务 Hook 按机制声明的阶段及依赖顺序执行，同阶段独立步骤按完整身份稳定排序。环或语义互斥直接失败。 |
| `BeginOperation(scope, intentId, actor, expectedRevisions) → Tx`、`Commit(tx) → Receipt`、`Cancel(tx, reason) → Receipt` | `Tx` 绑定一次玩家可见结果，读到一致快照与自身暂存的修改。`Receipt` 含操作 ID、状态、修订、各步骤及影响对象 | 普通机制处理器取得受限的事务上下文。Transform 只能交一份差量，AppendStep 只能登记自己的具名后续步骤，两者均无自行提交权。Core 冻结声明集、一次合成覆盖并校验，统一执行。在途操作使用起始版本，前提消失则取消。 |
| `SubmitAction(scope, intentId, actor, kind, payload, expectedRevisions) → OperationId`、`GetOperationResult(operationId) → Receipt` | 权威端从会话核实发起者，按玩家、原作用域和意图 ID 查回执。首次执行时再检查所有者、场景、动作和修订。调用者可查询受理进度、提交、拒绝、冲突、取消或待对账。 | 同一意图和等价负载返回已有进度或结果，改换负载返回冲突。已结束作用域的全新请求返回作用域已结束。共享写入以主机回执为准，客机投影可稍后到达。共享资源按主机受理顺序逐笔核验，资源已耗尽时返回具体原因。断线跟随宿主重置，凭原操作 ID 核对已提交结果。 |
| `Observe(query, cursor?, listener) → Subscription`、`Dispose(subscription)` | 首次按查询及读权限发快照和同点游标，随后发带前后修订的已提交变更。订阅只观察其对象、字段、可见范围 | 补订或漏段可取得新基线，同一事务的顺序事件另有事件流。显示时机和主线程更新提议见[界面刷新与业务数据传输](界面刷新与业务数据传输.md)。 |

写入以玩家看到的结果界定。例如一次换奖包含旧账目撤销和新条目绑定；一次工坊发布包含定义、效果及资源。Core 在可写窗口验证全组变更，准备后提交，再发布回执和变更通知。对可恢复写入保留前态。已经触发不可逆宿主副作用而结果未知时，记 `NeedsReconciliation`、隔离对应对象并以宿主实值对账，禁止再次执行同一笔发奖或伤害。原动作提交后执行的后续步骤各有子操作 ID；子步骤失败单独记账，原回执保留。事务日志关联父子和宿主回执。不能保障完整结果的组合在写入前返回 `UnsupportedBoundary`。

续步依赖必须能拓扑排序。注册时检查静态依赖，本次 `StepSpec` 齐备时在执行前再检查实际依赖。发现环就返回冲突链，使处理器始终可以提交步骤并返回，避免相互等待。父操作已提交的事实保留。同一全局卡字段的多次有效写入按后应用值生效；同一注册身份重复提交不同声明仍遵守显式更新契约。

列表按注册身份并存；数值按该机制定义的传回规则合成；独占选择须与加载顺序无关。两个自有 MOD 的职责相撞属于设计缺陷，回到字段或机制归属修订。第三方参与相同流程，同一基线只产生一份覆盖方案；校验失败结束该次提交，不轮流试其他提供者或要求玩家裁决。失败保留已生效值；首次无已提交覆盖时保留可用的原生基线，无基线则报告该位置不可用。后两项是接口的初始状态设计。

通用错误包含 `InvalidInput`（含字段路径）、`NotAuthorized`、`ScopeClosed`、`StaleRevision`（含当前修订）、`Conflict`（含位置和参与身份）、`SourceUnavailable`、`UnsupportedBoundary` 和 `NeedsReconciliation`。取得服务时可返回 `CapabilityUnavailable` 及模块能力报告，读取不支持的协议或文件版本返回 `UnsupportedVersion` 及实际／可读版本。成功空集与失效查询分别返回。所有查询、预览、订阅和日志读取均不消耗真实随机数、推进流程或写入玩家资产。

**跨重启的结算回执。** 凡改变持久资产或横跨两份存储的操作，Core 在第一项相关写入前持久登记操作 ID、受影响对象、各方与待完成步骤。每方写入后登记已证实的结果。重开时，即使某一方来不及写回执，也要按原操作 ID 与稳定对象身份读取各方实值。已完成的步骤沿用结果，有证据尚未完成的步骤才补做，证据不足时继续返回 `NeedsReconciliation`。`GetOperationResult` 对这类操作可在重开后查回；纯当场显示随视图释放。

**能力声明。** `RegisterProvider` 的清单按模块列出必需能力和可选能力。Core 解析各能力在当前游戏构建的可用状态，`GetHealth` 可查询模块是否可用、缺什么及受影响的功能。星谱结算节点缺失时，依赖该节点的机制不可用。若模块仅把 HUD 挂点列为可选，缺该挂点时仍可结算。

### 处理器实际收到什么

宿主原生接口、事件和 Hook 无法覆盖已确认业务时，允许 Core 在内部对具体方法使用补丁。对 MOD 公开的仍是带有作用域、可编辑范围和失败结果的业务节点，其可用状态由 `GetHookPoints` 返回。

| 类型 | 调用者可用的字段或行为 |
| --- | --- |
| `HookPoint` | 机制、明确的业务节点、阶段、可编辑对象与贡献类型。`GetHookPoints(mechanism, scope)` 返回节点描述、支持的处理种类和可用状态，使 MOD 能在注册前识别当前构建未核实的能力。 |
| `HookContext` | 提供者、来源入口、模式、运行／战斗／交互实例、玩家与目标、父操作、冻结的定义及状态修订。Transform 接收有范围的 `Edit`，返回一次 `ChangeSet`；AppendStep 接收只读快照，返回 `StepSpec`（提供者内步骤 ID、具名处理器、依赖、参数、预期结果）。Core 分配实际执行上下文。 |
| `ActionContext` | `Condition` 组合字段比较、标签、阶段及所有者，可用与／或／非；`Selector` 指定来源、阵营、过滤、个数、次序和选择方式。`Action` 指定类型、来源、目标及参数。`Settlement` 含请求量、实际差量、效果身份、状态和证据。相同输入允许返回合法空目标，业务须声明跳过、取消或重新选取。 |
| `TableSnapshot / ChangeSet` | 表与 schema 版本、作用域、所有者、修订、稳定行键及所选字段。单笔差量带基准修订及逐行增／删／改；数值填入有类型的值和单位，变更和恢复默认分别表达。适用于读写指定机制表；跨表业务调用由同一事务关联。 |
| `EventEnvelope` | 事件 ID、序号、种类、父动作／步骤、来源、目标及归属链、可见范围、逻辑时点、提交修订。原生观测另带证据级别。通知临时展示时使用独立信号 ID；渲染延迟不得重排业务结算。 |

| 业务节点示例 | 可注册的处理及可改内容 | 对应的消费／证明点 |
| --- | --- | --- |
| `CardPool.BeforeDraw` | Transform 本次合格候选与权重；AppendStep 可登记抽取完成后处理 | 获取本次源和接收者，在原生权重表被抽样前交回；骰子已消费后采用实际结果。 |
| `BattleRewards.EntriesReady`、`BattleRewards.Claimed` | 前者 Transform 已生成待领清单，或 AppendStep；后者仅追加领取后的步骤 | 指定条目监听与未领总账均可接管才开放变更；实际资产写入后才能发 Claimed。 |
| `Combat.CardEnteredHand / CardPlayed / CardEffectResolved`、`Combat.DamageSettled` | 入手按牌位置登记，出牌按玩家从手牌成功使用的唯一 `PlayId` 计一次，效果按实际执行的子步骤通知。伤害按已核实的每目标、每段回执通知。 | 指定取牌按满手策略报告实际去向、选线取消、时锁登记、实际复奏和远端用牌表现各有来源。去向回调可早于或晚于效果。节点与验收见[战斗牌区与出牌结算](战斗牌区与出牌结算.md)。 |
| `Table.Committed` | 在指定表／所有者／字段的提交后运行已登记的后续处理，用于外部变化触发星谱判断等情形。 | 提交者能在原事务决定的分支应一并暂存。需要响应另一笔已提交变化时，Core 以父因果、表修订、处理器及步骤身份启动子操作。无有效差量不重复通知；同一因果链循环触发时终止并记录链路。 |

## 内容、数据表与系统文件

本机设置的字段、角色与资源保底、预设按组提交的路径，以及对应的生产面板和契约测试，见[个人设置与预设](个人设置与预设.md)。

| 公共操作 | 输入与返回 | 所有者、有效期与失败 |
| --- | --- | --- |
| `RegisterContent(definition)`、`RegisterResource(descriptor) → Handle`；`ResolveContent(id, locale, scope)`、`ListContributions(filter) → Snapshot` | 角色、卡牌、卡包、Buff、遗物、祝福、难度、敌人／意图、地图、事件、词条、文本；资源含种类、所有者、版本及解析键 | 注册分别检查身份、引用、资源和语言回退。查询区分已发现、可显示、可用、可入池和已发放。未知来源显示其已知身份，缺必需引用时原子拒绝发布。 |
| `DefineTable(id, schema, lifetime, ownerKind, access) → TableKey`、`ReadTable(key, scope, owner, select) → Snapshot`、`WriteTable(tx, key, scope, owner, expectedRevision, patch) → Staged` | 模式含主键、类型、约束、默认、可见性及可写字段。patch 支持按键增／删／改；快照附行身份与修订 | 表声明属提供者；运行值属指定生命周期与所有者。开放字段可授权管理，星谱个人战斗表由 Terrias 处理器在 Core 事务中写。越权、跨场持旧句柄、未知列或旧修订均失败。 |
| `RegisterSystemFile(kind, schema, migrations, defaults) → Handle`、`CreateSystemFile(kind, destination)`、`OpenSystemFile(kind, locator) → FileSession` | 本地持久系统由 Core 文件服务统一建立／打开。稳定文档 ID 与文件位置分离。文件头含种类、格式版本、修订，内容保存个体、绑定、来源和待恢复引用 | 同一文档单写会话，第二次打开可复用或只读；错类型、损坏、更新版本不可读给明确结果，保留原件。精灵收藏、训练和装备归精灵系统独立存档，冒险只保存出战引用。 |
| `SaveSystemFile(file, expectedRevision, tx) → Staged`、`CloseSystemFile(file, dirtyPolicy) → Result` | `ReadTable / WriteTable` 以文件作用域读写草稿；保存登记待写修订，事务提交时由文件服务统一落盘。关闭明确要求保存、放弃或拒绝关闭脏文件 | 核对当前 schema、身份与绑定；来源暂缺的原始声明和个体保留，装回后再解析。写出使用当前 Core 格式；校验暂写件后替换，冲突或中断保持可重开的最后有效修订，恢复结果可查。 |
| `RegisterSetting(spec)`、`ListSettings(filter)`、`GetEffectiveSetting(key, scope)`、`SetPlayerOverride(tx, key, value)`、`ClearPlayerOverride(tx, key)` | 类型、范围、默认、可管理条件及可见范围 → 默认／玩家选择／生效值和来源状态 | 偏好属于玩家，恢复默认删除覆盖；来源消失保留选择。涉及共享字段走主机动作。 |
| `OpenDraft(kind, workId)`、`SaveDraft(draft, revision)`、`ValidateDraft(draft) → Diagnostics`、`PublishDraft(tx, draft, revision)`、`ExportPreset(selection)`、`PlanPresetImport(data) → Plan`、`ApplyPreset(tx, plan, group)` | 编辑预设、卡面／效果节点图、表情帧。导入显示逐项差异、缺源或类型错误，按字段原有权限与可共同提交的边界分组，各组按玩家选择提交。 | 草稿属本机作者。已有作品按身份打开，新建时指定创建模式，保存保留可编辑内容，发布另行提交。发布时验证资源、端口、作用域、动作预算及引用的提供者版本。作品格式组合 Core 节点和已登记的具名方案。 |

自制卡发布成功后，Core 资源管理器登记其作品身份、发布版本、内容摘要、卡定义、效果和依赖，资源同步策略为“同步所有”。作品采用 Core 节点和已登记的具名方案，内嵌可执行脚本仍待独立的格式与权限设计。`RegisterResource` 可为其他受管资源登记“同步主机”或“同步所有”。预设采用各设置原有的确认和提交流程。换皮肤由本机保存，修改本局开放的队伍设置由主机处理，界面分别显示两组的实际结果。[类型与调用示例](#战后奖励商店与预设)

**捕获成功以个人实收和主机退场共同确认。** `Companions.Capture` 对应 `ICompanionCaptureApi`。先通过 `Companions.Collection` 注册个人收藏，再用 `RegisterPolicy` 登记敌种、变体、目标收藏、概率和尝试点。`PreviewCapture(battle, qualifiedPolicy)` 返回带主机代次的 `CaptureOffer`。`RequestCapture(offer, expectedCollection, intentId, originalPlay)` 返回稳定 `CaptureId` 和初始受理票。通过 `GetCapture(captureId)` 查看原操作、所属收藏、原生目标、个体、掷骰、实际尝试成本、文件修订及退场分支。`ListCaptures()` 仅列当前玩家在该主机存档内的记录。原牌费用沿用原出牌回执。`CaptureRetirementMode.Captured` 将原个体移出战斗，跳过死亡与击杀收益，沿用原生续波与胜利条件。[捕获与个人收藏](伙伴投影与精灵收藏.md#core-在哪里接入)

主机保留目标后，所属玩家持久写入名额预留并重读文件，主机收到可写名额证明才固定一次骰点和尝试费用。通过检定后，玩家文件先写入 `AwaitingWorld` 个体，主机按原代次退场并重读原生存档中的操作凭据，所属文件随后转为 `Owned`。`GetCaptureEvidence` 可独立读取当前文件实值。已经封存的 `Captured` 表示原操作当时的两方实收历史。重连在同一捕获与文件步骤上恢复，未封存且缺少一方证据时显示待核对。

## 战斗、角色与具名业务方案

`Content.CareerRules` 提供 `ICareerRuleApi`。`CareerRule` 声明本提供者的原生职业、技能、卡牌、状态、观察的 Buff 和可随职业技能授予的队伍手牌标签。`Register / Update / Withdraw` 以职业身份、语义版本、声明内容和修订管理注册。`CareerScriptBridge` 将原生职业初始化、技能使用及状态应用绑定到实际所属玩家。每次 `ICareerTurn` 只在原生回调主线程有效，可读取原出牌标签、实际实扣、状态和技能冷却。战斗内值随范围结束释放。冒险内值写入原生序列化的本人职业字段，随同一局正常存档。宿主另行区分可选择的 `ContentKind.Career` 与图鉴、头像使用的 `ContentKind.Role`。[职业 SDK](../../src/Core/Public/Combat/Careers/CareerRules.cs)

SDK 0.1.15 的能力 `Content.CareerBoard` 提供 `ICareerBoardApi`。模块可读取本人、原战斗、具名职业的文本字段，订阅视图重绘，并以本提供者原生牌登记按真实出牌逐段计算的队伍抽牌规则。声明以职业、规则版本、牌定义集合和可选的原生清除状态判等。主机校核原玩家和已付款的出牌回执，每个有效效果序号只计算一次。各原受益人按自己的战斗范围、物理牌和入手回执执行。房间或成员代次改变后旧请求失效。[职业战斗接口](../../src/Core/Public/Combat/Careers/CareerBoard.cs)

0.1.150 提供支付后的职业前置。使用 `WithPaymentConfirmed()` 登记实际付款回调，从冻结的胜出报价消费折扣，即使原攻击目标在付款时已失效也能结清。使用 `CareerRule.WithBeforeCardEffects(所需BUFF)` 登记后，本人付款时至少持有一个所列 BUFF 才进入前置，省略列表表示无此限制。`BeforeCardEffects` 回调读取本次原实牌和已经胜出的报价。Core 等待回调发起的受管选牌与必需数据续步写完，再恢复同一张原牌。未就绪的数据续步自入队起最多等 5 秒，玩家选择没有这个时限。迟到答复、作用域失效和写入失败均结束原有依赖。单选请求调用 `WithFirstShownOnCancel()` 可在正常关窗时取得展示首张，首张失效且有其他候选时重显。职业回调可通过 `ICareerBuffLimits` 读取实例上限、降低上限并同步裁切实值，缺少该 BUFF 时返回 0。[职业契约](../../src/Core/Public/Combat/Careers/CareerRules.cs) · [选牌与结果](../../src/Core/Public/Presentation/CardSelections.cs)

#### 持有者的层数、实牌与逐段返回（0.1.151）

卡包快照的 `IsLocalPackEnabled` 取自本人的原生启包判定。查询卡包时 `true` 和 `false` 分别表示生效与停用，`null` 表示当前无法核实或查询对象不是卡包。按已启用卡包抽取的奖励在生成新候选时固定原玩家的资格。专属来源的资格单独声明，不能回写启包状态。已有原单保留候选身份，实际领取时复核原件仍可生成。[内容快照](../../src/Core/Public/Content/ContentContracts.cs)

| 真实调用 | Core 交付给 MOD 的结果 | 归属与结束条件 |
| --- | --- | --- |
| `CareerRule.WithStackCycle(buff, period)` | 本人实际获得已声明 BUFF 时，按截断前的正增量写回余数，并交付一次 `StackGained`。回执含原层数、增加量、余数与完整周期数，MOD 决定每个阈值的收益。 | 以实际受益身体为准。联机显示回写、状态镜像恢复和回滚不会再次授奖。新建与已有 BUFF 走同一契约。[层数事实](../../src/Core/Public/Combat/Careers/CareerStackGain.cs) |
| `ICareerHandEntryTurn.GenerateToHand` | 将物理标签附到本次生成的原件。选牌或队列返回时根据原操作读取每张牌的真实去向。已进手、满手转至原玩家牌堆、拒绝和结果待核对可分别处理。 | 原玩家或战斗失效时结束等待。有写入而去向不明的订单只按原 ID 对账。`TryBurnHandCard` 对仍在原手牌的可焚毁原件返回焚前等阶。[发牌与焚毁](../../src/Core/Public/Combat/Careers/CareerHandEntryTurn.cs) |
| `ICareerPartySequenceTurn.RunPartySequence` | MOD 提供有序步骤及各步每人的抽数。主机固定原受益人，收齐该步的去向和原生建牌返回，才允许进入下一步。零抽的本地效果也保留原顺序。 | 作用域、出牌、效果序号和成员共同区分原请求。回执不确定或原作用域结束时停止后续收益。清除 BUFF 后保留哪些公共记录由 `StateAfterBuffRemoved` 声明。[队伍效果](../../src/Core/Public/Combat/Careers/CareerBoard.cs) |

原牌的行动完成点同时等待宿主已排入的时锁脚本和本牌追加的选牌、发牌、逐句重奏。原生出牌触发两份延迟脚本时，第一份返回只结束该步。原生脚本和业务续步都结束后，同一牌才结算一次行动后收益。[原牌完成点](../../src/Core/Combat/Cards/CardPlays.cs)

只有显式依赖的后续步骤计入原操作的等待。独立监听者可共享出牌号追溯来源，拥有自己的等待和完成结果。参照[独立分支](../Core/架构/原生接入与规则调度.md)与[晨星的目标设计和现行接入差异](../Terrias内容/【Theme】晨星：众生祈愿/Core与Terrias的效果分工.md#现状与待讨论项)。

主机经公共效果接口给其他玩家增加循环 BUFF 时，Core 将增量和原操作、效果步、受益人及身体身份一起送达。受益人结算阈值后回传。30 秒内无法确认时该步进入 `Uncertain` 并释放等待，后续收益停止。迟到的同单回执仅校正可证实的结果，查询原操作即可读取。[受益人配送](../../src/Core/Combat/Careers/RemoteStackGains.cs) · [原单对账](../../src/Core/Combat/Effects/OwnerStackSettlement.cs)

`ICareerBoardTurn` 扩展原职业回调，可操作本人所在战斗的卡区、物理标签、报价、状态、祝福与遗物。延后选牌保留原发起模块、原玩家、战斗、选择和必要的原生目标，状态改变时给出具体拒绝。价格回调只读，分别为资格与实扣贡献固定值，保留其他来源的优先级、冲突规则和最后上下限。实际支付回调可读取本提供者胜出的费用声明。计次抽取使用已登记的随机流及操作回执。[费用与打出](../../src/Core/Public/Combat/Cards/CombatCardContracts.cs)

伙伴进战快照、捕获结算、心变的归属及召唤牌怎样消费退场回执，见[伙伴投影与精灵收藏](伙伴投影与精灵收藏.md)。[百变](../Terrias内容/百变与战斗化身.md)属于玩家职业化身。

| 公共操作 | 输入与返回 | 玩家可以依赖的结果 |
| --- | --- | --- |
| `RegisterCombatRule(point, condition, handlerId)`、`Evaluate(condition, context) → Match`、`SelectTargets(context, selector) → Targets` | 战斗节点明确是入手、已出牌、回合、受击前后、单位退场等；条件可组合，目标按阵营、主人、存活和稳定身份筛选。需要玩家选择时返回选择请求，由指令恢复上下文 | 可区分取消、空集、过期目标和真命中。`DrawRandom(tx, stream, candidates, count, policy)` 暂存随机结果、抽取位置及是否放回；预览在隔离上下文取样。 |
| `AddBuff(tx, target, buffId, stacks)`、`RemoveBuff(tx, target, buffId, amount)`、`DealDamage(tx, source, target, amount, kind)`、`Heal(tx, source, target, amount, kind)` | 来源从动作上下文补足，各动作返回 `StepId`。移除可显式指定层数或全部。使用 `GetSettlement(receipt, stepId)` 查实际结果 | 结算含实际目标、来源／主人、前后生命与盾、有效治疗／伤害、吸收、免疫、溢出或未知原因，区分请求值与实值。条件依赖实值时，Core 在结算边界调用具名续步，避免处理器从飘字推算。 |
| `GetCombatSnapshot(battle, perspective)`、`GetLegalActions(context, actor)`、`SubmitCombatAction(context, intent)`、`StageAction(tx, action)` | 共用动作类型含获得／消耗／移动／变换／交换卡、增减护盾／费用／货币、技能、变更场地、回合计时及控制权。每种动作声明目标、单位、约束、结算和所有者 | 牌动作检查实际牌区、容量、是否入手；变换声明承接个体、强化、载体或新实例。钱包用真实增量。复活、取消、替换宿主效果与追加动作均关联原动作，重复通知可识别。 |
| `ICombatCardApi.GetCardZones(battle, owner)` | 本机玩家按战斗实例读取一次 `CardZoneSnapshot`。`BattleDeck` 表示本场成员，`Hand`、`DrawPile`、`DiscardPile` 表示当前位置。`All` 包含可见的其他牌。以 `BattleDeckComplete` 判断成员身份是否齐全，以 `InstanceId` 区分同名实牌。抽牌堆不公开未来顺序。用 `GetLegalCardActions` 单独查询可执行动作和费用。 | 用牌、移牌、复制和变换仍走对应行为入口。`GetSettlement` 按同一次出牌关联已付费用、去向和效果执行。 |
| `PreviewHandEntry(context, request, overflowPolicy) → HandEntryPlan`、`RequestHandEntry(tx, request, overflowPolicy) → HandEntryReceipt` | 统一承接普通抽牌、指定取牌及生成到手。传入来源、目标玩家、数量／实例、顺序、修订和满手策略。缺省 `Native` 依入口处理，另可保留来源、拒绝、转移至指定牌区、替换手牌、限期等待、本场移除或使用具名策略。 | 只读预览不消耗随机数。逐牌返回实际去向、预留、被替换项、失败或待对账原因。真正入手按手牌登记一次。批量可按顺序逐项处理，要求整批成功时先核验事务边界。 |
| `ApplyCardCostModifier(tx, id, spec) → ModifierHandle`、`GetCardCostQuote(context, card, intent?) → CostQuote` | 声明选择器、提供者、运算、目标列及 `Play / Turn / Battle / Run` 时效，支持附带“下次成功使用后核销”。报价列出原生基线、门槛、预计实扣、各来源贡献及其到期条件。所有者经 `UpdateRegistration / Unregister` 修订或撤销。 | 卡面、`GetLegalActions`、资格检查与扣费共用同一报价。接受前复核修订与余额；取消或拒绝不核销下次优惠，成功重发返回原回执。冒险声明随本局恢复。原位变换延续实例，复制使用新身份。门槛及实扣各自先合计加减、乘倍率后向零取整一次、取最高显式优先级固定值、再限幅至非负。同级固定值相异或上下限无交集时保留上一有效声明集，首次冲突保留原生基线。[卡牌改费](战斗牌区与出牌结算.md#改费声明与统一报价)。 |
| `ICompanionDevelopmentApi` 与 `ICompanionBattleApi` | 通过 `RegisterRule` 登记训练、装备、套装及出战规则。所属玩家按个体修订调用 `Train / Equip / Unequip`，以 `SelectDeployment` 选择本局出战个体。进战后由 `GetEntryLoadout` 查询基线，`RequestDeployment` 提交具名出战意图，`GetDeployments` 查询实际采用的快照。 | 个人文件与捕获共用个体身份。待核对的个体不能培养、装备或出战。每次合法新出战固定当时属性和套装，同代重建沿用原快照。 |
| `GetUnitIntent(unit) / RequestUnitControl(tx, unit, controller, side, actions, policy) / BorrowForm(tx, unit, source, traits, actions)` | 原生选目标和出手时分别记录永久主人、这次控制者、阵营及实际目标，借形保留借用者身份。通过 `GetActionHistory` 查询当时的归属。 | `GetRelease` 给出退场原因与原单位代次。召唤牌仅按自己的 `CompanionReturnRule` 消费相符的退场事实。[战斗 SDK](../../src/Core/Public/Companions/Projection/CompanionBattleContracts.cs) |

**单段战斗效果的四项规则已确认。** `Combat.DamageInput` 开放消费前的受击数值与类型，`Combat.DamageApplication` 开放通过过滤后的待应用量。已出手后转攻新目标另建步骤。`DealDamage` 从来源修正前的基础量开始，每段只走一次来源计算；在受击输入窗口改类型只影响后续分支。`DealDamage / Heal` 返回 `StepId`。`GetSettlement(receipt, stepId)` 返回原请求与实际类型、效果来源、目标代次、执行单位、出手时主人、当前生命与最大生命的前后值、护盾前后、吸收、有效损血、过量、限伤、有效治疗及转盾，附每项证据。全盾吸收可触发命中；生命伤害只取有效损血，伤害转复生治疗记治疗。玩家汇总计入伙伴一次，Terrias 指定玩法收益接收者。

每个目标的每段产生一次回执。`Combat.DamageSettled / HealSettled` 向具名续步交付本段已核实结果。原行动所有已知目标完成后发一次整次完成通知，缺回执则待对账。逐段判定的追击排在原行动各段之后；反伤、追击均为子步骤，同一规则默认禁止沿自身触发链再入，显式限次连锁按声明执行。击杀收益须核实最终退场及归因，捕获退场默认不给击杀收益。`SubscribeEvents` 供 AuraTools 只读订阅，同一原生行为、同步投影和飘字归入一份事实。

**类型与状态查询。** `GetDamageTypes(scope)` 返回宿主或提供者实际可解析的类型 ID、来源、护盾规则和已核实的资源字段。本构建含 `Normal / Magic / True / Dot / Heal`；`Normal / Magic` 先扣盾，`True / Dot` 绕盾，治疗由 `Heal` 入口分类。`GetCombatSnapshot` 读取单位的 `CurHp / MaxHp / Defend` 与修订。最大生命联动、直接设值、治疗、增盾与非受击耗盾分别标明原因。未解析的资源按公开错误契约返回，纯观察保留原始类型。宿主读写点、类型表与算例见[战斗效果结算与归属](战斗效果结算与归属.md)。

**Buff 施加按队列处理。** 同一目标上同一 Buff 的施加按受理先后排队。每项关联来源、操作 ID、请求层数及宿主实际增加的层数，重发取原回执。原生上限、减层、清除与可保留零层等行为继续生效。仅观测到合计层数时，记录可证实的来源和未分配部分。

**计次数的正式随机抽取。** 已受理的抽取校验失败时，用同一操作提示失败、消耗本次次数并记录随机流、游标及具体原因，当前游戏流程继续。重发复用失败回执。只读预览使用隔离输入。次数消耗与金币实扣分别记录，随机商品的扣款仍以首次揭示有效候选为准。

**星谱的调用路径。** Terrias 注册出牌结算节点及自己的处理方案。玩家 P 在战斗 B 从手牌成功使用一张牌时，以唯一 `PlayId` 推进一次星谱。原位变换不计入手，复制仅在新实例实际入手时计入；复奏和时锁释放另记效果步骤。随后，Terrias 读取 `ReadTable(StarScore, B, P, …)`，按牌和当前谱句决定推进、取消或结算。它向同一个事务提交进度差量及所需原语，例如选定目标、移除 Buff、追加伤害。Core 校验并执行，回执带回实际扣血和有效层数。组件从提交后的 P 的表读值，Terrias 决定亮哪些谱位、播放哪件资源。换玩家取另一份表，换战建立新实例。奥莉米娅复用同一伤害回执按实际损血判断转盾、归属和债务，业务分支仍在 Terrias。

```mermaid
sequenceDiagram
    participant G as 宿主战斗
    participant C as Core 战斗与事务
    participant T as Terrias 具名方案
    participant V as Core 组件与 Terrias 视图
    G->>C: 已确认的一次出牌
    C->>T: 行动身份与本场个人上下文
    T->>C: 查星谱表、选择目标
    T-->>C: 提交谱句分支的进度和效果计划
    C->>G: 按权威及有效目标执行动作
    G-->>C: 生命、护盾、状态层数的实际变化
    alt 可以确认整次结果
        C-->>T: 回执与结算明细
        C-->>V: 已提交的表修订
        V->>V: 按 Terrias 给定的资源和刷新逻辑显示
    else 目标失效或宿主已写但结果未明
        C-->>T: 拒绝或待对账，记录有关步骤
    end
```

## 冒险、模式、经济与交互

普通商品按点击时标价结算。指定卡附魔在选定并实际写入后扣款，取消免费。随机选择商品在首次揭示有效候选时扣款一次并持久保存候选与待领权，空池免扣款，退出后继续原选择。详见[商店货单与交易](商店货单与交易.md)。选项分页、空表和队伍推进规则见[事件选项与节点推进](事件选项与节点推进.md)。

| 公共操作 | 数据及返回 | 权限、承诺点与失败 |
| --- | --- | --- |
| `RegisterMode(spec)`、`GetModePlan(run) → ModePlan`、`GetStartOptions(scope, owner)`、`SetStartChoice(tx, slot, choice)` | 模式对整备／开局、地图和节点、商店、事件、战后奖励及终局逐项声明 `Inherit / Modify / Replace`，附节点契约、公开字段、奖励归属与补偿。开局可选择具体项或由机制抽取 | 模式拥有必需选项，AuraTools 只提交开放字段。开局上下文标识房间或存档、模式及玩家。主机在宿主实际消费各字段时固定角色、使魔、卡组和遗物。客机入房若已从存档取得角色数据就复用对应结果。空池或不合规开局在进入冒险前报告。 |
| `GetMap(run)`、`SetMapNodes(edit, revision, changes)`、`GetEventOptions(interaction, player)`、`SetEventOptions(edit, revision, changes)`、`AdvanceNode(tx, nodeId, choice)` | 地图含层／循环／坐标、种子来源与可达边。事件返回稳定选项 ID、条件、成本、结果及禁用原因。原生沿用原布局，扩展至五项及以上由 Core 分页，显式清空须声明进入 `Entry`、指定分支或说明原因并阻止推进。 | 普通事件各人选择并沿用原生等待。队伍共选由模式逐事件指定决策人或投票条件，主机只提交一次共享分支。个人收益按领取者记，事件内开店由事件声明返回地图的结束信号。只读预览不推进。主机校验可达、条件和当前层数，重复推进复用回执。 |
| `RegisterRewardPool(spec)`、`GetRewardEntitlement(session, owner)`、`ClaimReward(tx, entryId, recipient)`、`RefreshChoice(tx, choiceId, cost)` | 池、已抽候选、实际条目和最终资产各有身份。归属可为每人一份、队伍共选、共享库存或指定的补偿；生成及修改见前述卡表和奖励契约 | 普通战后默认每人一份。显式共享时主机写入共享领取状态，接收者单独记录。领过、容量不足、资源不足或非法替换均有回执。刷新同时核销次数、费用及新候选，重绘保留已抽结果。 |
| `GetShopEntries(shop, query)`、`SetShopEntries(edit, revision, changes)`、`GetQuote(shop, entry, actor) → Quote`、`Trade(tx, quote, quantity, direction)`、`RefreshShop(tx, shop, quote)` | 货单支持增删、替换、编辑与排序。读取在售商品身份、标价及货单代次。普通购买按购买入口的当前标价检查余额。主动刷货对照刷新报价、费用、次数与新货单。 | 商品换代后旧指令失效，同件改价沿用主体的点击流程，保留原生容量提示。回执记录实际扣付、交付与库存。共享库存由主机裁决。附魔回执关联目标卡和写入结果。随机商品的回执分别记录已购选择权与已收资产，按原交易 ID 恢复或处理重发。 |
| `GetCatalogEntries(catalog, query)`、`SetCatalogEntries(edit, revision, changes)`、`GetInventory(container, owner)`、`TransferItem(tx, from, to, item, count)`、`ConsumeFood(tx, foodIds, beneficiary)` | 图鉴可改可见项、顺序和展示字段。容器区分卡组、未装备集合、保险箱、遗物仓、共享库存和系统文件内装备；食物使用实例 ID | 图鉴可见、可购买、可抽及已拥有分别表达。移动检查容量、槽、禁止移出标签、最低留牌量与地图条件。共享美餐先确认食物归属和消费，再触发已用餐信号，批量操作写出每项实际结果。 |

无尽深渊的普通商店沿用原生货架。其他模式可替换货单并沿用交易，AuraTools 的界面只消费允许查询或执行的操作。模式分别声明决策人、库存、受益人和结算余额的归属。

**循环地图窗口**　模式提供者可通过 `Adventure.OpeningPreparation` 的 [IExpeditionPanelRegistry](../../src/Core/Public/Adventure/Modes/ExpeditionPanel.cs) 登记自己的地图栏和选择页。地图栏不占用全屏输入，操作窗口只在对应的冒险地图上受理输入。Core 负责房主权限、有效期、队伍进度和每次实际到账。面板只能提交原选择的操作、槽位及本人的目标键，其他玩家的牌组、候选和回执不进入面板。登记和图集随提供者会话释放。

**循环模式的设计约束**　以[无尽深渊](../Terrias内容/无尽深渊与循环地图.md)为例，Terrias 决定首图主题、策略代价、目标牌区、赠牌来源和各步顺序。Core 负责按本局与本人保存选择，核对原生实物、推进与撤离条件，按同一操作恢复结果。房间启包、首图主题确认、领取卡牌和选择已有实牌分别处理。备战离开时不代替本人确认首图主题。

- 队伍共选只允许房主提交。成员分别承担代价并签收。对同一策略的无目标情况，按队伍是否有人缺少目标计算一次。个人里程碑只允许本人操作，队友看到等待进度。前进和撤离均复核当前必办事项，关闭视图不会提交。
- 新收永久牌时观察主牌组和备用区。操作已有实牌时，候选、无目标判断、选定、批准和实际写入使用同一目标牌区。两栏都归本人不代表两栏都可操作。换区后再次检查所选实物的资格。
- 游戏构建 `27493125` 的 `Witch.dll` 中，`GameConfigManager.CardPackCheck` 按启用包筛选，`GetItemsByPack` 按包归属与锁定状态筛选。[异界来客](../Terrias内容/无尽深渊压力与里程碑.md#异界来客)只对该里程碑免除启包要求。独立核对本人解锁、包归属、正式可发放的版本及容量，保留原名单和已有批准。该规则不改变普通奖励、其他模式或第三方的候选资格。

专属模式复用游戏模式框架，成员退出、断线重置和重新入局按宿主对应流程处理。奖励刷新和放弃遵循该奖励入口的原生逻辑，保险箱存取与退出遵循原生暂存、合并和保存时点。美餐为独立业务，本地食物调用原生进食入口，共享食物走原生按实例和受益者的结算，批量操作逐份关联实际结果。

### 玩法存档

能力 `Adventure.Saves` 通过 [IAdventureSaveApi](../../src/Core/Public/Adventure/Modes/AdventureSaves.cs) 提供。Terrias 的日耀回忆、无尽深渊和特瑞厄斯各自由声明玩法的模块注册。提供者声明玩法与存档类型，Core 负责位置、主机权限、原生流程和文件校验。个人钱包、系统收藏、跨局成长及操作回执沿用各自的生命周期。

| 调用 | 生效条件与结果 |
| --- | --- |
| `RegisterSaveType(localId, kind, schema)` | 使用玩法声明的稳定 ID。冒险使用 `Adventure` 格式 1，世界使用 `World` 格式 2。同一模块的相同声明幂等，重复占用或未知格式返回原因。模块关闭后撤销。 |
| `GetSaveStatus`、`GetSaveSummary` | 在宿主线程按当前模块、玩家和主机身份读取。区分无进度、可继续、备份可用、未完成、不可读、不兼容和冲突。摘要提供存档 ID、修订、保存时间、格式和进度。仅检查不会恢复原件或建立新档。 |
| `CreateSave(expected)`、`LoadSave(expected)` | 传回当前摘要。Core 核实窗口、玩法修订、档案身份及文件变化。创建请求经玩家确认。入口受理后仍须完成宿主开局或进入世界，成功读回后才能确认持久化。 |
| `SaveProgress(expected)` | 仅当前活动档的房主可提交真实进度。冒险写原生快照，世界提交待保存变化。过期摘要、旧会话、不同档及客机不能覆盖当前进度。 |
| `RebuildIndex(localId)` | 按当前已核实选择及其提交记录恢复索引，核验主档或备份。两份元数据都不可用时允许确认开新档，禁止按历史目录日期猜测。 |

```mermaid
flowchart TD
    A[打开玩法] --> B{核对索引与进度}
    B -->|首次使用| N[准备独立新档]
    B -->|可继续或备份可用| C{玩家选择}
    B -->|未完成或无法续玩| D{保留原件并确认新开}
    C -->|继续| E[核对原件并按需恢复或导入]
    C -->|开新档| D
    D -->|返回| R[保持原选择]
    D -->|确认| N
    N --> F{主档与备份写入且读回有效}
    F -->|否| R
    F -->|是| G[切换当前存档索引]
```

[存档索引](../../src/Core/Adventure/Modes/AdventureSaveIndex.cs) 将账号、提供者、类别和玩法折成短目录键。实际文件在 `ModsData/AuraCore/Saves`。新开时保留已确认的旧选择，待新角色和牌列满足续玩校验后切换。保存失败时核对实际提交结果，重复操作须匹配同一身份与内容。已经结束的冒险不自动从旧目录导回。

[原生适配](../../src/Core/Adventure/Modes/IndexedAdventure.cs) 沿用 `SaveInfo`、`SaveFileStorage`、房间角色同步和原生继续资格。导入保留原存档名和创建时间，保证已有整备单及个人交易仍可按原身份核对。接入同时覆盖菜单、自动保存、回执读回和终局。普通模式沿用游戏路径。[世界存档](../../src/Core/Adventure/Worlds/WorldStore.cs) 使用相同的选择与恢复规则，内容由世界定义校验，访客不取得写入会话。

## 组件库、界面绑定和音画

Core API 0.1.14 的 `Presentation.Signals` 提供个人与全员演出的注册、预览、实际播放回执及具名剧情续步。具体原生接点、参与端回退和 SDK 示例见专题。[音画信号与剧情放行](音画信号与剧情放行.md)

**挂载位置与选择请求。** 每个 MOD 使用 `RegisterView` 自行注册战斗 HUD 控件，自主选择挂点、位置、布局、并列、替换及主题，可使用现成挂点或声明自己的布局与锚点。Core 核对实例、作用域和代次，统一处理生命周期与输入。HUD 扩展不设额外的位置、布局或主题限制。每位本机玩家同一时刻至多有一个可提交的选择请求。请求带玩家、请求 ID、作用域、候选修订和发起机制的取消／重选规则。确认、取消和手柄输入通过 `SubmitAction` 指向该请求；过期输入不能交给下一个请求。交互弹窗排队，场景允许的只读面板可临时打开。只读面板关闭时恢复原请求并复核目标，目标已失效时依发起机制声明处理。

**已确认的扩展范围。** MOD 可以发布由 Core 组件组合的控件、布局和主题。面板原则上复用 Core 原语，新增原生组件由 Core 实现。`RegisterView` 的 `factory` 用 Core 组件描述布局和交互，Core 内部选择渲染后端。两种后端可为不同场景发挥各自的功能优势。若它们显示同一业务对象，应读同一份已提交修订，并把针对同一次玩家输入的变更交给同一业务指令处理。滚动位置、焦点和播放进度可以各自持有。

| 公共操作 | 输入 → 返回 | 生效边界 |
| --- | --- | --- |
| `RegisterComponent(id, composition) → Handle`（拟名）、`RegisterResource(descriptor)` | 组合控件声明可用的子组件、属性、插槽及交互事件。布局可复用该控件，主题按提供者资源身份注册和引用 | 等价重复注册、版本更新和注销沿用公共注册契约。消费者按稳定身份挂载，Core 持有原生控件及其生命周期。 |
| `RegisterView(id, mount, lifetime, factory)`、`MountComponent(view, kind, props, resources) → Component`、`SetProps(component, expectedGeneration, patch)`、`Unmount(component)` | 支持面板、列表／表格、进度／计数、选择器、按钮、提示、图像和媒体层。`mount` 记录提供者选择的宿主容器或自定义锚点。属性含稳定键、布局与可访问标签。交互回传类型化事件，资源用 `ResourceId` | Core 持有 Unity 控件、输入路由、挂点与释放；Terrias 配资源及只读映射，AuraTools 可复用选择器、来源列表和编辑控件。关闭／换场使句柄失效，异步迟到资源不得覆盖新对象。 |
| `BindView(view, query, project) → Subscription`、`PreviewResource(view, resource, target) → PreviewHandle` | `project` 将快照／字段变更投影为组件属性。预览只占用当前玩家的预览视图，取消／关闭恢复 | 初始快照、连续提交与漏段重新取数按 `Observe` 契约；点击提交意图，界面用回执显示已生效或失败原因。无授权字段不出现在该玩家的视图或网络快照中。 |
| `RegisterPresentation(spec)`、`GetPresentationChoices(signal, viewer)`、`RequestPresentation(signal, audience, policy) → Playback`、`StopPresentation(playback, reason)` | 信号含事件、动作、逻辑时间、来源与目标。资源含皮肤、卡框、音乐、音效、语音、CG、像素帧；回执带本地实际资源、通道、起止、跳过／回退原因 | 权威端发送已发生的事件。个人表现按玩家显式选择、提供者默认、宿主可用资源依次解析。模式统一演出某端缺项时，取全员可用的已声明备用资源，仍缺则全队跳过并记录原因。剧情需要等待时另行声明放行条件。已提交战果保持有效。 |

## 大厅、版本及诊断

**单机启动。** 两个已启用 MOD 的随包 Core 版本不一致时，启动入口先按相关 MOD 的 Steam 工坊条目 ID 检查已发布更新，然后弹窗列出本机版本差异。有更新时一并询问是否更新，玩家同意后才发起该更新，完成后重新核对实际安装内容。使用现有安装兼容启动时，自动应用已启用包提供的最高 Core 版本。该版本不满足接口要求就报错，列出提供者、所需范围及实际版本。玩家拒绝更新时保留当前安装。Steam 无法核实时，显示原因。两种情况下均提供“使用现有安装尝试启动”和“退出游戏”，查询失败时另提供“重新检查”。重新检查只刷新查询结果，若发现更新，仍需玩家同意。

文件更新成功时，如果本次已加载旧程序集或已消费受影响的旧数据，弹窗提示“更新已安装，重启游戏后生效”。本次按模块核对运行版本、数据及缓存修订，只开放能够确认一致的模块。重启后再核对实际装入的版本。联机目标取自主机实际使用的 MOD 发布包和运行中的 Core。

```mermaid
flowchart TD
    A["单机检测到随包 Core 版本不一致"] --> B["查询相关 Steam 工坊条目的发布及安装状态"]
    B --> C{"查询结果"}
    C -->|有更新| D["弹窗列出差异，询问是否更新"]
    D -->|同意| E["更新后重新核对游戏实际读取的安装包"]
    D -->|拒绝| F["选择如何继续"]
    F -->|使用现有安装尝试启动| H
    F -->|退出游戏| Q["退出游戏"]
    E --> L{"已载入旧程序集或已消费受影响的旧数据？"}
    L -->|是| M["更新已安装，重启游戏后生效"]
    M --> N["本次仅继续运行状态一致的模块"]
    L -->|否| P["按实际加载版本和数据修订核验模块就绪"]
    C -->|无更新| G["弹窗列出差异，可尝试兼容启动"]
    G --> H{"自动采用本机最高随包 Core，满足要求？"}
    H -->|能| I["继续启动"]
    H -->|不能| J["报告版本错误及受影响的模块"]
    C -->|无法核实| K["弹窗列出差异和查询失败原因"]
    K -->|使用现有安装尝试启动| H
    K -->|退出游戏| Q
    K -->|查询失败时重新检查| B
```

静态核对游戏构建 `25641160` 时，`SteamWorkshopBrowser` 能读到工坊条目的远端更新时间。`SteamWorkshopDownloadService.SyncInstalledWorkshopModsToLocal` 可以把 Steam 已安装的工坊副本复制到游戏 Mods 目录，另有下载路径。更新检查应区分工坊已发布内容、Steam 本机缓存、游戏实际读取的副本。仅凭本地拷贝成功或条目的更新时间不能断言包内 Core 已换版。拟在入口加载业务模块前读取随包版本元信息，弹窗显示时序、本次已加载内容的识别和重启后的实际版本待实机核验。[Steamworks 工坊接口](https://partner.steamgames.com/doc/api/ISteamUGC)

| 公共操作 | 输入 → 返回 | 失败与恢复 |
| --- | --- | --- |
| `CheckWorkshopUpdates(localInstalls) → UpdateCheck`、`RequestWorkshopUpdate(check, selection, consent) → Job`（拟名） | 单机按已定位的工坊条目对照远端与本机状态，逐项返回有更新、无更新或无法核实及原因。更新回应关联本次检查、玩家选择与同意。 | 查询只读。更新完成后复用作业结果查询并核对本机版本差异。分别返回磁盘版本、运行版本及受影响模块是否待重启。选择“退出游戏”结束本次启动，选择“重新检查”只重查工坊。 |
| `GetSessionConfiguration(lobby) → Result<RoomConfiguration>`、`CompareSessionConfiguration(lobby) → Result<ConsistencyPlan>` | 快照返回成员身份、包 ID／名称／作者、版本、启停、工坊来源与 ID、可比资源指纹及其覆盖范围。包差异的 `PackageDifference.Id` 取包 ID，缺 ID 时回退名称。名称也缺失时不能据此提交。运行中 Core 的比较项没有关联包，按差异类型及 `Host`、`Local` 区分。房主自查保留待重启与缺证据项，版本和内容冲突用于比较不同成员。 | 大厅摘要可用于展示，安装计划须有可确认的房主目标。同名候选无法消歧时返回原因。本机安装路径只供定位，玩家 `ModsData/AuraCore` 位于包清单之外。 |
| `CompareCoreVersions(local, host) → Diff`、`GetReadiness(lobby) → Readiness` | 版本查询分列随包、磁盘及当前运行的 Core 和主机目标。准备查询只读宿主报告的成员、准备和开局状态。 | 文件已更新但旧程序集或数据仍在用时报告待重启。准备与重新准备由游戏驱动，查询和包作业均不发送准备命令。 |
| `PlanPackageSync(hostSnapshot, localInstalls) → SyncPlan`、`RequestPackageSync(plan, selection, consent) → Job`、`GetJob(job) → JobState`、`CancelJob(job)` | 计划按包列出主机目标、来源、可核实的版本／摘要、需安装或替换的发布文件、待选的本机启停及手动项。各 MOD 及其随包 Core 共用此接口。按玩家选择执行，启停交由宿主管理。 | 来源不唯一、目标不可得、文件占用或部分失败时逐包返回。重试先核对实际安装，区分已写入与当前进程已生效。包作业的文件范围止于发布清单，个人 `ModsData/AuraCore` 独立保存。 |
| `GetHealth(scope, filter)`、`QueryDiagnostics(filter, cursor)`、`InspectView(view, scope)` | 按初始化、注册、资源解析、宿主接入、订阅及包状态查询，返回首个失败、关联操作与可观测范围；卡牌 UI 可查绑定对象、代次及源修订 | 区分未安装、未启用、来源暂缺、已拒绝和运行时错误。只读诊断按读者权限裁剪，普通日志不带私有作品内容或其他玩家隐藏的牌。 |

包清单怎样取得、工坊安装会改写哪些文件、游戏何时设置准备，以及伙伴召唤和共享食物怎样共用行为回执，见[联机配置与共享数据](联机配置与共享数据.md)。

**统一一致性检查的资源接口（拟名）。** `GetManagedResourceManifest(lobby, member)` 返回该成员登记的资源集、策略、提供者、发布身份、版本、摘要和依赖。`PlanResourceSync(lobby, manifests)` 为“同步主机”选取房主清单，为“同步所有”汇集所有当前成员的已发布项，返回每端可复用、需取得及待核实的项。`RequestResourceSync(plan) → Job` 按计划传递登记内容，复用 `GetJob` 查询逐项校验结果。资源和包的差异在同一阶段展示，是否可执行相应业务取决于实际生效版本及所需资源。准备、撤回和开始仍由宿主处理。[受管资源一致性](联机配置与共享数据.md#同阶段检查受管资源)

## 战斗记录、回放、视频与 AI 的输入输出

`Records.Enabled` 控制个人记录，默认关闭。`Records.Detail` 提供基础、详细和完整三级，默认详细。`BattlePresentation` 与 `Decision` 属于本机观测，绑定已知的权威序号。私有表现数据按视角和封存清单解析。`Records.MaxAdventures` 与 `Records.MaxReplays` 分别限制冒险和回放，见[记录机制](战斗记录与场景重建.md)。

已有的 `IReplayApi` 服务可通过 `IReplayPictureApi.GetCurrentPicture(session,width,height)` 读取当前已授权时间点。结果包括原观测身份、结构化重建（`StructuredBattle`）或战况面板、降级原因和可直接嵌入 Core 视图的 `ViewBitmap`。尺寸范围为 320×180 至 1920×1080。战斗录像前端和离线 AVI 使用同一取帧与渲染实现。独立面板可用 `new ViewComponent(key,bitmap,accessibleName)` 显示只读图像。[画面契约](../../src/Core/Public/Records/RenderedReplay.cs) · [预览与导出](战斗记录与场景重建.md#玩家预览和离线输出)

0.1.10 的 `Records.Adventure` 提供 `IRecordApi`。每个玩家按权限查询冒险和逻辑步，封存时同时固定事实、检查点和本地表现观察的成员清单。`GetResources` 返回指定时点生效的资源原件，`GetLocalObservations` 返回本机观察，`QueryContributions` 的汇总可追溯至原结算。远端迟到的归属证据只补充原步骤。[正式契约](../../src/Core/Public/Records/RecordContracts.cs)


0.1.12 的 `Records.Replay` 提供 `IReplayApi`。会话固定获准记录的范围，查询帧、拖动、导出和历史分析共享相同的逻辑序号。原实付可和本机物理牌见证对照，检查点之间的字段差异可追溯到原行动。视频范围、缺项、取消结果和输出路径由独立作业回报。[回放与视频导出](回放与视频导出.md)

这四类消费者分别需要**已发生的事实、可定位的历史状态、同一时间轴上的画面和声音、可独立推进的规则状态**。Core 先提供证据和能力查询，AuraTools 再开发录制界面、播放器、导出和 AI 分析。宿主能够提供哪些随机流、规则和隐藏字段必须逐条证明；当记录不够时，调用者能取得第一个缺口。

| 公共操作 | 输入 → 返回 | 可验证边界 |
| --- | --- | --- |
| `CaptureSnapshot(scope, perspective, purpose) → SnapshotRef`、`SubscribeEvents(filter, afterSequence)`、`QueryRecords(scope, perspective, range) → Page` | 快照含游戏构建、Core／规则及内容修订、作用域、可见字段及摘要；按冒险／战斗／行动／步骤读取展示、意图、已提交、拒绝和表现事件及有序序号 | 日志串起语义主人、实际执行单位、前后生命与盾、随机结果、来源、记录视角。缺来源、序列缺口和未观测到的随机决策均有标记；事实记录保留原值。 |
| `StartRecording(scope, perspective, channels) → Recording`、`SealRecording(recording) → RecordRef`、`GetCoverage(record)` | 封存初始快照、检查点、事件与表现时间线、可用规则和资源清单，保留未覆盖字段及区段 | 冒险历程跨读档按冒险身份、视角和战斗关联。回放只读已提交事实。原窗口退出时，所属模块可在生命周期回调内通过 CloseReplay 释放本人的播放会话，同时结束声音和未完成的导出。保存的记录不变。 |
| `IRecordActivityApi.ObserveActivity`、`ReadScore` | 本人可见的地图或战斗记录发生变化时合并通知，回合起点即时更新。只看贡献时跳过音画观察。 | 小窗读取统计范围内的有效伤害、最高一击和影响回合判定的缺口。回放、声音与资源完整度另查 `GetCoverage`。临时会话从本人开启后可核实的首轮开始。 |
| `QueryContributions(record, metric, range) → ContributionSummary` | `OutputDpt / HealthDpt / ShieldDpt` 分别以友方对敌方造成的有效损血加实耗护盾、仅有效损血、仅实耗护盾为分子。返回分子合计、分项、实际回合数、均值、统计阵营与范围、未归属项和完整度。支持按回合、玩家、执行单位、来源和实际类型展开。 | 主机按每次整轮意图批次建立 `RoundId`，按目标步骤 `StepId` 去重，迟到结果补原轮。伙伴明细在所属玩家合计计一次。全队使用相同已开始回合数，包含进行中及零输出轮。过量、限伤、治疗、得盾和主动扣盾单列。开局段独立，零轮均值为空，证据缺失返回已知分量和缺项。跨战按总分子／总分母计算。[每回合伤害统计](战斗效果结算与归属.md#dpt-的统计范围与回合分母) |
| `RequestReplay(record, perspective) → PlaybackSession`、`Seek(session, tick)`、`SetPlayback(session, state, speed)`、`ReadFrame(session, tick)`、`CloseReplay(session)` | 从检查点和记录的结果还原该时点的可见状态，给出逻辑序号与表现时间。快进、暂停、跳转共用同一回放会话 | 只还原有证据的状态区间，标出缺口及下一有效检查点，允许从该检查点继续。缺少音画素材单列。历史规则逐步再执行的能力由 `GetCoverage` 单列，需经专项对比验证。 |
| `ExportVideo(record, perspective, range, profile, destination) → Job` | 使用同一回放时间线按时间戳取画面和音轨；返回进度、缺失资源、媒体能力、取消或输出结果 | 默认导出玩家选择的连续可还原区间。仅缺音轨或装饰素材时，列出可降级项，由玩家决定继续或取消。缺状态时给出缺段及可选区间。编码器、格式、音画对齐阈值在实现阶段验证。取消释放读者／媒体资源并标记不完整产物，保留原记录。 |
| `CreateSimulation(snapshot, perspective, ruleSet, randomInput) → Simulation`、`ListCandidates(sim, actor)`、`StepSimulation(sim, candidate) → StepResult`、`CompareStep(expected, actual)`、`CloseSimulation(sim)` | 在隔离副本枚举合法动作，输入实际／指定随机结果，输出投影、资源变更、原因与未支持规则。首版玩家界面列出合法动作、单步差量、已知随机输入及首个规则缺口 | 只向决策者提供获准视角；诊断用全信息需显式能力。缺少行为、随机或私密信息时标明预测边界，不虚构胜率或完整状态。模拟和回放对实战只读。动作排序、推荐及自动出牌不在首版交付范围。 |

```mermaid
flowchart LR
    H["宿主动作与最终实值"] --> E["Core 按操作登记事实和证据缺口"]
    E --> R["检查点与封存记录"]
    R --> S["贡献统计和冒险历程"]
    R --> P["回放会话与时间线"]
    P --> V["画面与音轨导出"]
    R --> K["提取有权限的状态快照"]
    K --> I["隔离规则与随机输入"]
    I --> A["候选评估及首个差异"]
```

## 战斗时点、模板与自动战斗

| 战术与战斗试算接口 | 调用边界 |
| --- | --- |
| [Combat.Tactics · 回合计划](../../src/Core/Public/Combat/Tactics.cs) | `ForecastPlan`、`ComparePlan` 与 `PreferPlan` 复核战斗、状态印记和计划版本。比较只接受当前报告的候选，采纳只接受仍有效的对照。只更新个人提示。 |
| [Records · IReplayReviewApi](../../src/Core/Public/Records/ReplayContracts.cs) | 在本人打开的 `IReplayApi` 会话上按连续区间调用 `Review`，用 `Next` 取后续页。读取已授权的实牌、结算和规则快照，无现场读写、模型调用或播放位置变化。 |
| [Combat.Tactics · ITacticalApi](../../src/Core/Public/Combat/Tactics.cs) | AuraTools 运行模块管理本人配置、战斗问答、冒险目标和本场静默。按当前战斗和可见局面印记核对引用、离线咨询、模型请求与实牌定位。通过 `Load` 和 `Apply` 管理顾问，通过 `LoadProjection` 和 `ApplyProjection` 管理本人投影策略。`PreviewPrompt` 按顾问草稿生成咨询提示词，`TestConnection` 用独立短会话测试服务，返回可取消的操作。投影设置管理本场临时原则，投影分析中替换策略需明确确认取消。投影方案与知识包分别交换。可选的 [IKnowledgeWorkshop](../../src/Core/Public/Combat/Knowledge.cs) 绑定本机 AuraTools 会话，管理选取、资料查询、草稿、单条整理与本地分享。`SetPreference` 确认或撤回本场打法，`ReportProblem` 将当前建议的反馈写入本人目录，`OpenTraceDirectory` 从设置打开目录。`SetPilot` 仅允许本人显式授权后在单人原生战斗按当前版本开始，一键停止不依赖旧计划版本。接口不接受任意动作或外部执行指令。 |
| [Combat.Tactics · IBattleMarks](../../src/Core/Public/Combat/BattleMarks.cs) | 同一个本机 AuraTools 会话用 `Mark` 提交当前战斗、`TacticalReport.StateKey` 与一组语义标记。手牌按实牌、技能和唯一遗物按定义、单位按实例、状态按单位实例和状态定义以斜杠连接、牌堆用空标识。下一步、后续和目标连线须匹配已验证路线。最多 12 项，替换整组，释放旧凭据不会撤销新组。过期、关闭或静默时撤销。只绘制，不收输入。 |
| [Combat.TacticalKnowledge · ITacticalKnowledgeApi](../../src/Core/Public/Combat/Tactics.cs) | 内容模块登记自身职业技能、卡牌和状态的机制、版本与效果。Terrias 通过 `RegisterProjection` 提交当前持有的投影收藏登记，撤回后停用对应的个人策略入口。游戏运行时核对定义与关联职业的实际归属。可选的 [IKnowledgePublisher](../../src/Core/Public/Combat/Knowledge.cs) 支持结构化资料和 JSON 声明，带资源清单的模组也可随包注册。正文不能指定提供者或提交战斗操作。重复声明相同内容幂等，冲突拒绝，关闭时撤回。 |
| [Combat.Simulation · ISimulationApi.ExploreBattle](../../src/Core/Public/Simulation/SimulationContracts.cs) | 按当前运行时和玩家检查冻结快照。返回受步数与分支预算限制的只读试算树，见[分支语义](../Core/架构/自动战斗.md#战术顾问与投影决策)。 |
| [Combat.Simulation · ISimulationApi.ExploreOutcomes](../../src/Core/Public/Simulation/SimulationContracts.cs) · 0.1.204 | 传入当前会话、当前步候选与 1 至 32 的结果预算。逐项读取假设目标、结果与缺口，并检查是否截断。会话的当前步和随机流不变。 |
| [Combat.CardForecasts · ICardForecastApi](../../src/Core/Public/Simulation/CardForecasts.cs) · 0.1.204 | 内容模块注册带版本的职业牌直接效果。只接收本提供者的定义和只读指令。相同声明幂等，冲突拒绝，关闭撤回。读者应先检查 `FirstGap`，再查看可选的 `Estimate`，详见[结算边界](../Core/架构/自动战斗.md#同一张牌能算到哪一步)。 |

`0.1.152` 的 [CareerRule](../../src/Core/Public/Combat/Careers/CareerRules.cs) 使用 `WithCardUseAccepted()` 订阅成功使用。即使扣费为零也有此时点。按一次原行动派发，取消或拒绝没有该时点。付款、成功使用、牌面每段效果及动作返回分别保留自己的语义。独立响应等待自己的后续输入。需要原牌等待的步骤仍须显式声明依赖。

[模板卡牌声明](../../src/Core/Public/Companions/Projection/CompanionBattleContracts.cs) 的 `WithRoleTitles` 规定各语言标题，`WithRoleVariants` 按职业选择提供者已登记的卡牌行。每张新牌拥有独立变量与编译函数表，类别、目标和使用、抽取、弃置函数随初始化行确定。原模板 ID 继续识别业务来源。没有对应行时沿用模板。来源换版或失效则停止本次生成。

[IAutoBattleApi](../../src/Core/Public/Combat/AutoBattle.cs) 按提供者和本地 ID 注册策略。主机通过 `Select` 选择完整身份，默认使用 `Core/Heuristic`。策略读取当前行动者、合法候选和执行反馈，返回本次候选中的一个 ID。策略不得操作宿主。选用结果从下一次独立动作生效，提供者关闭后新动作回到默认策略。相同本地 ID 与委托重复注册保持原值，其他同名声明返回冲突。提供者只能注销自己的策略。

| 0.1.154 接口 | 语义 |
| --- | --- |
| `AutoDecision.Previous` | 当前行动者本轮上一次尝试。包含候选、定义、目标、结果与原因。拒绝、正常结算、部分生效、主要效果跳过和中断分开记录。 |
| `AutoCandidate` | 费用取本次实际扣付值。目标提供 `TargetUse`、`Friendly`、`Health`、`MaximumHealth`。同条件下已知效果跳过时可读取 `LastEffectSkipped`。 |
| `AutoActionKind` | 选项、化身与完成多选分别用 `Option`、`FormChoice`、`FinishSelection`。完成多选保留已选项。 |
| `ICardEffectFeedback.ReportSkippedEffect` | 职业处理器在当前牌效明确未生效时传入原因。多段按实际执行步骤汇总。提示文字独立显示，其他监听者的效果与支付记录照常保留。 |
| [职业规则](../../src/Core/Public/Combat/Careers/CareerActorCard.cs) | `WithAutomaticTurns` 声明可在本人战斗记录上运行的职业回调。`WithSkillCondition` 添加 BUFF 最低层数。`WithOtherHandCard` 要求存在另一张可选手牌。`SeatRestored` 只重建持续效果。 |

详见[动作循环与支持范围](../Core/架构/自动战斗.md)和[执行反馈](../Core/架构/自动战斗.md#执行反馈)。

## 共享场地与职业接口

### 0.1.22 的共享场地、原单位回合与个人入手

`Combat.BattleFields` 提供 `ICareerWorldApi`。提供者用自己的职业、原牌或原技能、对应状态和显式版本注册场地，等价重登记复用原修订，异声明须显式更新。战斗内共享一份有上限的场地。触发项可声明层数、仅不同场地时替换、只观察或在来源效果完成后再设置场地（`FieldTriggerMode.AfterSource`）。房主在原牌实际效果和已验证的原技能受理时冻结前后场地。第三方在 `CareerMoment.FieldResolved` 读取 `FieldApplication.Before/After/Disposition/Sequence`、原行动及效果步号。`ICareerWorldTurn.OriginalAction` 在该续步返回原行动和步号的组合，计次抽取沿用这份身份。房间、成员代与战斗共同限制序号范围，受益人缺前序时保留后序。原生钩点和两个产品用法见[归月专题](../Terrias内容/哥伦比娅与归家的月亮.md)。

`RegisterNextTurnBuff` 按原状态脚本与目标实物订阅下一次原单位回合。回调可读当时的 `Stacks`、`MaximumHealth`，可对原目标结算伤害、跳过回合并清除对应状态。`RegisterAuthorityRules` 允许提供者声明随共享场地或真实出牌结算的业务规则。房主提供原身、敌方快照与代次、伤害和 Buff 结算、原操作计次抽取及本人收益投递。个人抽牌复用 0.1.15 的逐批原牌区回执。UI 可通过 `GetShieldClaims/ClaimShield` 查看与提交本人领取，回执保存实际受益和盾增量。[公开接口](../../src/Core/Public/Combat/Careers/CareerWorld.cs)

回合开始时，Core 通过 `RoundOpening` 重置个人轮次，核对主机发出的当轮场地单与实值回执，再依次派发 `RoundAfterField`、`RoundSnapshot` 和 `RoundResources`。`WithStatusOffset` 指定生效状态、抵消资源和可选保护状态。来源效果在全场快照阶段读取主机固定的存活单位总量，普通或主动执行指定状态前逐次扣除资源，按实际扣除值通知持有者。对已登记的原生灼烧，Core 在每次抵消前检查持有者。生命不高于零或处于死亡状态时，仅跳过该持有者本次灼烧的抵消和执行。死亡与重生由游戏裁定。`EnemyStatusIncreased` 表示敌方发生了实际增量，由观察者各自判断是否触发。投影使用主机托管的独立战斗身份。[开轮和状态处理](../../src/Core/Combat/Careers/CareerStatusTiming.cs)

`CareerMoment.CardObtained` 表示实际取得。原意获得手牌且满手后成功进入本人牌堆时也会触发，普通抽牌被阻止和直接置入弃牌堆均不触发。

`CareerMoment.HandEntered` 由原生手牌新视图和对应实物共同证明。相同视图的重复回调只发一次，实际离手后再次抽回产生新凭据。个人回调可调整本战魔能上限、按原操作增加冒险最大生命，以及让所属玩家从现有实物手牌中选择。满手策略和手牌权限沿用现有契约。[入手机制](../../src/Core/Combat/Careers/CareerWorldTurn.cs)

权威规则可显式声明需要房主计数、原玩家展示的 `ownerStatuses`，以 `OwnerStatus` 查询原行动者在该战斗的层数。原玩家按实名回执顺序逐笔把目标层数对到本机原身，保留每笔实值和原因。`CareerFieldTrigger.HandCondition` 可指定本提供者的一张已发表牌，使原出手在本机冻结「是否持有该种牌」。`ICareerAuthorityTurn.OriginalHandCondition` 只向原房主业务回调回送布尔值。[权威规则](../../src/Core/Combat/Careers/CareerAuthority.cs)

受管状态以最新发令 ID、当时的单位代次、实际接收者与观察序号对账。房主等待该笔实值时按已受理次序处理后续请求。实际持有者对状态的清除或宿主拦截可校正该发令，后来的旧确认不能改写下一笔。原生出牌的受理数据额外携带所属玩家出手时的当前证明，公共出牌清单只发布原有公开字段。[原玩家状态证明](../../src/Core/Combat/Careers/CareerOwnerStatus.cs)

在实际付费牌的权威回调内，`OwnerStatus` 读取由房间、成员、战斗及原出牌 ID 固定的原身状态。同一原牌较早步骤造成的变化对后步可见。写操作以这些原值决定应增减的数量，按当前实际余额限幅，防止把一笔旧操作的绝对层数写回后来的状态。0.1.22 的原单位回合消费者只针对房主管理的敌人，客机本人和伙伴的抢占与回合执行归入 0.1.23 天幕适配。

相关宿主读写点和失败结果见[两个 MOD 的业务场景核对](业务场景与接口核对.md)。跨模块日志以提供者、生命周期和操作身份关联。

### 章节终局与原生领奖

`ModeRoute` 的第三个参数 `ModeFinale` 声明相邻的常规首领和隐藏首领、关键卡、三段原生对白以及按局保存的计数器初值。操作者在敌方原行动开始时得到冻结的业务注册帧。模式提供者可向具名来源 `ModeEncounter.<提供者>.<模式本地名>` 的 `ModeEncounterPoints.Act` 提交作用于原生单位和本局计数器的变更。Core 核对单位、原操作、计数器边界以及所需卡与状态定义后执行。个人手牌的销毁由真实持有人在同一原生回合按实物身份完成。

`Adventure.ModeSettlement` 提供 `IModeSettlementApi.GetSettlement(operation)`。回执包含原局、所属玩家、结局、实付基准、金币及真理的前后金额、游玩次数和处理状态。正常顺序为 `Prepared`、`AssetsSaved`、`Completed`。无法用原始凭据核实的中断进入 `NeedsReconciliation`。主机发布路线路径与对白确认，个人金额保存在玩家自己的 ModsData/AuraCore。[终局契约](../../src/Core/Public/Adventure/Modes/ModeFinale.cs) · [原生结算记录](../../src/Core/Adventure/Modes/FinaleSettlement.cs)

### Normal 模式的固定章节与敌方行动

Core API 0.1.192 的 `ModeRoute` 接受本地化章节名 `ChapterNames`。每项 `FixedRouteNode` 声明从零开始的章节、位置、原生地图和事件或关卡。第 0 至第 4 章沿用游戏每章六格的结构。原有构造函数仍可使用。同一模式的同一位置只允许一项声明。[章节契约](../../src/Core/Public/Adventure/Modes/ModeRoute.cs)

房主使用原生默认节点和候选手牌，在绘制前为每格确定锁定状态、目标及骰子。相同地图重绘或读档时保留原骰子，已选自由牌从本层手牌按实例扣除。拖动只写回自由格。房主发送地图、进入节点和战斗重试时均核对本层原始节点链。客机沿用房主下发的两个身份数组。隐藏关卡可声明 `RouteSeal`，以专用地图、不可游玩的事件及图标占位。隐藏序幕完成前，地图树的末格与同步数组只包含封印，入场由房主检查终局状态。[六格规划](../../src/Core/Adventure/Modes/ChapterLayout.cs) · [原生地图接点](../../src/Core/Adventure/Modes/NativeChapterPlan.cs)

事件卡面 `MapArt` 使用包内 PNG。Core 写入实例材质并回读成功后才隐藏原图标。固定战斗使用真实敌方定义引用的地图帧，按比例放入 160 × 238 区域，原件不可用时依次尝试待机帧和原生占位图。图像随控件换绑、销毁或冒险结束归还。[地图图像](../../src/Core/Adventure/Modes/ChapterFrames.cs)

固定事件可声明 `BeforeDialogue` 和 `AfterDialogue`，分别在事件初始化和选择继续后播放。两者接受本提供者的连续原生页，随真实事件窗口及脚本实例核对。末页使用 `ChapterScripts.FinishOpening`，多人按在场成员的回执放行。原生地图提前移动当前节点，Core 将在途事件随对白记录保存。读档只重开同一存档及进度对应的事件，沿用已读回执，无需再次推进地图。原生全员退出事件后清除标记。[对白时点](../../src/Core/Adventure/Modes/RouteDialogueGate.cs) · [续玩恢复](../../src/Core/Adventure/Modes/ChapterEventRecovery.cs)

`ModeEncounter` 声明原生敌种、特性及敌方意图。`EncounterAction` 记录原生目标、冷却、优先级和提示值，`EncounterEffect` 按原行动依次执行。所需起始状态的条件固定在本次原行动开始时，按当前状态取值的效果在实际执行时读取。原生表通过 `ChapterScripts.Story` 与 `ChapterScripts.Encounter` 使用自己当前的真实执行器；已撤场的演员、关闭的地图窗口和旧冒险无法执行新一轮的章节动作。[原生业务桥](../../src/Core/Adventure/Modes/ChapterScripts.cs) · [日耀回忆实例](../Terrias内容/日耀回忆模式.md)

`Adventure.OpeningPreparation` 允许模式按角色声明开局额度。Core API 0.1.191 支持 `WithCardPacks` 补充开局卡牌来源，并通过 `RegisterPanel` 注册本模式的整备页。Core 保管草稿、操作意图与原单，房主核对真实原件与正常结算回执后放行第一张地图。[模式开局整备](模式开局整备.md)

### 模式的初始敌人生命与普通胜利遗物

Core API 0.1.19 的 `ModeSpec.WithBattleRules(ModeBattleRules)` 保留同一声明中的开局、章节及终局。敌人的初始生命在原生难度计算后、首次写入战斗状态前按百分比计算。可选 `ModeRelicReward` 的数量、排除品级及定义作用于当前玩家的真实普通胜利窗口。事件奖励与具名首领剧情各自决定是否打开该窗口。注册与查询的作用域、版本及权限沿用模式契约。[模式战斗规则](模式战斗规则.md)

Core API 0.1.21 的 `ICareerCardOperations` 提供当前回调已选中原生单位的状态快照、原件状态变更、物理手牌弃置与护盾预览。[日耀进阶牌](../Terrias内容/日耀进阶牌.md)

Core API 0.1.23 的场地声明可登记真实团队开轮的状态与同目标的超限转换。房主冻结场地、原战斗单位及其持有者，接收持有者的真实执行回执。[灼焰天幕与场地牌](../Terrias内容/灼焰天幕与场地牌.md)

### 0.1.24 的实付卡牌钱包发放

模块通过 `Adventure.CardWalletRewards` 取得 `ICardWalletRewardApi`。用 `Register` 登记提供者本地 ID、原生卡 ID、声明版本、冒险金币和个人真理之晶申请额。两项额度均须非负，至少一项为正。同一提供者的等价声明复用修订，换版和注销须提供当前修订。对同一张原牌，已受理的效果步使用首次受理的声明。独立提供者的发放分别记账。[钱包公开契约](../../src/Core/Public/Adventure/Wallets/CardWalletRewards.cs)

房主从原生实付牌和实际效果步取出受益玩家，以原存档、玩家、提供者、声明、出牌和步号固定一单。同单重发可查回既有进度，真正的第二次效果有自己的步号。所属玩家的 `ReadOwn` 可读取申请额、金币原余额、倍率后的预计值、原生实际增量、监听返回后的余额、真理实增与当前处理原因。资格、发放与持久恢复由 Core 执行，内容 MOD 提供金额及真实卡表声明。[新月的祝福](../Terrias内容/哥伦比娅与归家的月亮.md#新月的祝福怎样核对两份钱包)

Core API 0.1.25 的 `Adventure.CareerProgression` 按提供者、本地轨道 ID 和原冒险玩家维护成长。第三方通过 `ICareerProgressionApi.RegisterTrack` 登记自己的来源卡、显示状态、职业分支与后备分支。声明包含各层收益、触发时点、原接受者、场地与数值基准；完整等价重申复用原修订，变更与撤销需提供修订。来源卡和显示状态各自只可属于一条轨道，具体卡包与掉率仍由原生候选决定。

来源卡脚本调用 `CareerScriptBridge.Progress(self)`。Core 从真实施法者、执行器和付款取得同一出牌及步骤，房主原子保存个人晋阶。职业规则可在原房主回调中通过 `ICareerProgressionSource.ReadRank` 查询原行动者的等级，通过 `PublishRankSignal` 提交已声明的具名时点。当前战斗的等级和原冒险中本人的晋阶前后值分别用 `GetOwnTrack`、`GetOwnAdvance` 读取。缺源、过期、非原拥有者、不支持的旧结构均有明确结果。[公开类型](../../src/Core/Public/Combat/Careers/CareerProgression.cs) · [两套命座的接入](../Terrias内容/哥伦比娅与归家的月亮.md)

## 职业钱包和真实伤害的续步

`WithDrawSettlement` 声明需要等本次抽牌完成的状态。仅本人实际持有这些状态时延后结算并暂停新的行动，选择过程仍可继续。`ICareerTradeTurn.ReadOriginalCardValue` 与 `SetOriginalCardValue` 以原实牌为作用域，投影使用召唤时复制的数值。`DiscardEntireHand` 用于强制清手，单张普通弃置仍遵守原牌限制。

`ICareerReactionApi` 允许显式登记收入与支出返还、真实伤害分红、目标技能、具名冒险金币交易。交易声明决定固定项、钱包及状态除数、折抵状态、付款方向及是否以真钱余额为限。Core 按原人受理顺序计算金额，核验有效原牌效果或真实抽牌轮，并读回真钱结果。`ICareerTradeTurn.SettleGold` 的回调包含同一原单的请求额、钱包前后值与原状态。`IsOriginalPlayerTurn` 核对本体轮次，`HandArrival` 区别同一物理牌的不同入手。注册变更后，已付款动作沿原声明完成。参见[奥莉米娅结算](../Terrias内容/奥莉米娅与虚假的黄金梦.md)。

<a id="普通冒险个人开局"></a>

模式菜单、运行期派发与记录标题使用同一份模式身份。`ModePlan.IsExternal` 表示当前模式由原生或外部 MOD 接管准备与启程，房间成员读取同一判定。已标记的 Core 模式在提供者缺失时返回来源不可用，互相矛盾的证据返回归属待核实。

### 随冒险恢复的内容

同一内容会话通过 `IAdventureContentApi.RegisterAdventureBlessings` 登记本来源应授予的固定祝福。Core 按原角色和祝福身份核对，避免重复授予。声明随会话释放。

## 世界推演自定义开局

`IOrdinaryStartApi` 由能力 `Adventure.OrdinaryStart` 提供。`GetOwnStart` 返回普通大厅本人可用目录、已确认的方案、存档身份与修订。`Submit` 校验同一存档、槽位、本人准备状态及预期修订。房主提交直接落盘，客机取得可观察的具名动作回执，只有实际连接所属玩家可以设置自己的方案。`Observe` 通知本人投影变化。选项的空引用表示沿用原生，空列表表示显式清空；角色和使魔可独立选择随机。原方案的首次揭晓身份随原角色存档保留。

`IConfiguredStartSupport.Inspect` 提供名称和来源说明，`RegisterPreparation` 在准备时读取本人已应用版本。`IStartSelectionApi.RegisterRandomOption` 单独注册天选入口。房主分别确认职业和使魔范围，启程才揭晓，重试保留未修改项的揭晓结果。

`IConfiguredStartApi.ReadCatalog()` 按用途返回候选及静态展示信息。职业和使魔遵守本人资格，卡牌和遗物允许未启用包和未解锁内容。展示只取表格和已有缓存，不实例化卡牌或执行脚本。`ReadCatalog(false)` 用于准备时的资格核对，省略展示信息。`ReadBaseDeck()` 返回原生固定起始牌序，不推算属性奖励。

`RegisterProfile` 按会话注册，多个来源同时启用返回冲突。`ConfiguredOpening` 保存一次准备所采用的个人版本，按最终职业提供卡组和遗物，本机只对新角色应用一次。预览与发放共用 [OpeningEquipment.Resolve](../../src/resource/UnityProject/Assets/Core/GUI/OpeningEquipment.cs)，按顺序跳过失效项和重复遗物，返回跳过位置、装备数量和整栏失效标记。详见[自定义开局](../AuraTools功能/业务与流程.md#自定义开局)。

个人文件服务的 [IPlayerJsonExport](../../src/Core/Public/Files/PlayerJsonExport.cs) 在当前提供者与本人目录导出最多 2 MiB 的 JSON 对象。调用方提供显示名，Core 在运行数据根目录下的 `Exports/Json` 中生成新文件并返回文件名。导入使用 `IPlayerJsonFiles` 选择文件，由声明方核对格式和业务范围。用户主动关闭文件选择框时，通过 `FileSelection.IsCancelled(error)` 区分取消和读取失败。

## 运行诊断

**已确认 · Core 0.1.139**。在模块激活时用 `ICoreSession.GetService<T>()` 获取服务。Core 按真实会话填入提供者与模块，作用域结束后旧句柄失效。协议类型见 [Logging.cs](../../src/Core/Public/Diagnostics/Logging.cs)，启动与数据流见 [日志与运行诊断](../Core/架构/日志与运行诊断.md)。

| 接口与能力键 | 调用约定 |
| --- | --- |
| `ILogEventRegistry` · `Diagnostics.LogEventRegistry` | `Register(LogEventSpec)`、`Update`、`Unregister`。同一提供者和本地 ID 共享定义。`WithSystemAlias` 返回带检索别名的新声明。系统名、别名、等级、类别、可见性、聚合策略及完整字段定义相同即可幂等复用。冲突返回 Conflict，保留原声明。只有唯一持有者可以更新。注销按所属模块移除，已捕获事件保留原定义 |
| `ILoggingApi` · `Diagnostics.Logging` 与 `IModuleLogger` · `Diagnostics.ModuleLogger` | 先用 `IsEnabled(id)` 保护计算，再用 `Emit(id,context,fields)` 提交当前作用域的声明字段。Count 接受 int 或 long，Number 接受有限浮点数，Flag 接受布尔，Identifier 脱敏，Code 限定声明词表。字段缺失、越界或类型不匹配返回 InvalidInput。未持有声明返回 NotAuthorized。关闭采集时跳过输出 |
| `ITraceApi` · `Diagnostics.Trace` | `BeginTrace(scope)` 返回本机追踪标识。跨续步用 `LogContext` 传递，按实际情况附已有事务、父事务、步骤和修订。追踪标识不能作为写权限或去重凭证 |
| `IPerformanceApi` · `Diagnostics.Performance` | `Enabled` 和 `Measure(scope,metric,count,milliseconds,bytes)`。数值非负，按模块、作用域与指标汇总。独立性能采集默认关闭 |
| `IDiagnosticQueryApi` · `Diagnostics.DiagnosticQuery` | `Query(scope,filter,after,limit)` 组合筛选最低等级、类别、系统、提供者、事件、追踪与操作。默认 40 行，范围 1 至 128。公开元数据裁剪后分页，过期游标返回 StaleRevision |
| `IDiagnosticSettingsApi` · `Diagnostics.DiagnosticSettings` | 本机 AuraTools 会话可用 `StartTrace` 和 `StopTrace` 设置临时范围。五分钟、下一场战斗、当前冒险或界面期满自动停止。其他提供者不能开启全局追踪。持久偏好仍走设置服务 |
| `IRuntimeDiagnosticsApi` · `Hosting.Diagnostics` | 兼容 `GetHealth`、`QueryDiagnostics` 与 `InspectView`。用于模块状态、脱敏事件及当前可读界面的绑定和来源修订。游标绑定运行身份、装载代次和本地序号 |

公开查询不返回原始文件正文。个人事件与开发范围事件经过本机偏好和可见性校验，聚合结果沿用原事件可见范围。日志只承担观测，业务结果以主机回执、事务参与方和记录服务为准。

## 原玩家战斗记录与状态交换

在原生出牌或受控选择回执中，将 ICareerTurn 转为 ICareerRecordTurn。PersonalRecordReady 在此玩家、战斗和原冒险身份均可核对时通知一次。AdventureIdentity 和 Player 给出记录所有者。ReadRoleRecord 返回本提供者角色字段，WriteRoleRecord 核对原正文后写新正文。CaptureStatus 与 RestoreStatus 接收排除的状态 ID 和选定字段，持有者须是本人原生战斗单位。RestoreStatus 可在同一步将当前本人战斗牌替换为已声明的定义。AvailableHandSlots 扣除正在入手的牌，Strike 采用当前原选目标。具体原牌见[千面诸我](../Terrias内容/千面诸我.md)。

声明通过 CareerRule.WithPersonalRecords 明确登记各字段，正在使用同一字段的第二项声明返回冲突。SubmitRoleRecord 接收原行动、预览时的正文、拟写内容，以及可选的原身状态更改和战斗牌替换。返回成功表示本人已记录本次实际效果。GetRoleRecordReceipt 返回房主已核实的操作、未确认笔数及对账原因。PersonalRecordSettled 通知原档双章已完成磁盘回读；后续恢复只传递已有结果，身体效果由原操作执行一次。

### 本源阈值与原玩家战斗

`CareerRule.WithOriginMilestones` 声明本角色表属性、阈值与本提供者登记的原生祝福，可对任意职业生效。Core 在同一人的原生冒险文件封存授予和原件，已退役的原件保留历史。其他机制核对整份角色的期间，房主延后发放，客机延后应用投影。

战斗回调可读取 `IOriginBlessingTurn.HasActiveMilestone`。在原开战回调用 `AtMilestoneOpening` 绑定本人的原始祝福实例和一个具名步骤。凭据迟到时，Core 仅向原战斗中仍有效的步骤补交。检定骰和数值骰提供真实结果与奖励两列，`SetRoll` 只在所属玩家的同一次有效掷骰窗口写入。牌与火漆经原生入手和满手逻辑，胜利恢复经本人的原生胜利实例结算。

## 原玩家职业化身

ICareerFormTurn.AvailableForms 按本地真实职业表与解锁状态返回可借用职业；GiveFormCard 将所选职业绑定到本提供者的单张物理模板。HasFormCard 检查原人、原物与战斗，EnterFormCard 在原出牌的成功实效步和付款回执一致后启用。ReleaseForm 只释放本提供者的载体。职业声明可接收 FormFirstEntered、FormSuspended 与 FormResumed，在相应原人上准备、暂挂、恢复职业专属状态。详见[百变与战斗化身](../Terrias内容/百变与战斗化身.md)。

### 原生附魔与本人获得状态

`ContentKind.Enchantment` 可登记或查询原包 `Data/EnchTag` 的原生附魔。ID、当前包所有者、同名声明和可见性沿用内容目录契约。原生附魔的卡包条件、购买资格与实际卡牌选择由宿主处理。职业业务时点 `CareerMoment.ReceivedBuff` 绑定战斗中本人的具体原生身体。Core 在实际增加 Buff 后传出定义、`SettledBuffDelta` 与 `SettledPolarity`。同一笔施加自己时，施加方与接收方可以各订阅自己的时点。队友显示代理及相同 ID 的新身体不能代替原接收者。产品用例见[日耀附魔与源核](../Terrias内容/日耀附魔与源核.md)。

## 普通冒险的个人商店

能力 `Adventure.PersonalMarkets` 的 `IPersonalMarketApi.Register` 登记地图原行、建筑目的地、卡包、遗物稀有度、槽数与真理价格。等价声明复用修订，显式更新和注销校验原修订。房主封存本次冒险的来源与价格，每位成员仅获得自己的货架。首章候选以提供者和商店身份排序，保留休息处与先占的商店位置。[个人商店契约](../../src/Core/Public/Shop/PersonalMarket.cs)

### 循环模式的原卡标签

`ModeExpedition.WithCardRules` 配置永久新牌的收牌标签、跟踪与临时标签和阈值。每份原操作按存档、模式、本人及实物 GUID 对账。原生出牌成功时按该物理实例计一次。幸存的永久牌跨场保留未满的计数，暂时标签随本场结束。具体原生节点与触发条件见 [循环模式焚毁与裂痕](../Terrias内容/循环模式焚毁与裂痕.md)。

## 原生使魔特性

能力 `Companions.FamiliarBattle` 提供开场标记与实效转换。`IFamiliarBattleApi` 的注册、更新和注销均按提供者身份与修订核对。原灼烧完成时，受益方必须持有开场真实标记。傀身依附于原生状态，其他合法来源也可授予。`CareerMoment.ActionCommitted` 对应本人原牌已付款且提交成功的单次动作。[使魔规则与状态转换](../../src/Core/Public/Companions/Familiars/FamiliarBattle.cs)

## 原持有者的回合末状态

战场服务可查询 `ICareerRoundEndBuffApi`。提供者用自己的职业声明、原生状态及有序目标状态列表登记效果。Core 在原持有者实际结束回合时取层数，按声明顺序施加。客机伙伴由双方的原行动批次与本人状态合流，销毁原身体或清除原状态后旧回调失效。[回合末契约](../../src/Core/Public/Combat/Careers/CareerWorld.cs)

## 已付款卡牌的个人检定奖励

`Rewards.CheckedCardPrizes` 提供 `ICheckedCardRewardApi`。注册和更新把原卡、阈值、遗物阶数、未获优先及具名排除固化到提供者的修订。Core 为一笔原付款使用第一个成功效果步及本人的原生检定，原冒险批准后才实际交付。可按本人冒险查询原出牌、骰点、遗物真实栏位与抽牌回执。原件矛盾时返回待核原因。[契约](../../src/Core/Public/Rewards/CheckedCardRewards.cs) · [原生流程与验收](../Terrias内容/幸运大奖B与检定奖励.md)

### 职业牌供伙伴投影执行

下述接口适用于[现有伙伴载体](伙伴投影与精灵收藏.md#伙伴执行与玩家队友)。[魔女投影的队友设计](../Terrias内容/魔女投影与原生伙伴行动.md)尚未在该接口中实现，不能据此限定自动战斗的可用牌。

提供者通过 `CareerRule.WithProjectionCards` 登记本职业允许投影的卡和具名版本的效果。原牌脚本通过原有 `Use`、`Prepare` 接点调用。Core 将原行动和场地结果交给 `CareerActorCard`，提供者可操作该行动体、其相对目标和当下手牌。真人牌和投影牌可共用同一份公式。本次已受理的动作按原版本完成；新的动作只采用当前有效的声明。全部等价提供者均已退出时返回原牌不可用。参见[投影流程](../Terrias内容/魔女投影与原生伙伴行动.md)。

## 使魔个人培养

### 精灵意图目录

0.1.146 在已有服务对象上增加以下可选契约。调用方应先判断接口是否可用，缺失时停用对应动作。个人资产由本人维护，联机战斗继续按主机接纳的出战资料执行。

- 收藏索引可转为 `ICompanionProfileIndexApi`，一次读取个体、培养与默认携带位，缺少成长时保留空值。
- [CompanionRule.WithOwnerAttachment](../../src/Core/Public/Companions/Projection/CompanionDevelopmentContracts.cs) 仅用于出战声明。每名原玩家最多一只随行伙伴，不占普通伙伴阵位或玩家队列。房主核验该声明、原玩家与当前出战记录，普通伙伴仍按宿主容量申领。仅使用捕获形态不会取得随行资格。
- 出战培养服务可转为 [IEquipmentChangeApi](../../src/Core/Public/Companions/Projection/EquipmentChanges.cs)。`PreviewUnequipped` 计算全身无装备基准，`PreviewRemoval` 只预览指定部位的卸下效果，`PreviewEquipment` 预览穿戴或交换。三者只改读取副本。单件卸下与换装共用 `AcceptEquipment`，按原个体、装备和修订复核。交换要求两人同部位都有装备。受理时同号同输入返回原回执，过期预览须重新比较。
- [CompanionRule.ForExistingOnly](../../src/Core/Public/Companions/Projection/CompanionDevelopmentContracts.cs) 限训练和装备声明使用。拒绝新增训练等级或签发新实物，保留既有回执、训练等级和装备。此标记参与登记等价判断，不改变战斗校验所用的数值签名。
- 装备服务的 `IEquipmentPresetPreviewApi.PreviewPreset` 和归元服务的 `ICompanionGrowthPreviewApi.PreviewGrowth` 在收藏副本中重算出战资料。前者与应用预设共用槽位替换和占用校验。后者核对目标修订、点数上限与材料资格。确认操作仍使用原写入接口和对应修订。
- [EquipmentDrawState](../../src/Core/Public/Companions/Projection/EquipmentDrawContracts.cs) 返回当前表的抽取数量、费用、保底与定轨概率。`Truth` 仅在本机钱包与请求人一致时提供，空值表示不可用。`Pending` 和 `LastCompleted` 分别指向待恢复和最近完成的原单。恢复与查询都使用原操作号。
- 使魔培养服务可转为 [IFamiliarHistoryApi](../../src/Core/Public/Companions/Familiars/FamiliarHistory.cs)。按本人、计划与伙伴查询图鉴及往轮。缺少历程时返回空集合。候选来源缺失时 `PendingUnavailable` 给出原因并禁止该项选择。`FamiliarSpecies.WithArchive` 可补充本提供者计划的名录及缺省名，两项均参与登记等价判断。省略时沿用培养表与已有本体。
- `GetOwnRoster` 和 `GetRunSnapshot` 的 `Partner` 对已登记的原生数字行返回游戏的完整编号。培养表内解锁标识不参与伙伴身份。档案、形象、图鉴和编辑操作应使用返回的编号。已出发的原局和在途结算保留原存储身份。详见[培养记录与往轮](../Terrias内容/使魔个人培养与最终祝福.md)。

精灵个人资源另有 `Companions.Ascension`。出战成长声明用 `WithAscension` 提供星级和分配规则，`ICompanionAscensionApi` 提供本人材料预览、逐单确认与复核、锁定和本源分配。消费、归还装备和材料的原捕获终态同存；原已受理出战沿用自己的完整配置。[归元契约](../../src/Core/Public/Companions/Training/CompanionAscension.cs) · [规则与算例](../Terrias内容/精灵归元与本源分配.md)

同属个人收藏的培养能力 `Companions.Training` 提供 `ICompanionTrainingApi`。提供者用 `CompanionTrainingCatalog` 登记两份按版本与摘要核实的种族培养、元素原表。前端用 `ListCollections`、`GetTraining` 读取本人的个体和可用配置，`EquipIntent`、`EquipPassive` 需要个体修订及意图号。`Element` 是原种族、变体和原表版本确定的只读值。房主拒绝与原表不符的出战元素。各次出战的真实身体、已学习来源、原行动和受益人另有房主核对。批量首发使用 `GetBirthProfile` 核对原种族、原初始技能、被动和实战元素处理器是否齐备，缺项返回具体原因。[精灵个人培养与实战被动](../Terrias内容/精灵个人培养与实战被动.md)

`IBoundedShieldClaimTurn` 可从实际受理的 `ICareerAuthorityTurn` 获取。提供者以具名渠道、作用域和上限登记领取项。超过上限时，最早的候选进入 `ShieldClaimStatus.Settling`，其原超时受益人回读实值后封单。未设上限的原调用沿用既有行为。

`ICareerElementTurn.Element` 与精灵意图共用提供者发布的同一反应表和步骤。按附着顺序匹配第一项，消耗附着，执行主伤害、衍生伤害、附加状态和结晶。调用者获得反应修正后的主伤害，按每次反应的原目标、场地与步骤结算职业收益。不同战斗身体的计数独立，投影在召唤时复制生效计数和成长分支，之后只参与战斗内的收益与触发。[职业元素步骤](../../src/Core/Companions/Elements/CareerElementSteps.cs)

`CompanionTrainingCatalog.WithElementReactions(PublishedResourceRef)` 增补第三份签名文本，声明有向反应、按顺序匹配的附着、原状态、原场地及领取渠道。战斗中的每个实际伤害段按原出手者和受益身体分别送交，近身原生调用与远端实值均可按原槽追查。原结晶可从 `ICareerWorldApi.GetShieldClaims` 查询和领取。[精灵元素攻击与原始反应](../Terrias内容/精灵元素攻击与原始反应.md)

`ICompanionIntentApi` 对应能力 `Companions.IntentCatalog`。提供者登记自己的已发布资源，可以使用原回执显式更新或撤销。物种与变体查询返回原种族的攻防权重、候选、回退项和资源身份。实际战斗按选择时的出生代、原技能与目标处理多槽出手，等待恢复、实付和冷却归房主确认。参见[精灵原生意图与种族倾向](../Terrias内容/精灵原生意图与种族倾向.md)。

Companions.FamiliarTraining 提供 IFamiliarTrainingApi。提供者登记已发布种族和祝福权重表，Core 冻结原冒险的个人快照。界面可读取本人长期培养、提交原候选、改名、确认重生。每笔提交检查本人、作用域和预览修订，胜利经验使用原生战斗编号幂等提交。[培养契约](../../src/Core/Public/Companions/Familiars/FamiliarTraining.cs) · [流程与验收](../Terrias内容/使魔个人培养与最终祝福.md)

职业牌的 `WithProjectionCards` 重载可声明需要即时实值的目标组，原重载按全体原目标核对。房主在原生付款前验证这些身体的写入权，并通过游戏原生连接向其他有明确接收者的身体发送普通状态指令。由同一回调发起的原件移除、读数和转换，须以实际持有者的实值结算。参见[召唤归属与原生执行席](../Terrias内容/魔女投影与原生伙伴行动.md#客机召唤与房主执行)。

## 使魔开场的个人收益

`IFamiliarTrainingApi.RegisterOpeningBenefit` 将本提供者培养表中的一个效果类型绑定为原持有者的状态、护盾或治疗。等价注册共用，显式更新与撤回作用于后续战斗。真实战斗开始后才出现的提供者从下一场生效。

本人从已封存的出发本体上报本局祝福。房主按真实连接、原角色和原冒险已确认的使魔选择保存入场记录。开场时房主固定原生身体和声明，依每项祝福的原始顺序给各自持有者发具名单据。状态还固定原表、发布来源及实现摘要。持有者复核自己的原身体与版本，施加后报告状态、护盾或实际生命的前后值。战斗撤销、受益身体替换或来源不能复现时保留具体回执。

### 个人回合获牌的难度规则

通过 Combat.Difficulties 取得的服务可扩展为 ICardGainDifficultyApi。提供者声明原 Hard、各级物理 Buff、随机临时诅咒门槛、下一笔费用和结束个人回合的门槛。Core 固定受理该回合时的声明、原生角色及视图，按实体标识去重，并以准确的玩家本地 Buff 核对实层。两个不同规则同轮争用一个原计数 Buff 时，报告来源冲突，其他独立计数仍可使用。取消或未付的卡不会消耗已接受的下一次加费。原回合结束时释放其临时费用和计数。[公开契约](../../src/Core/Public/Combat/Difficulties/CardGainDifficulty.cs)

`FamiliarTraitBinding` 还支持本人抽牌、生成原牌、为生成原件附加运行时标签、房主随机敌人状态，以及一项等概率的个人收益。提供者通过 `FamiliarOpeningOption` 声明状态、百分比治疗和回能的可选项。Core 将选择与原开场绑定，实际持有人使用同一笔手牌操作处理原生溢出并保留原单。敌人由房主写，原牌、治疗和能量由本人写。[开场示例](../Terrias内容/使魔个人培养与最终祝福.md)

### 使魔胜利分红

`IFamiliarTrainingApi.RegisterVictoryGold` 将提供者培养表中的具名效果绑定到原玩家的金币。同表多项收益先求和。房主使用原冒险的胜利凭据和个人出发选择受理，玩家从原钱包得到一笔原生实收。更新或撤回只影响之后新进的战斗。接口共用 `Companions.FamiliarTraining` 能力和既有冒险钱包回执。[胜利分红契约](../../src/Core/Public/Companions/Familiars/FamiliarVictoryRewards.cs) · [玩家流程](../Terrias内容/使魔个人培养与最终祝福.md#胜利金币)
# 原持有人回合的状态换算

`IHolderRoundStatusApi` 提供 `Register(HolderRoundConversion)`、`Update(spec, expectedRevision)` 和 `Withdraw(id, expectedRevision)`。注册标识由提供者与本地 ID 组成，规则冻结版本、三种具名状态和正除数。持有状态的实际 Lua 行在 `ApplyScript` 调用 `CS.Aura.Core.Combat.Careers.HolderRoundStatusBridge.Apply(self)`，在 `ClearScript` 调用 `Clear(self)`。原监听位置驱动个人或非玩家的真实开轮。房主签发该原动作的指令，每份状态由真正持有它的进程观察或写入，订单可与该场的原始事实对账。[原生接点和例子](../Terrias内容/残光病兆.md)

### 来自本人出发快照的额外选牌

`IFamiliarTrainingApi.GetRunEffectAmount` 返回原冒险、本人、培养表及效果类型对应的金额合计。提供者在 `BattleRewards.EntriesReady` 的已提交续步中调用 `IRewardApi.AppendNativeCardChoice`，以本地具名行关联一次原生发牌候选。实际候选、刷新与退出换算由原奖励窗口管理。[奖励接口](../../src/Core/Public/Rewards/BattleRewardContracts.cs) · [玩家示例](../Terrias内容/使魔个人培养与最终祝福.md#胜利宝箱中的额外选牌)

## 战斗场地与地图节点的个人外观

分层外观用 [BattlefieldAtmosphere.WithLayers](../../src/Core/Public/Presentation/MediaContracts.cs) 声明。主图和图集来自同一提供者，限同一具体场地。主图依赖固定版本和摘要的内部图集，独立徽章使用同一提供者的内部 `BuffIcon`。两者分别核对资源用途和对象。内部资源不会单列为外观选项。

`BattlefieldLayers` 以 1600 × 900 设计画幅声明落脚线、最多九个裂隙中心、可选光源及分段阈值，并指明地面是否保留原生倒影。`BattlefieldLayers.Water` 绑定一至九个 `BattlefieldDetail` 锚点。`Petals` 按声明顺序绑定水面花朵，`Stars` 按纵深绑定浮石。坐标以左上角为原点，尺寸按设计像素填写，水莲必须位于落脚线或其下方。水景复用内部图集和原生倒影，运行时着色器由 Core 持有。

`BattlefieldAtmosphere.WithStatus` 为同一提供者的默认场地声明绑定 `BattlefieldStatus`。即使没有图集或个人关闭场景也可单独声明和展示徽章。四语标题下方最多三行说明，`{n}`、`{percent}`、`{bonus}` 分别取共享层数、当前治疗百分比、满层追加量。可附满层专用说明及 `BattlefieldReactions` 的感电、绽放、结晶短名。单层省略计数。背景和徽章分别持有，图标缺失时可用场地名代替。

场地提供者、上限与治疗参数随房主当前场地投影送达，不授予本地资源使用权。场地修订只跟随实际场地或层数变化。反馈序号独立记录每类最近发生时点，投影合并期间保留不同种类。开轮按原战斗、场地修订、轮次和许可汇总真实正增量，同轮迟到回执只可在冻结后 1.5 秒内补一次反馈。元素反应按判定时场地快照核对结算时的当前场地。重连只建立新基线，按反馈类型分发给对应界面或景层。月反应仅由场地徽章依次显示静态名称，不向景层派发。界面生命周期不写入战斗状态。

用 `VisualPose.Battlefield(scope, subject, source)` 把指定场地的可用候选交给 [Core 预览器](../../src/Core/Presentation/Media/FieldPreview.cs)。作用域来自查询该候选时的个人设置上下文。预览在独立画面中绘制，按当前光效强度与减少动态设置展示素材。换绑、撤回或同图更换声明时重新验证对象、声明及依赖，保存时通过 `MatchesSource` 再核对来源。预览不产生场地回执。

`PresentationSlot.BattlefieldBackdrop` 的对象键为正式场地 ID，`MapNodeArtwork` 为正式 Map 行 ID。两个位置复用 `IPresentationApi.RegisterPresentation`、已发布资源、本人偏好、来源冲突裁决和更新/撤销契约。场地可用 `WithAtmosphere(new BattlefieldAtmosphere(...))` 附加原色、强调色、粒子样式及不超过36的数量。颜色采用 `#RRGGBB`。地图按原窗口和节点定位，图片长宽比及透明边距用于适配节点卡面。缺少图片或房主场地证据时，保持原生显示。[三种场地与次元商店](../Terrias内容/场地与地图节点美术.md)

### 穿戴套装参与真实行动

装备提供者在原祈愿声明的 `EquipmentBattlePlan` 上调用 `WithIntentEffects()`，从同一受管资源中的 `sets[].bonuses[].effects` 读出每条门槛、处理类型、金额及次要参数。房主按精灵的所有者、具体个体和本次穿戴冻结规则；受益身体的持有人回报真实命中或开轮写入。提供者可从 `ICompanionBattleApi.GetDeployments` 的 `SetStatuses` 查询原部署的当前层数及上限。撤销声明影响后续部署，本场已签的原单和收回原件归本次战斗。[玩家示例和十二套门槛](../Terrias内容/精灵穿戴属性与行动顺序.md)

## 祝福、战斗状态与敌人图鉴图标

`PresentationSlot.BlessingIcon`、`BuffIcon`、`EnemyDictionaryIcon` 采用原祝福、状态和敌人的完整行 ID。`PresentationDefinition.WithIconFrames(frameSeconds, followingFrames)` 将主资源作为第零帧，按声明顺序循环后续图片；同一地址可在多个位置重复。支持 2 至 64 帧，间隔 0.05 至 10 秒，单幅图片可以直接登记。一个序列具名为一个选项。资源齐全、当前玩家允许并且控件仍属于同一原件时才绘制。玩家可以关闭逐帧播放并保留本人选定的静态首帧。[使魔与首领图标](../Terrias内容/使魔与首领的原生逐帧图标.md)

### 使魔命中收益

`IFamiliarTrainingApi.RegisterHitBenefit`、`UpdateHitBenefit` 和 `WithdrawHitBenefit` 将提供者出发培养表中的一类效果绑定到真实玩家对敌人的一次伤害。支持每回合首次命中附加状态、首次命中按原伤害输入追加，以及按出手者原状态层数追加。提供者声明处理种类及追加伤害类型，原祝福条目给出金额与状态名。注册身份由培养表和效果名组成，等价声明共享，显式更新核对原修订。一次原命中已经取得的声明用于完成其续步。战斗关闭释放命中记录。[公开契约](../../src/Core/Public/Companions/Familiars/FamiliarHitBenefit.cs) · [玩家流程](../Terrias内容/使魔个人培养与最终祝福.md#五项实际命中祝福)

## 原玩家行动与使魔出发效果

`IFamiliarTrainingApi.GetRunEffects(scope, plan)` 接受本人当前冒险或它的真实战斗，返回出发时已获的祝福、该祝福内的效果序号、原值和只读参数。缺少原个人文件、房间准入或原版规则时返回具名错误。`ICareerOriginalPlayerAction.PlayerTurn` 提供付款时已确认的原玩家回合号；在 `ActionCommitted` 回调中，`FirstCommittedAction` 表示本笔是同一原玩家该轮第一次真实提交。`ICareerLocalBody.IncreaseBodyMaximum` 在原角色和活体仍匹配时增加当前生命上限并调用宿主状态刷新。[使魔培养契约](../../src/Core/Public/Companions/Familiars/FamiliarTraining.cs) · [原行动契约](../../src/Core/Public/Combat/Careers/CareerRules.cs) · [晨星与灵光](../Terrias内容/使魔个人培养与最终祝福.md#灵光摘星与每-30-点星辉)

### 一次实际掷骰的个人调整

`PersonalDicePoints.Adjust` 通过 `IRegistrationApi.RegisterHook` 接受合法原骰的一次性数值变更。`PersonalDieRoll` 带原冒险和可用战斗、本人、骰种、原技能、原结果及加值。每个提供者按来源返回有符号增量，Core 对成功项求和并一次写回结果与加值两列，溢出保留原结果并记原因。第三方祝福和原角色的数值或检定牌可共用该时点。快照随本次原掷骰结束，注册随模块关闭。通过数值和检定两种真实调用检查，原人数值骰、同批多个原骰和异步登记的原监听各有对应的执行器。[玩家算法](../Terrias内容/使魔个人培养与最终祝福.md)

### 地图顶栏和原生保险箱入口

游戏构建 25641160 的 `Witch.dll` 由 `MapSelectUI` 管理候选牌和铺牌，由 `TopBarUI` 提供原生按钮组。使用 [GuiMapEntry 与 GuiMapTool](../../src/Core/Public/GUI/MapControls.cs) 注册本局功能。提供者、本地 ID 与当前冒险共同定位一次交互。

| 声明 | 行为 |
| --- | --- |
| `GuiMapEntry` | 默认加入 `MapTopBar`，按顺序从原生组向左排列。选择 `MapAction` 时，使用顶栏下方的临时文字按钮。未提供图标或读取失败时显示名称。 |
| `GuiEntryState` | 标题、提示和图标可随状态变化。提示缺省沿用入口名称。禁用原因非空时拒绝提交。正数表示可操作数量。状态回调只读取，提交时复核。 |
| `GuiMapTool` | 默认加入 `Core/Toolbox`，限定本局地图。直接动作成功后收起，具名小窗挂载本模块的 `FloatingDetail`。仅声明 `WithBrowsing()` 的小窗可在普通浏览页继续查看。 |
| [GuiAdventureReader](../../src/Core/Public/GUI/FloatingButton.cs) | 将跨阶段的阅读入口登记一次，配套视图登记为 `Runtime` 的 `FloatingDetail`。Core 用当前实际的 `Lobby`、`Adventure` 或 `Battle` 作用域调用打开、渲染和操作。允许在商店浏览。打开和退出回调只读，可查询、订阅、刷新或归还订阅。写操作须由有效界面上的玩家操作触发。 |
| `ModeSpec.WithMapControls` | 声明具名功能和本提供者的撤离图标。默认空集合，第三方可显式接入。展示字段不改变原存档玩法修订。 |
| `GuiWindowKind.MapWindow` | 冒险作用域中挂载到 Overlay，地图被遮挡时暂停显示。确认、取消和焦点沿用 Core 的窗口栈。 |

同一作用域的等价声明复用注册结果。动态状态委托也参与入口等价判断。提供者使用当前句柄更新、刷新或注销。每个工具只控制自己的可见性。当前没有可用工具时收起该工具箱。

[冒险工具箱](../../src/Core/GUI/Runtime/AdventureToolbox.cs)由 Core 持有。仅确认当前模式为原生【世界推演】时，`Core/Toolbox` 及其工具才有可用路由。客机等待当前房主的模式身份。其他模式即使沿用 `Normal` 基础流程也不显示。

切换阶段先作废原输入并退出旧工具，再用当前玩家、提供者和工具修订复核仍选中的阅读入口。只有 `GuiAdventureReader` 可随阶段重新打开。房间管理、领取和其他一次性操作均不重放。即使战后回到同一个地图作用域，原按钮和旧视图也不能提交。第三方单独登记的 `GuiFloatingButtonSpec` 仍受其原生页面和作用域限制。

通过 `IMapVaultAvailability.MapVaultDisabledReason(adventure)` 读取按钮禁用原因，空串表示当前没有已知限制。`IMapVaultApi.OpenMapVault(adventure)` 提交时重新核实本人、原地图、顶栏和角色结算，无法核实时返回原因。窗口已经打开就复用。转场、作用域结束或其他来源接管时释放持有关系。[玩家入口](../AuraTools功能/业务与流程.md)

构建 25641160 的 `Witch.dll` 在 `SafeBoxUI.PutItBack` 中先改取出标志或次数，再检查两组容量。`CreateItem` 可能将进入备用区的卡标为主牌组。重开时 `ShowHadItems` 还会从未合并的原库存建行，卡牌和遗物都可能丢失原件标志。

原生前置通知无法取消方法。Core 在地图入口持有的保险箱中，过滤已经暂取或丢弃的原行，对 `PutItBack`、`PutIntoStore` 和 `LoseItem` 做提交前校验。按同一实物在身上两处、原库存和出入暂存列表中的出现次数恢复行标志。取卡时主备均满、来源不唯一或旧窗口已失效时拒绝。程序转移回执保留拒绝原因。实际转移、额度和最终合并由游戏执行。

### 地图领取与商店续办

`ShopReceipt.Continuation` 给出下一步。普通回执和已结束订单默认为 `None`。`Reveal` 表示尚未付款的首次展示，仅由原购买流程办理。`ReconcilePayment` 先核对付款证据。`Choose` 表示已付款，可以继续选择。`ResumeDelivery` 仅续发已选定的内容。三种续办都使用原操作身份。角色正在整备、等待本层发放凭据或尚未同步时，自动恢复、排队激活和确认均须在写入前复核。受限时保留原单。

共享库存由房主逐笔裁定。丢失回执时保留原实物、原受益人、原修订和原意图。已受理但尚未看到到账记录时，客机可单独请求本局库存。只有明确提供整批替换回调的通道接受这种请求。房主按实际连接、房间、成员和作用域定向发送，客机收齐同一批次才替换旧库存。此操作不执行领取。

【领取】使用本人的原交易与主机共享库存。已付款商品沿用 `ResumeChoice` 和原操作身份。申请共享物品携带库存版本、实物身份、受益者和意图，主机按受理顺序核验。受理回执与受益人实际到账分别展示。

### 职业技能的实物完成点

第三方可用 `PresentationSubjects.CareerSkill(careerId, skillId, completion)` 为 `SkillScene` 指定原生职业和技能。`SelectedDeckCardEnteredHand` 对应原玩家选中的卡经过原队列进入实际手牌控件，`HandCardTransformed` 对应原手牌同槽控件取得新配置。同一技能执行的一组原件共用一次演出。注册来源、个人选择、可播放原件与跳过回执沿用 `IPresentationApi`。[官方技能与美餐演出](../AuraTools功能/随包技能与美餐演出.md)

### 使魔在原敌状态与死亡后的收益

`IFamiliarTrainingApi.RegisterStatusReaction` 登记本人出发方案中的具名效果。`MultiplyOriginalGrant` 修饰已确认的同提供者原特性收益；`FirstResolutionEachTurn` 在受益者本人每轮的第一次原状态结算追加份额；`TransferAtDefeat` 读取实际退场前的层数并在房主确认死亡后选择幸存者。显式更新和撤销带原修订，在途状态与身体凭据保持原版本。查阅[状态反应契约](../../src/Core/Public/Companions/Familiars/FamiliarStatusReaction.cs)及[暮火业务](../Terrias内容/使魔个人培养与最终祝福.md#暮火的余烬与死亡转移)。

### 工坊工作区与作品库

卡牌编辑器通过 [IWorkLibrary](../../src/Core/Public/Workshop/WorkLibrary.cs) 对当前工作区另存副本或删除本人已保存稿。副本由独立身份开始，删除会校验当前工作区与保存修订，设计稿、目录、恢复记录及最近编辑指向在一次提交中处理。已发行原件与仓库中的实牌独立保留。

[GuiControls.Studio](../../src/Core/Public/GUI/Studio.cs) 声明工作台的侧栏与画布。[CardProof](../../src/Core/Public/Presentation/CardProof.cs) 只提供展示字段，预览不注册新卡。节点的数字输入按目录中的 `WorkNumberUnit` 声明数量或比例限制。百分比与比例小数以相同的实际数值传递，格式切换保留该值。

[PixelCanvasViewport](../../src/Core/Public/Presentation/ViewContracts.cs) 由编辑器按作品持有，选择启用后支持画布平移、网格和缩放。视口操作不写入像素帧。确认笔画时按当前绑定一次提交，更换作者或撤回窗口后拒绝旧回调。

绑定的工坊服务还提供 [IWorkshopTrialApi](../../src/Core/Public/Workshop/WorkshopTrials.cs)。CreatePractice 读取本机作品，Freeze 接受同一运行时签发的本人战斗快照。练习使用独立的签发者，不能进入通用战斗模拟。TryCard 以不可变起点、选定入口、目标和已确认选择求值。返回完整、等待选择、部分完成或拒绝。每个步骤保留执行节点、次数、输出、对象、读数及派生快照。PracticeCard 只返回当前练习牌的独立内容副本。InspectBlueprint 分列错误、提醒、提示和执行容量，StatusCatalog 只提供有效状态及用途匹配的图标。`WorkDiagnostic.Kind` 用 `UnusedNode` 标出可移除的未执行节点，用 `StatusSourceChanged` 标出需复核来源的状态。`General` 只按既有字段提供信息，目标修复仍读 `TargetConflictAt`。处理器不解析显示文案。

[ICardCollection](../../src/Core/Public/Workshop/CardCollection.cs) 的 InspectCards 只在本次只读调用中复用作品索引，按请求顺序分别返回文件检查结果。正式导入再次核对提供者、作者、文件和权限。[IWorkshopRecoveryApi](../../src/Core/Public/Workshop/WorkshopRecovery.cs) 只接受本机作者索引中的卡牌身份。备份、复制保存版本、移除异常条目前都重新检查对应记录。恢复备份直接校验原始字节，使用独立扩展名，与可交换设计稿分开。

### 个人工坊的图像文件与画布输入

绑定的 `IWorkshopApi` 同时提供 `IWorkshopImageFiles`。玩家在本机选择 PNG 或 JPEG 时，`ChooseReference(draft, completed)` 对照当前作者和草稿返回可取消的选择票据。回调在游戏线程交付只读的 `IWorkshopReferenceImage`，以画布宽高、1–100% 缩放和带符号位移取局部 RGBA，编辑结束释放。文件字节、路径、参考层和撤销记录由本机持有。队友只能经资源管理器获得显式发布的作品。卡图与像素表情共用文件能力。

`ExportFrames(draft)` 先按当前作品类型校验画布，再按帧序写 PNG 与含宽高、毫秒、单次或循环、摘要的清单。成功回传完整的本机导出目录。重复请求相同作品时核实既有文件。文件不全、被修改或作者身份不符会返回错误。

`PixelCanvas` 保留旧构造函数，默认仍提交一笔涉及的像素索引。`PixelCanvasGesture.Point` 提交按下的那一格，适合四邻填充；`Move` 提交抬笔相对按下格的列、行位移，适合移动参考图。所有帧以左上原点按行保存直通 RGBA。窗口或作者切换后旧作品的选择票据由前端释放，模块退出统一回收剩余租约。
## 本人复活与未消耗开场状态

`IFamiliarTrainingApi.RegisterRecovery` 登记 `FamiliarRecoveryRule`。提供者指定培养方案、效果行、版本及触发，按需要登记角色的原生消耗字段和受保护状态。等价声明共享，由原持有模块显式更新或撤回。已进入的原复活沿用当时声明。

`UnusedAtOpening` 使用本人原开场、未消费的角色字段、有效原状态和来源验证。`AfterRevival` 使用真实复活结束的原闭包、原角色与出发凭据，读原负面状态、魔能缺口和手牌操作回执。玩家可在同一战斗真正复活多次，每次真实复活各自结算。具名日志区分开场已失效、原件变化、已结算以及需对账。

### 本人原行动触发的临时补牌

`IFamiliarTrainingApi` 的 `IFamiliarPaidHandApi` 扩展面以方案、效果名和修订注册、更新或撤回 `FamiliarPaidHandRule`。输入原提供者的物理标记、替代性的标签与临时费差、可抽稀有度、排除标签、所获牌标签和临时基础费。Core 在原卡付款时冻结资格，原提交后核实冒险实际选择，再按本人原回合开放一次。声明返回修订；同身份不同内容返回冲突，旧修订写入被拒。原手牌操作统一记录排队、改道、进入、拒绝或移除，补牌仍由原角色管理自己的牌堆。

### 个人外观与像素表情

`IPresentationApi` 的实现提供 [IVisualPreferences](../../src/Core/Public/Presentation/VisualStyle.cs)。`ReadOverrides` 读取本机玩家的显式选择。Core 0.1.220 起，`InheritedOutfit(scope, subject)` 可以预览移除角色单独设置后的有效皮肤。界面仍需用原选择的修订写入，确认前复查继承目标和素材身份。原生曲目用 [PresentationAssets.TryNativeMusic](../../src/Core/Public/Presentation/MediaContracts.cs) 判断列表名与曲目序号，识别地址不会加载音频或授予使用权限。`VisualScope` 区分角色形态、卡包、稀有度、通用、背面卡图和独立牌底。背面和正面的素材使用资格都由真实卡定义决定，保存位置彼此独立。空值移除覆盖，`Original` 使用游戏原件，`Recommended` 跳到提供者推荐。界面将未提交的图层与数值放进 `CardTryOn`，由 Core 按实际选择顺序解析。试配不执行卡牌脚本。单卡及一次性批量应用沿用同一事务，逐项重核候选、个人档和修订。

[ICardMaterialApi](../../src/Core/Public/Presentation/CardMaterialStyle.cs) 按材质和属性解析个人参数。通过 `ReadCardParameters` 取得当前修订下的参数范围，用 `ClearCardParameters` 清除指定范围的个人参数。多目标写入共用初始修订，在事务内合并暂存值。

`RegisterDressingRoom` 登记选角换装入口的可用性和管理动作，释放登记时撤回入口。`VisualPose` 表达待预览的姿态，暂停、逐帧和缩放通过当前视图持有的 `PoseCursor` 保留位置。Core 持有实际图像、时钟和原生界面生命周期。

`IWorkshopApi` 提供 [IPersonalPictures](../../src/Core/Public/Presentation/PersonalPictures.cs) 与 [IEmojiLibrary](../../src/Core/Public/Workshop/EmojiLibrary.cs)。个人素材按本机玩家、用途和对象选择。确认更新或移除时核对打开操作时的修订，个人原件不进入房间同步。收藏调整依据原列表和精确发布引用，排序或替换前核对快照。表情原件交换和个人外观导入使用各自的格式与资格校验。

### 角色皮肤动作帧

`PresentationDefinition.WithRoleAnimations` 在 `RoleSkin` 上登记完整动作。每条 `RoleAnimationTrack` 声明动作名、有序的 `PublishedResourceRef`、每帧秒数、循环及朝向。主立绘和每帧都有精确发布身份，动作图须在该主资源的依赖内。Core 按实际职业和本人选择取得整套资源，动作缺件时重新解析候选；所有者可以用已注册声明显式更新和撤回。原生枚举覆盖的动作在战斗实物上生效，队伍、职业详情与地图角色使用 Idle。第二个提供者可为另一职业登记自己的动作表，独立控制选项。 [随包皮肤及宿主接点](../AuraTools功能/随包角色动作皮肤.md)

### 备战角色大立绘

Core API 0.1.152 在 `Presentation.Signals` 的 `IPresentationApi` 上提供 [ICareerPortraitApi](../../src/Core/Public/Presentation/CareerPortrait.cs)。`GameEntryUI` 展示职业详情时，Core 先按本人的 `RoleSkin` 设置解析实际皮肤，再用职业 ID 与皮肤选项全名精确匹配。职业提供者用空皮肤声明原装，皮肤提供者可声明自己提供的具名皮肤。未登记时使用 `Image`。原装声明只匹配原装。

`RegisterCareerPortrait` 返回修订。相同声明重入复用修订，变更或 `WithdrawCareerPortrait` 要求原持有会话和预期修订。会话关闭时撤回。选择 `Live2D` 时提供精确版本的模型入口、同画布静态首帧和可选的本页布局。模型入口的直接依赖须位于同一提供者的模型目录中，包括模型数据、图集及一段循环的 `Idle` 动作。Core 只读取登记的文件。

Core API 0.1.183 支持在明确指定职业的 `RoleSkin` 上调用 `ForCareerPortraitOnly()`。先以皮肤全名登记备战立绘，再用相同身份登记皮肤，主资源使用该立绘的固定海报。海报为本职业登记内部的 `CareerPortrait` 和 `RoleSkin` 用途，只有具名皮肤进入候选。模型或依赖缺失时保留可用海报，海报不可用时回退。此类皮肤不附带动作和替代资源，退出备战立绘用途后沿用原件，启用房间共享也不会发送该选项。

Core API 0.1.184 增加 `WithLocalRoleArtwork(RoleSkinArtwork)`。沿用具名备战立绘和主海报，为同一职业分别登记 `CharacterPortrait`、`Avatar`、`ChoiceIcon`。可用 `WithRoleAnimations` 附上 `Idle` 等有序动作，帧使用内部用途 `RoleAnimationFrame`。各原件按同一提供者、职业、用途和精确版本校验。已保存的套装按部位独立回退，地图只需完整待机，战斗保留未替换的原生动作。指定原件的档案和对话不参与换装。该声明与 `ForCareerPortraitOnly()` 互斥，只允许本机使用，不接受替代资源或房间共享。

Core API 0.1.193 为 [RoleSkinArtwork](../../src/Core/Public/Presentation/RoleAnimationTrack.cs) 增加可选的 `RoleBuffAppearance`。由内容提供者指定 BUFF 身份、显化与还原秒数、循环待机的过渡资源和各单帧动作的替换图。Core 只对本地玩家已应用的战斗皮肤读取 BUFF 实际层数。显示层不计回合、不修改动作时钟、不发送形态指令。普通帧需能按原图唯一定位姿势。过渡文件使用 `ResourceKind.Other` 和内部用途 `RoleFrameTransition`，动作图使用内部用途 `RoleAnimationFrame`。两者均须属于同一提供者和职业并绑定确切版本、摘要。缺件或解码失败时保留原动作，结束时只撤销仍由当前实例持有的显示。

Core API 0.1.194 为 `RoleBuffAppearance` 增加按层数显示的构造函数。传入 `RoleBuffLevels` 声明最高层数、每层采样数、回填采样数和回填秒数，另传单层变化秒数。此时过渡文件按声明顺序覆盖所有动作的全部帧，最多 128 帧。动作切换只换取样帧，保留当前进度。复用时须核对轨道顺序、播放设置和每帧资源引用。

Core API 0.1.195 增加可选的 `OpeningSamples` 和 `OpeningSeconds`。阶段顺序为各层采样、回填采样、入场采样，合计最多 120。旧构造函数的两项入场参数均为零。只有从游戏开战入口新建的战斗才可播放入场，取得首个正层数后开始。重复绑定或复活直接使用实值。回填可以打断入场。两段动画都随游戏速度变化，结束时取当前层数。

[层数播放](../../src/Core/Presentation/Media/RoleLevelPlayback.cs)以当前 BUFF 实例的实值为准。同一实例从正数写到零后重新写入正数，触发一次回填，即使两次写入发生在同一帧。初次绑定、更换实例或复活时直接定位现有层数。清除后恢复普通姿势。显示层只观察写入并按帧校准，层数规则仍由原业务处理。

[过渡格式 RFA1](../../src/Core/Presentation/Media/RoleFrameTransition.cs) 使用原始 Deflate，解压后依次为四字节格式标识、宽、高、源帧数和阶段数。数值为小端 32 位整数。普通显化只计待机帧，按层数显示时计入所有动作帧。每个源帧先存透明底上的角色，再存各阶段相对该底图的独立覆盖块。块按字节长度开头，随后为有序的偏移、长度和 RGBA 数据，坐标从左下开始。第零阶段直接使用宿主原图。Core 在后台校验并解码，主线程按实际显示帧和显化进度更新一张独立纹理。

RFA2 保留相同的压缩方式、坐标、源帧和阶段编号。宽高须为 16 的倍数。文件头在阶段数之后追加大图块数和小图块数。先存所有 4 × 4 的 RGBA 小图块，每个 64 字节。再按 16 × 16 大图块存储，每块由 16 个小端 32 位小图块编号组成。最后按源帧、阶段、行、列存小端 16 位大图块编号。两级均从 1 编号，0 表示透明。不同动作可以共用完全相同的像素，任意阶段都能直接读取。解码器在分配前检查 64 MiB 上限，拒绝越界索引、空图块、空帧和尾随数据。

`PresentationOption.LocalArtwork` 提供独立图像的固定引用。`PresentationOption.CareerPortraitOnly` 标明用途限制，`HasLivePortrait` 表示当前能否使用动态模型。试穿、提交和预设复核包含立绘声明修订，`MatchesSource` 可校验预览的选项是否仍然有效。Core 提供独立的换装入口，`RegisterDressingRoom` 可接入入口开关和完整的管理窗口。进入待处理选择时暂停换装。

Core 管理相机、绘制纹理、首帧切换和释放。每个模型可以通过 `CreateGaze` 创建独立的只读视线回调。Core 用两眼网格中心计算相对偏移，向右、向上为正，横纵分别按 `GazeArea` 宽高归一化，未指定时使用全画布。回调接收当帧待机眼位，只覆盖 `ParamEyeBallX/Y`。

Core 0.1.153 为本机备战界面保留一个动态模型。绑定页面、玩家、作用域、声明及资源修订都一致时可复用。切换到图片会立即解除显示绑定并停止绘制，后台读取完成后须等同一职业和皮肤重新选中才继续实例化。恢复显示时重绑当前选项并延续待机时间。覆盖缓存、玩家变化、作用域关闭、声明更新或页面销毁会释放旧模型。[宿主接入](../../src/Core/Presentation/Media/Portraits/NativeCareerPortrait.cs) · [乌娜的布局和交互](../Terrias内容/角色与模式音画.md#乌娜的备战立绘)

### 主题卡框

`PresentationDefinition.WithCardFrame` 指定可选牌底及 `CardVisualMapping`。声明的主图替换原牌框，牌底以精确发布身份作为其依赖。映射中的内容所有者须与真实卡定义一致，命中任一具名卡或卡包可作为默认。玩家还能选用未映射的任意正常卡。图鉴、商店与手牌沿原生渲染类型共用该声明。 [主题卡框与牌底](../AuraTools功能/主题卡框与牌底.md)

### 个人实况样本

绑定的 `ISimulationApi` 提供 `ISimulationSamplesApi`。调用 `CaptureSample(liveBattle, name)` 对当前本人的实况重新取样，返回样本编号、名称与原 UTC 时间。`ListSamples()` 只列本机作者、当前提供者的样本或文件异常。`OpenSample(id)` 对照完整身份和摘要恢复只读 BattleSnapshot，随后沿相同 CreateSimulation、ListCandidates、StepSimulation、CompareStep、CloseSimulation 使用。样本可在脱离原战斗、重新开机后打开，使用者仍须载入原作者档案。回放检查点与手动保存的样本共用同一可见状态格式。

### 胜利时按本人原状态发放永久祝福

`IFamiliarTrainingApi` 的运行时适配器提供 `IFamiliarVictoryBlessingApi`。提供者登记培养方案、效果、版本、消耗标记、原字段匹配值、祝福稀有度和排除项。相同声明由同一提供者的活跃模块共同持有。新战斗取更新后的声明，已经开战和受理的原单使用原版本。

在游戏构建 25641160 的 `Fight_Win.Init` 观察本人原角色和真实胜利，记录原战斗、字段、去重原池、唯一结果及物理号。主机把原冒险的胜利、玩家席位和当次出发培养与本人凭据配对并写回原档。允许后，受益人通过 `RoleTable.blessingConfigs.Add` 发放，核实本物的 `OwnScript` 和取得后的原角色。存在合法后续移出时沿用同一物理号及存取序号。来源换版、原文件缺失、发放已经进入却无法归属时记录原单并等待对账。

### 本机诊断日志

`ISettingsApi.ListSettings`、`ObserveSettings` 和个人设置变更用于 `Core/Diagnostics.*` 的等级、来源、文件、容量与刷新参数，原设置声明给出范围及默认值。Core 按本机玩家切换重新绑定当前设置，已排队的原记录留在其所属文件。详细正文和引擎栈仅写入本人目录。第三方通过已授权的 `IRuntimeDiagnosticsApi.QueryDiagnostics` 取得脱敏分页、编号、缺口和写入状态。角色及房间切换不会授予读取其他玩家文件的入口。

### 付费行动的冒险本源

从 `IFamiliarTrainingApi` 的 `IFamiliarPaidOriginApi` 扩展面注册、显式更新与撤回本人方案的具名效果。参数是完整方案、效果名及版本，返回当前修订。核心对照成长表中当前所选祝福的 `value` 和实际提交的卡定义。每笔收益取 `amount` 和 `parameters.origin`，合法旧条目缺少属性时沿用 Lucky。未发生原生付款、模拟视角或非本人的祝福不产生权限。

通用冒险结算对每份权限持久保存原支付意图、受益人、源声明和领取回执。房主审核本人原角色表的准备凭据；玩家在自己的原身执行原生本源和阈值祝福，房主封存实际成果并防止旧角色同步回退。原生上限为零余量时结清零增量，缺少原单、原件损坏或已签入的资源版本变化时保留操作编号与原因。

### 卡牌动态材质

`PresentationDefinition.WithCardMaterial` 发布效果贴图、精确的 Unity 资源包依赖、UI 和网格材质、原牌层、颜色、数值和允许个人修改的参数。Core 以声明的渲染通道、管线、属性及发布摘要核对实际材质。第三方可以为不同卡包声明另一套参数和显示位置。`ICardMaterialApi.GetCardMaterialValues` 返回当前本人、作用域、声明版本、参数范围与本人修订。`StageCardMaterialValue` 在同一人和范围内暂存一个值，空值清除本人的对应覆盖。范围越界、过期预览、已撤来源及缺原包均返回具名结果。 [卡牌动态材质](../AuraTools功能/卡牌动态材质.md)

### 施加与本人开轮追加状态

培养服务适配 `IFamiliarStatusProgramApi`。每项声明引用自己的培养表、原效果、版本，以及实名原祝福的施加事件或受益人自己的开轮。原祝福的实名执行器在实际 `AddBuffData` 进入并完成原生分派时固定一次机会。房主依据实名连接、原生同步的事件序号、原战斗、真实出生和当局选中项核实。已换体或未收到原生事件的请求保持待核。

追加给本人的状态走原持有人队列。作用于敌人的一组状态由房主逐项核同一原实体与各自发布版本，既有伤害、移除或换形后不得改选另一个敌人。开轮计数从房主真实敌人的负面实物中分敌统计，能在每项声明排除受保护状态。声明可更新，多模块等价持有时共用同一注册。

原生施加序号、声明发布、选中的培养条目和其效果下标共同标识一次续步。每个获得资格的随机束独立调用一次原生抽取，冻结同一原始敌人清单。暂缺出发凭据只挂起对应声明；房主可独立复核其他来源与本人状态收益。对敌人负面种类求和要求每个原敌的状态栏可核。

### 个人收藏的整批初始发放

收藏提供者用 `ICompanionRosterBootstrapApi.Register` 声明收藏、出战规则、整批版本、成长档案数、通过 `ISettingsApi` 登记的个人布尔设置本地键和个体出生规则。同一身份的等价声明复用。Core 确认当前本机身份，核对原敌、变体、出生档案与剩余容量，将整批个体和发放版本写入同一份个人文件。管理界面可用 `GetStatus` 查询等待原因。关闭赠予时保留现有个体，未领过的档案可在开启后领取。Core 依据持有者和本机档案读取生效开关。核对出生档案期间，回调只读，重复访问同一收藏不会再次发放。提交前复核持有者、个人档案、开关和收藏修订。

### 角色轨道特效

从演出服务取得 `ICharacterOrbitApi`。`CharacterOrbitDefinition` 绑定原职业、本人布尔设置、优先级、精确的 Unity 资源包及实际使用的遮罩、噪声、实际 shader 参数名和前后层材质。多个模块可以分别持有同一等价声明。原声明的修订用于显式更新或注销；同职业冲突保留仍有效的上一次选择。另一职业可为自己的原角色使用同一几何而提供另一套图集、颜色与数值。每次实付的可见动作只表示呈现强度，已有战斗数值与报告权限不受影响。 [乌娜战斗轨道火](../Terrias内容/乌娜战斗轨道火.md)

### 选择个人 JSON 原件

对会话的 `ISystemFileApi` 查询可选接口 `IPlayerJsonFiles`，调用 `ChooseJson(scope, completed)`。本地可交互范围内，由玩家在系统对话框中选一个至多 2 MiB 的 UTF-8 JSON 对象。返回可取消的句柄，回调只交付原文件的显示名和内容。原模块释放、范围结束、本人身份变化会使请求失效。原件不进入房间投影。选择个人预设和选择工坊私有参考图共用 Core 的游戏线程回送及系统对话框。预设字段仍由 `ISettingsApi.PlanPresetImport`、`ApplyPreset` 和 `RequestSharedPreset` 处理，公开读写沿用原修订、权限和回执契约。

### 攻击结束时的培养效果

`IFamiliarAttackProgramApi` 绑定提供者原培养方案与具名效果。本人真实 `ScriptExecutor.Damage` 完成实名 `AttackDone` 时，固定本人、原敌实物和原生事件序号。房主核对该玩家的网络原事件及当局出发配置，按每人每方案的原序推进结算数。`AdditionalSettlements` 给每次追加结算指定伤害，`EveryCompletedSettlements` 在之前的追加伤害取得回执后，读取该份门槛效果受益人的实际生命。追加伤害支持不再触发本人攻击结束的原生 True 与 Dot 类型。

每个追加步骤单独核对原执行器与敌方身体。同一方案的下一步等待上一笔原生受击回执，登记或接收顺序不改变分段顺序；战斗结束释放计数与未完成步骤。

### 私人谱面与原牌的已提交效果

`ICombatNotationApi` 在演出服务注册三位谱面，声明真实职业、原业务字段、每个符号对应的原牌和两份图像、尺寸、颜色及材质。原牌自己的效果写入后调用 `ReportNotation`，输入当前战斗、原出牌号、符号、位置和可选的本次完成谱句。Core 从当前实牌效果步取得步骤身份，与本人原战斗、原控件和本次付款合流。同一步重报只呈现一次。失败或缺少原件的原因由返回值或演出日志给出。来源与视图随原生命周期撤回。 [晨星谱面与序曲出牌演出](../Terrias内容/晨星谱面与序曲出牌演出.md)

### 击退后增长的本人冒险计数

`IFamiliarDefeatCounterApi.RegisterDefeatCounter` 声明本提供者的培养方案、效果、原角色数字字段和开战时映射到的原生状态。向同一方案等价登记返回同一修订；持有人可带原修订更新或撤回。真实敌方最终退场固定本场参与者、原出发单、原敌槽与出生代。原存档按每人先后顺序受理，写入计数前核实玩家本人和经保存的原角色字段。另一提供者可将其他训练方案的击退次数映射到自己的角色字段和状态。

本人准备后，房主在原冒险落盘批准前值、增量及终值。本人持久记录已开始该原件，再在实际 RoleTable 的 SpecialVarMap 写入原字段与同单印记。房主根据实名角色同步核验实际字段，原存档同时封存角色与终态。受理前合法变化可在未进入本人写入时重新报价，重开复用原号。之后原生又改变了该字段时，本人的新修订继续生效。战斗内显示绑定真实身体、战斗、本人和 Buff 发布来源。

## 本人的冒险历程

记录服务可查询同一实例的 `IAdventureJournalApi.ReadJournal`，返回有顺序的原事件、会话时长实证和带实例身份的资产前后值。无计时时返回空时长。封存固定观察集合和截至当时的有效时长。此接口只读。[原生动作、失败和数据边界](冒险历程与有效游玩时长.md)

### 本机原生战斗开场

从演出服务取得 `IBattleOpeningApi`。`RegisterBattleOpening` 声明提供者自己的个人开关、优先级、是否介绍伙伴、开场延时及上下遮幅比例。相同身份和内容可以共持，显式更新与注销校验修订。若同优先级声明有多个，本机记录冲突并沿用仍有效的上次选择。每次持有一份已经发生的本机原生就绪调用，实际流程仍由房间宿主等待所有原参与者；缺场、超时及退出状态均可在 `presentation.battle-opening-*` 日志核对。 [战斗开场导演](../Terrias内容/战斗开场导演.md)

职业投影的 `ICompanionBattleApi.GetDeployments` 可读取 `RoleSkillCooldowns`。键为入组且在召唤者原付款时已登记的技能牌定义，值为该投影独立剩余的原开轮数。零表示这项冷却已满足，缺键表示原技能尚未登记。原生真人、普通伙伴及其他玩家的私人牌组仍通过各自的宿主执行席处理。[职业牌与队友抽牌](../Terrias内容/魔女投影与原生伙伴行动.md)

### 空间画布与草稿选区

视图通过 [ViewDiagram](../../src/Core/Public/Presentation/ViewDiagram.cs) 提交不可变的画面快照。节点带稳定身份、世界坐标、尺寸、端口和可编辑字段，连线引用两端节点与端口并保留转接点。目录声明可创建的节点、候选端口和是否支持插入，分组边界和图例由业务提供。基准视口为 1184 × 760，左上为原点，向右和向下为正。在更宽或更高的区域保持比例并居中展开视野。

Core 负责裁切、绘制、命中、拖动预览、键盘焦点与菜单。节点库使用 `DiagramControls.Template` 声明可拖入画布的节点类型。视图所有者从原绑定的 `ViewAction.Diagram` 接收已完成的 `DiagramGesture`，决定手势能否写入数据。取消、换绑或失焦后不提交旧手势。复制时只将本人校验后的 `ProvideCopyText` 回执写入系统剪贴板。只读视图可以单独开放选择与缩放。

[工坊编辑接口](../../src/Core/Public/Workshop/WorkBlueprintEditing.cs)在草稿副本上执行连接、替换、插入、断开与删除。连接被拒绝时保留原图和历史。单条线最多保存 32 个转接点，一个组合最多显式展示 32 项参数，跨组连线另计。内置组合通过 `CreateFragment` 生成独立片段，个人选区由 `SaveFragment` 保存，按作者和提供者隔离。两者都经 `PasteNodes` 重建身份、内部连线与参数引用。

`IWorkshopBlueprintEditingApi.CopyNodes` 接收自己的卡牌草稿与选中节点，返回带格式标识的片段。复制保留选中节点间的执行与数据线，已失去来源的输入继续报缺。`PasteNodes` 在草稿的独立副本中为节点、分组和连线端点重新分配身份，按给定偏移放置，返回新图和新增节点 ID。重复触发入口、未支持的类型、无效坐标或超出容量会返回失败，调用者可以保留当前图。ConnectNodes 在副本中核对端口、环、新增控制作用域及数值类别，已断开的其他字段可以继续编辑；成功的重连只产生一步历史。粘贴后由原草稿的保存接口提交修订。画布只在玩家明确复制或粘贴时访问系统剪贴板，格式前缀与 1,048,576 字符上限均由 Core 校验。草稿、选区与系统剪贴板分别由个人作品服务、当前编辑面板与本机持有。

### 个人作品编辑历史

`ConvertEditorChains` 将个人卡牌的简单效果链展开为可编辑蓝图。Core 核对已接受的检查点并转换内容，编辑器只提供节点位置。转换保留原草稿的保存基线与撤销、重做栈。转换后可以直接预览或制作，主动保存才写入作品库。

`IWorkshopEditHistoryApi` 是 `IWorkshopApi` 的可选接口。OpenEditor 以本人的实际草稿为基准。ResumeLastEditor 可找到本提供者、本人、对应作品类型的上次编辑，即使新作品尚未正式保存。返回的 WorkEditSession 携带编辑修订、正式草稿修订、当前内容、撤销和重做资格、保存差异及视图。RecordEdit 只在内容实际变化时追加一步。移动历史由 Core 核对本人、作品与原编辑修订，重新核对目标快照摘要后切换。MoveHistory 以及 SaveEditor 均以已接受的检查点为准。陈旧编辑单可从同一工作区重新打开。

编辑历史由 Core 的个人系统文件持有，记录整件内容（属性、节点、组、连线、图像、依赖）、保存基准及最多各 40 步的撤销和重做，重复内容按摘要共用。视口、选区和临时输入随工作区保存在本机。首次建立草稿时，SaveEditor 将作品、索引及编辑基准放在同一事务核准；已有草稿按其原修订保存。正式草稿以修订与保存基准摘要共同识别，工作区以修订与整份原文摘要共同识别。其他分支恢复到相同修订时仍可识别并保留双方。历史提交回执仅在每份目标的实际修订和正文同时匹配后采用。若其他编辑者已经保存，旧窗口返回修订冲突，仍可查看私有历史并显式放弃。DiscardEditor 清除这份私有编辑记录。ImportEditor 只接受本人选定的空闲新作品身份，输入是已解码的当前作品、基准、两栈及视图，可以复用正常编辑、保存和撤销流程。受管发布原件及队友订阅有各自独立的身份。


## 战斗选择、状态显示与记录

公开契约见[实牌选择](../../src/Core/Public/Presentation/CardSelections.cs)、[牌区快照](../../src/Core/Public/Combat/Cards/CombatCardContracts.cs)、[职业](../../src/Core/Public/Combat/Careers/CareerBoard.cs)和[记录](../../src/Core/Public/Records/RecordContracts.cs)。以下为可选接口，调用方从原服务或当前回调对象检查能力，旧调用者仍能使用原有接口。

| 入口 | 约定 |
| --- | --- |
| `ICombatCardApi.GetCardZones` | 见[本场成员和当前位置](战斗牌区与出牌结算.md#本场卡组和实牌选择)。本场卡组按实牌身份识别，不能用冒险存档牌组或几个牌区的并集推断。一般快照的 `CurrentCost` 可为空。打开选牌时才为展示候选报价，报价不预留资源 |
| `IChoiceApi` 上的 `ICardSelectionApi.ChooseCards` | 本机本人战斗，传标题、上下限、只读条件和完成回调。无候选可同步完成。默认冻结初次可用范围，提交时复核实例与定义。`refreshPool` 允许新候选，`requiresBattleDeck` 要求成员身份齐全。暂不可读时短暂重试，仍不可读则失效并说明原因 |
| `CardSelectionRequest` 和结果 | 最少数受剩余候选数限制。单选或声明 `CompleteAtLimit` 时选满即提交。默认不可取消，指定取消文案才允许主动取消。`WithPresentation` 为窗口设置本地化标题、说明及可选的关闭文字，保留记录标题与原有取消规则。`WithPoolWait` 在原请求有效期间等待原生牌区就绪，已确认的空牌区直接完成。两者都返回新请求，可与 `WithFirstShownOnCancel` 组合。结果区分 `Cancelled`、有序的 `Selected`、当前 `Candidates` 和仍有效的 `RemainingOriginal`。业务有随机或替代结果时用 `ReportOutcome` 标注本人记录 |
| `ICareerBoardTurn` 上的 `ICardSelectionTurn` | 同一非空通道可用 `IsChoosing` 防重复。业务只在完成回调使用新的短期操作对象。可要求原目标仍有效。战斗、行动者、成员代次或必需目标失效时撤销。自动单位只读自己的牌，按提供者策略或候选次序选择，在权威行动内完成 |
| `ICareerBoardApi` 上的 `ILocalCareerApi.HasCareer` | 查询本场本机实际职业，供专属立绘等按需显示。安装卡包本身不会授予职业 |
| `IRecordApi` 上的 `IBattleInteractionHistory.ReadBattleInteractions` | 按记录、场次和包含在内的序号上限查询本人视角，返回选牌、伙伴归属与护盾领取，最近记录在前。封存只含封存时可见项。延迟的客机记录须匹配本人、档案和权威场次才补入。未确定身份的项在离场时放弃并汇总报告缺口 |

投影与伙伴按原行动队列执行。控制、借形和释放仍可由已获权限的业务效果发起。原收回牌保持自身规则。

投影目标可用 `ProjectionTargetMode`、`ProjectionIncludeSelf`、`ProjectionTargetCount`、`ProjectionTargetSet` 表达。模式包括自身、无目标、单体、全体、随机若干与声明的目标集合。数量默认一，限制在一至一百二十八之间。逐字段优先读取实牌变量，其次读卡表。新字段均无值时才读取对应的旧 `TerriasProjection*` 名称。未指定模式时沿用原牌的目标判定。

`NotationLayout` 与 `HoverTable` 由提供者声明，未提供新布局的调用与历史记录沿用原布局和签名。普通文字、图片或按钮可调用 `ViewComponent.WithHoverTable(table)` 获得带只读提示的新声明。沿用原控件键刷新即可替换悬停中的表格。技能附加说明随字段变化更新。限时图标用 `ViewComponent.TimedPickup`，本机倒计时只负责显示。详见[组件库](../GUI/业务/组件库.md#战斗组件)。

## 场景立绘、原生布局与战术信号

从 `IPresentationApi` 获取 [IScenePresentationApi](../../src/Core/Public/Presentation/ScenePresentation.cs)。`RegisterScenePortrait` 的店主对象使用当前提供者的个人商店本地 ID，使魔对象使用加载后的完整 Partner 行 ID，例如 `Partner_10002`。表内星号只标明解锁要求。海报按用途登记为 `DialoguePortrait` 或 `FamiliarPortrait`，模型使用 `DynamicPortrait`，对象键由提供者、槽位名和对象 ID 用点连接。模型直接依赖同目录中的 MOC、图集和待机文件。消费前复核提供者、用途与版本，场景关闭时释放视图。

`RegisterSceneTools` 接收固定表情、三份原生场景模板、本人开关和设置读写回调。Core 按白名单解析实际场景组件，模板只能声明组件键、名称、位移和缩放。写回使用进入编辑时的设置快照。联机表情使用表现消息，发送者取自会话成员，战斗标识必须与本机正在参与的战斗绑定一致。表情不向战斗队列提交操作。

## GUI 组件与入口

[ViewComponent.PanelWindow](../../src/Core/Public/Presentation/ViewContracts.cs) 用作主界面、冒险地图覆盖窗或设置详情大窗的根节点。详情大窗须在覆盖层独占输入并使用 `GuiControls.DetailBounds`。提供者用 [PanelSheet](../../src/resource/UnityProject/Assets/Core/GUI/PanelSheet.cs) 声明自己 GUI 包中的非激活预制体、图标集、控件路径和命令，再按键提供角色头像、职业立绘、精灵形象或使魔立绘请求。发布后绑定只读。按钮和快捷键共用窗口的输入检查，装饰图、雷达和只读信息不取得焦点。

Core 校验预制体和控件，解析字体、图片及待机帧。同一窗口复用可见槽位，换绑后旧按压失效。`Tag` 在文字和可见性绑定完成后按画布单位测量宽度并排布尾标。`Viewport` 按视口路径和页面身份保留滚动位置。同一窗口临时切换到管理页再返回时，只为同一提供者和预制体恢复位置。纵向列表的单列按钮按行导航，到达末行后再进入页脚。退出比较可返回原控件。来源消失时由 `dismissed` 释放该窗口的临时选择，资源重绑不丢弃选择。

`PanelSheet.Portrait` 的宽高限制可见形象的大小。上方角标伸入槽位时，提供者可用 `cornerWidth`、`cornerHeight` 声明每个上角要预留的模板尺寸。宽度须小于限宽的一半，高度须小于限高，均不得为负。Core 按精灵的实际形态分别对静帧和整段待机取景，优先在角标之间居中，较宽的形象可移到角标下方。组合形象共用原点与比例，展示动效不触发战斗事件或修改个人数据。

使魔详情以 `ResourceUse.FamiliarPortrait` 请求静态图。原生伙伴优先按 `CareerImage` 加载战备立绘，未配置时沿用 `Model`。指定发布资源时须匹配当前有效版本、摘要、用途和对象。Core 以已解析地址和尺寸核对取景表，底部锚点用于平台落位，其他槽位居中。`PanelSheet.Effect` 接收纯文本，数值与直角引号「」内的效果由 Core 着色。`Viewport` 的第三个参数可指定首次进入该页的顶部偏移，单位与预制体一致，后续刷新保留玩家滚动位置。

`PanelSheet.Field` 将同帧输入合并到最后一个值，换绑时丢弃过期编辑。`Reorder` 只接受同组槽位间的拖放，操作值为来源键。`Group` 在确认框打开时暂停下层控件。`Movie` 按提供者解析已登记的影片，播放结束或不可用时交回完成命令。`Flash` 和 `Reveal` 只控制展示。展示命令不应重复业务提交。

[对局记录](../../src/Mods/AuraTools/Presentation/RecordsBook.cs) 用 `WithPlayback` 指定战场槽和当前模块打开的本人回放。Core 每次展示都核对模块、会话和玩家。窗口借用渲染目标，关闭回放时由播放器释放。没有本人画面时保留控件和缺失提示。连续播放时，同一片段中身份不变的按钮可跨进度更新完成按压。`Slider` 拖动期间保留指针位置，释放时以 0 到 10000 的整数提交相对位置，切换片段后旧拖动失效。

[开局候选](../../src/Core/Public/Adventure/Modes/OpeningPreparation.cs)提供当前语言的 `Description` 全文、可选的 `Summary` 简述、`Explanation` 词条解释、`Emphasis` 强调词、`OtherFace` 另一面和 `Curse` 框体标记。简体中文简述取 `Summary`，其他语言取 `Summary_<语言>`。未提供时展示当前语言的原文，保留完整阅读入口。数值取原生缓存及同一初始化脚本对应的原生预览快照。打开列表和读牌均不执行卡牌脚本。

候选与直接查询都遵守宿主的 DLC 资格。可用范围、已启用卡包和进度解锁分别判断。开局工具可以列出暂未启用的卡包，但不能借用其他玩家的 DLC 资格。

[详情窗口](../../src/Core/Public/GUI/DetailPages.cs)由 `GuiControls.Detail` 声明布局、顶栏、正文、可选底栏与当前返回键。`DetailHeader` 组合标题、关闭和可选的上一级。`DetailSplit` 按可用宽度排列两区，`DetailGrid` 以最小列宽与最大列数限制每行数量。`Stepper` 组合减、确认输入、加和可选的不限操作，范围和写权限由提供者核对。页面切换保留原入口所有者，原生选择框始终在详情之上。

**Core 0.1.166**　[契约](../../src/Core/Public/GUI/GuiContracts.cs) · [组合控件](../../src/Core/Public/GUI/Components.cs) · [界面规划](../GUI/业务/游戏界面规划.md)

`GuiControls.Workspace` 的三项子内容依次为顶栏、可伸展的正文、底部操作。`SplitColumns` 的左右两侧可以各有独立滚动列表，`TableRow` 按子项数量分配等宽列。`WithWideDetail()` 声明工具箱使用宽详情。`ChoiceOption` 的 `Current` 和 `Artwork` 只影响显示，`ViewComponent.WithArtwork` 保留原操作键。图像请求见[选择契约](../../src/Core/Public/Presentation/ChoiceContracts.cs)。

[工坊接口](../../src/Core/Public/Workshop/WorkshopContracts.cs)的 `ListDrafts` 返回 `DraftSummary`。`LocalId` 用于打开草稿，`Name` 用于显示。新建和改名时名称索引与草稿在同一事务中提交，列出目录不打开编辑器。

页面通过 [GuiControls](../../src/Core/Public/GUI/Components.cs) 和 [ViewComponent](../../src/Core/Public/Presentation/ViewContracts.cs) 声明结构。`Primary`、`Danger`、`Choice`、`CheckBox`、`Switch`、`Segments` 和 `Category` 选择操作语义。`WithAction(role, selected, waiting, size)` 为常规按钮返回独立声明，`Standard`、`Compact`、`Large` 指定尺寸。选中项随业务状态更新，键盘焦点由宿主管理。禁用、等待或旧代次的动作在宿主入口被拒绝。`ViewContext.Language` 用于生成当前语言的控件文本。输入及反馈规则见[窗口与交互](../GUI/业务/窗口与交互.md)。

`Search` 的 `editSession` 标记当前编辑会话，`Heading`、`Section` 和 `Label` 分别声明页标题、分组标题与正文。`ResourceSelector` 组合当前值、预览和更换。`ViewComponent.AudioPreview` 使用独立的播放序号，结束通知只可更新本地展示。

[资源契约](../../src/Core/Public/Content/ResourceContracts.cs)中 `GetPublishedManifest` 列本机发布，`GetActiveResources` 列当前作用域的全部有效根。普通候选使用 `GetCandidates(ResourceTarget, scope)`，专业浏览使用 `GetCreativeResources(kind, scope)`。`WithUsage` 绑定用途、对象与可见范围，`WithDisplayName` 仅提供显示名称。详见[业务用途与候选](../GUI/架构/主题与资源管理.md#业务用途与候选)。

对象选择与原件持有分开。业务只传稳定身份和页面能力。宿主按当前作用域解析并管理使用期，消费方不保留 Unity 对象，也不另建路径缓存。原生句柄、自建纹理、已发布图像与历史图像的处理见[加载与释放](../GUI/架构/主题与资源管理.md#加载与释放)。

`IPresentationApi` 提供 [`ICharacterAppearanceApi.ResolveAppearance`](../../src/Core/Public/Presentation/CharacterAppearance.cs)。传入作用域和 `CharacterAppearance`，取得当前可用的静图、原生帧目录、装扮或模型身份。Core 校验对象、用途、发布身份和页面能力。档案可固定原件，备战和原生装扮消费当前个人选择。[解析](../../src/Core/Presentation/Media/Portraits/AppearanceResolver.cs) · [角色卡与回放的静态取图](../../src/Core/Content/Catalog/RoleArtwork.cs)

需要两个动作的确认时，`ChoiceRequest.AsDialog(message, destructive)` 要求两个选项、正文非空、关闭查看入口。第一项为安全动作，第二项为提交动作。取消和选择分别回到原有业务流程。通用组件由 Core 解析，外部调用者无须提供 Unity 路径或脚本。

在发布声明的必需或可选能力中列出 `GUI.Components`，通过 `session.GetService<IGuiApi>()` 获取。现有 `IViewApi` 在此版本也实现 `IGuiSource`。自定义 HUD 继续通过 `ViewDefinition` 选择锚点、组合、主题和替换对象。

| 调用 | 输入与结果 | 生命周期与失败 |
| --- | --- | --- |
| Register | GuiEntry、打开动作、可选显示条件，返回 GuiRegistration | 默认运行范围、顺序 100。条件只读。相同声明复用，冲突保留原项 |
| Publish | GuiComponentSpec 指定本地 ID、版本、可见范围、包名、预制体路径和有序文本槽 | 提供者包清单之外的资源无法装载。模块关闭释放声明 |
| Resolve | 提供者、本地 ID、最低版本，成功返回 GuiTemplate | 只允许相同主版本且达到下限。缺少声明、越权、版本不符分别返回 SourceUnavailable、NotAuthorized、CapabilityUnavailable |
| GuiTemplate.Bind | 控件键、备用文字、有序值，返回只读 ViewComponent | 消费者、修订和槽位数在挂载时核对。资源损坏时显示备用文字 |
| Update | 当前句柄和新声明，成功返回新句柄 | 同一身份更新。过期句柄返回 StaleRevision |
| Invalidate / Unregister | 当前句柄，返回操作结果 | 重新计算显示或退出登记，不向业务服务重发动作 |

SettingsHome 与 Settings 对应设置首页和可导航工具。带 LeaveSettings 的首页声明其 SettingsView，并将视图挂载到 SettingsPage。目录托管的工具声明 InlineDetail、SettingsView 和 SettingsDetail 挂点。该挂点标识来源，详情在独立窗口层显示。Core 将当前提供者、模块、视图和作用域核对一致后才挂载。首页通过 GUI 服务的 IGuiSettingsDirectory 枚举和打开工具，过期的入口返回失败。离开页签与关闭整个设置窗口分别向 LeaveSettings 传 false 和 true。字段快照的 CanRequestHostChange 表示当前客机是否可向主机申请。可取消的选择可以通过 IChoiceViewLifetime.TrackChoice 绑定到编辑页，释放时按原请求身份撤回。[分类与详情](../AuraTools/业务/通用设置/设置目录.md)

`GuiFloatingButtonSpec` 登记图标、宿主、生命周期和停靠规则。工具由 `GuiEntry` 声明小窗和所属横条，从 `IGuiFloatingApi` 控制展开与关闭。`SetExpanded` 只允许当前可交互页面上仍有可用工具的按钮展开。切换工具时，旧详情退出后重新检查输入占用、来源和阶段。`FloatingDetail` 的挂载和输入使用同一个有效版本与所属模块。普通工具的视图寿命与所在作用域一致，跨阶段的 `GuiAdventureReader` 使用 Runtime 视图。提供模块或适用范围变更后撤回原详情。`IAdventureEvidenceApi.ReadRunSummary` 读取本人档案的状态与战斗引用。`ReadDamageEvidence` 返回同一可见序号内的有效命中、生命与护盾实扣值、成员贡献及证据缺口。`IAdventureOverviewApi.ReadTimeline` 读取本人的历程条目。兼容接口 `ReadOverview` 保留 0.1.142 的读取签名，其中可空的 `Mvp` 字段自 0.1.143 起返回空值。[悬浮组件](../GUI/业务/组件库.md#悬浮按钮)

**独立世界入口**

`Adventure.WorldJourney` 提供 [IWorldJourneyApi.Register](../../src/Core/Public/Adventure/Worlds/WorldJourney.cs)。运行期只有一个提供者占用主界面的门。声明角色、地图、场景、地点前置关系、行动耗时和遭遇参数。`WorldGallery` 给出选角资源目录和四组角色标识、译名。提供者可以在第三个参数 `controls` 中声明一张[书卷与战斗控件图集](../../tools/Build/TerriusVesper/README.md)。未声明时不请求图集，加载失败或尺寸不符时沿用基础控件。控件只复用本页已核验的纹理，焦点和操作分别绑定到每个实例。卡片仅预览，由 `WorldJourney.Hero` 指定唯一可进入的角色。分层素材需按提供者登记并由 Core 核验。地点可以成对声明远景与透明街道图，交互落点按可行走范围的千分比定位。

[WorldGait](../../src/resource/UnityProject/Assets/Core/GUI/WorldStride.cs) 为站立、眨眼与小步提供侧、正、背三组 `WorldStride`，另有八帧基础施法和分动作的 `Clips`。五个视角各有行走和奔跑两组十二帧循环，左右映射为八个方向。转身、待机、触镜、术式与受击图集各八帧。裁切范围使用原图坐标，重心、鞋底和掌心相对各帧左上角。Core 按当前场景实际使用的动作向登记提供者取图。队员和虚影共享图集，步态相位、衣发、手势和照明各自更新。页面重绘后释放不再使用的纹理租约。提供者退出后释放入口、画布与图片，门侧书卷保留自身入口。

十二帧走跑图集可随 `WorldGesture` 提供 `Steps`。每格用原图像素标记发顶纵坐标 `HairY` 和当步鞋底横坐标 `FootX`，按第 0、6 格交替落脚。两者都相对该格左上角，镜像在渲染时处理。省略时保留原鞋底定位。提供时必须与十二格一一对应，发顶在鞋底上方，鞋底横坐标不能越过格边。Core 用这两个点区分屈膝、触地与腾空，身体、掌心和投影共享同一姿势。转身、收势、脚边水花和落地光圈只影响本地表现，不能改变主机判定的位置、方向和时间。

主机与本地使用相同的地面坐标与碰撞范围。行动朝向随位置确认，限当前房间使用。探索加速、起停和浮空不会改变试炼时钟或放宽交互距离。镜面校准使用背面动作和独立镜像。移动施法把腿部步态与术式分开，按出手顺序取得当前效果。房主写入成功后在当次阶段的成员快照中附带 `Reaction` 和 `EchoSource`。前者表示受击、免伤、治疗、倒地或胜利，后者表示结算时回响来源的队员颜色序号，未获得为 −1。只在执行转为结算时触发反馈，重连进入规划页不会重播。

世界的 Gate 指向开场图，SoundFolder 指向同一提供者在 Resources/Audio/ 内登记的目录。Core 只按 [WorldCue](../../src/resource/UnityProject/Assets/Core/GUI/WorldSound.cs) 中的名称读取已核验的 WAV 文件。WorldSound.Decode 要求标准 44 字节头、24 kHz、16 位单声道 PCM，每段最多 20 秒。[JourneyAudio](../../src/Core/Presentation/JourneyAudio.cs) 在旅途期间复用环境声和八个短音源，接入宿主音效音量。失焦暂停，离开时停止并释放。缺失或损坏的声音单独记诊断并静音。脚步与涟漪跟随落脚，校准和战斗结果跟随主机确认，重绘界面不重复触发。

[WorldMagic](../../src/Core/Public/Adventure/Worlds/WorldMagic.cs) 随世界声明六张术式、三张书页、执行时长、回响半径、碎冰系数、图集与书卷。前三张构成初始配置，后三张携带解锁条件和行囊纪念文字。地点按胜利次数选择恢复后的远景。提供者掌握内容与数值，Core 管理行动、计时、轨迹和展示。书页按世界日生效，执行前可以替换或收回。

规划与结算共用同一个顺序计算。房主执行后才开始计时，每轮记录起点和 24 个等时间隔的落脚点。下一轮根据在线成员、合奏顺序和圈内距离分配回响。每个回响只保护一名参与者，每人最多取得一个。房主逐帧记录自己的落脚点，客机在危险边界和临近结算时优先发送最新位置。结算失败时冻结已计算的结果并按相同修订重试。执行中读取存档先暂停，等待房主继续。首版存档读取时补全起始牌组与旧指令顺序，在下一次正常保存时写入当前格式。

Core 将原生大厅用于邀请与连接。`WorldStore` 按提供者、旅途定义和房主账号共同确定单个存档目录，目录名不含原始账号。只有房主确认进入时才可新建或从最近可读的旧档复制。进度、队员和当前修订保存在房主端，旧档保留。接受当前房间认证后的世界加入请求。成员变更取消集合，已开启的试炼按开战名单推进。主机按房间、世界会话、活动阶段、发送者和顺序核对操作，客机只接收在线队伍的展示数据。例见[特瑞厄斯](../Terrias内容/特瑞厄斯.md)。

**书卷与操作页**

`ILibraryArchiveApi` 按提供者登记书卷。同一身份重复提交时，数据源、书签顺序、模板、操作页路径与控制器工厂等声明均须等价。[书卷交互契约](../../src/Core/Public/Presentation/ArchiveInteraction.cs)供新内容使用。

| 接口 | 输入、所有权和结果 |
| --- | --- |
| `ArchiveBook.WithPages` | 传入控制器工厂及可选操作页路径。每次打开创建一个控制器，关闭释放。模板取自同一提供者的书卷包，省略时由 Core 生成通用双栏 |
| `ArchiveBook.AtHouse` | 绑定[主界面位置与图集](../../src/resource/UnityProject/Assets/Core/GUI/HouseEntrance.cs)，直接打开已登记的同一书卷，并撤去该书卷的旧图书馆红绸。岸边范围和门侧落点分别相对原生角色层和门层中心。每个位置只接受一个有效入口 |
| `ArchiveBook.WithHousePanel` | 与 `AtHouse` 配合，通过打开、可见状态和关闭回调关联提供者的详情大窗。与 `WithPages` 互斥。剧情、待处理选择、玩家切换或主界面撤回时关闭并释放入口 |
| `ArchivePages.Source / Bind` | 按书签返回数据源，声明相对节点、文字、图像、占位、提示、动作和拖放组。共享同一来源的书签共享选择。来源失效时允许返回，绑定异常关闭并恢复原生入口 |
| `IArchiveNavigation` | 打开书签、传入上下文、选择记录、调整组合条件。直接进入使用空上下文。捷径可带分类与返回位置 |
| `IArchiveOperations` | 双栏、确认、返回、消息与刷新。提交由业务服务再次核对本人、原对象和修订。刷新重新读取当前页，确认取消不执行提交 |

```mermaid
sequenceDiagram
    participant U as 书卷或地图
    participant M as 提供者操作页
    participant C as Core 个人收藏
    U->>M: 选择目标与装备
    M->>C: 按实例预览转移或交换
    C-->>M: 双方前后属性、修订与预览凭据
    U->>M: 确认
    M->>C: 原预览与操作号
    C->>C: 核对所有者、修订、规则和原回执
    C-->>M: 同次提交双方变动或返回拒绝原因
    M-->>U: 重新读取个人收藏
```

MapTopBar 由地图顶栏排列。Library 表示补充红绸入口，完整档案仍经 ILibraryArchiveApi 注册。ArchiveManagement 的 Group 指向完整档案 ID，Selected 传当前个体。MainMenu 面向确有需要的外部扩展。具名模式仍使用 IAdventureModeApi 注册。

`IFamiliarManagementApi.OpenManagement(scope, plan, partner)` 在原名录能力上允许指定当前伙伴。原个体不在本人名录时返回 StaleRevision。原有双参数调用保持可用。
