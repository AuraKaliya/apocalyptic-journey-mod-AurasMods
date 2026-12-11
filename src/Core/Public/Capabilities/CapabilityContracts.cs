using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Capabilities;

/// <summary>分类只用于浏览。移动领域不改变引用、存档或依赖。</summary>
public enum CapabilityDomain
{
    Context, // A01 上下文
    Math, // A02 数值与表达式
    Logic, // A03 条件与逻辑
    Collection, // A04 集合与对象选择
    Random, // A05 随机与概率
    State, // A06 状态与记忆
    Flow, // A07 流程控制
    Limits, // A08 触发限制
    Content, // B01 内容定义
    Identity, // B02 玩家与游戏对象
    Careers, // B03 角色与职业
    Cards, // B04 卡牌
    Battle, // B05 战斗流程
    Combat, // B06 战斗属性与效果结算
    Buffs, // B07 状态与持续效果
    Fields, // B08 场地与游戏规则
    Companions, // B09 伙伴、精灵与召唤单位
    Familiars, // B10 使魔
    Equipment, // B11 装备与长期资产培养
    Inventory, // B12 物品、货币与资源
    Adventure, // B13 冒险与玩法模式
    Map, // B14 地图、节点与事件
    Shop, // B15 商店与交易
    Rewards, // B16 奖励与分配
    Interaction, // C01 玩家交互
    Gui, // C02 界面业务接入
    Presentation, // C03 音画与剧情
    Archives, // C04 档案与图鉴
    Settings, // C05 设置与预设
    Records, // C06 战斗记录与贡献证据
    Journal, // C07 冒险历程
    Replay, // C08 战斗回放
    Simulation, // C09 战斗试算
    Analysis, // C10 统计与分析
    Workshop, // C11 工坊与玩家创作
    Registration, // D01 模块与能力注册
    Lifecycle, // D02 生命周期与作用域
    Hooks, // D03 事件与业务挂接
    Operations, // D04 操作、事务与回执
    Network, // D05 联机指令与数据同步
    Files, // D06 持久化与数据迁移
    Resources, // D07 发布资源管理
    Consistency, // D08 配置与版本一致性
    Diagnostics, // D09 日志、追踪与性能诊断
    Hosting, // D10 宿主适配与能力可用性
}

public enum CapabilityKind { Trigger, Query, Selector, Condition, Expression, Transform, Action, Flow, State, Template }
public enum CapabilityLevel { Business = 1, Mechanism = 2 }
public enum ImplementationKind { Primitive, Composite, CustomHandler }
public enum CapabilityVisibility { Feature, Provider, Public }
[Flags]
public enum CapabilityEffects
{
    None = 0, Writes = 1, Stages = 2, Random = 4, Interaction = 8, Persistent = 16,
    Shared = 32, MayWait = 64, Presentation = 128, Management = 256
}

/// <summary>版本与稳定身份分开。不同主版本必须分别请求，禁止按加载次序猜测。</summary>
public abstract class CapabilityKey
{
    public string Provider { get; }
    public CapabilityKind Kind { get; }
    public string LocalId { get; }
    public int Major { get; }
    public string Id { get; }
    public Type Input { get; }
    public Type Output { get; }
    internal CapabilityKey(string provider, CapabilityKind kind, string localId, int major, Type input, Type output)
    {
        Provider=provider; Kind=kind; LocalId=localId; Major=major;
        Id=provider+"/"+kind+"/"+localId; Input=input; Output=output;
    }
    internal bool Matches(CapabilityKey other) => Id==other.Id && Major==other.Major && Input==other.Input && Output==other.Output;
}

public sealed class CapabilityKey<TIn,TOut> : CapabilityKey
{
    public CapabilityKey(string provider, CapabilityKind kind, string localId, int major=1)
        : base(provider,kind,localId,major,typeof(TIn),typeof(TOut)) { }
}

/// <summary>不可变声明。默认仅本功能可见。绑定不会自动授权工坊、联机写入、试算或回放。</summary>
public sealed class CapabilityDescriptor
{
    public CapabilityKey Key { get; }
    public CapabilityDomain Domain { get; }
    public string Title { get; }
    public CapabilityLevel Level { get; }
    public ImplementationKind Implementation { get; }
    public CapabilityVisibility Visibility { get; }
    public CapabilityEffects Effects { get; }
    public CapabilityKey? Source { get; }
    public CapabilityDescriptor(CapabilityKey key, CapabilityDomain domain, string title, CapabilityLevel level,
        ImplementationKind implementation=ImplementationKind.CustomHandler,
        CapabilityVisibility visibility=CapabilityVisibility.Feature, CapabilityEffects effects=CapabilityEffects.None,
        CapabilityKey? source=null)
    {
        Key=key; Domain=domain; Title=title; Level=level; Implementation=implementation;
        Visibility=visibility; Effects=effects; Source=source;
    }
    internal bool Equivalent(CapabilityDescriptor d) => Key.Matches(d.Key) && Domain==d.Domain && Title==d.Title &&
        Level==d.Level && Implementation==d.Implementation && Visibility==d.Visibility && Effects==d.Effects &&
        (Source==null ? d.Source==null : d.Source!=null && Source.Matches(d.Source));
}

/// <summary>只可由原登记者更新或撤销。旧修订无法覆盖新声明。</summary>
public sealed class CapabilityRegistration
{
    public CapabilityDescriptor Descriptor { get; }
    internal CapabilityRegistration(CapabilityDescriptor descriptor) { Descriptor=descriptor; }
}

/// <summary>依赖就绪时绑定。声明更新或撤销后须重新绑定。关场只使旧业务输入失效。</summary>
public delegate Result<TOut> CapabilityCall<in TIn,TOut>(TIn input);

/// <summary>
/// 每次运行共享目录。服务绑定调用模块，CreateFeature 隔离同模块内的私有声明。
/// RegisterRead 只接收同步只读处理器。Project 在绑定时检查完整依赖链，继承源的可见范围和只读约束。
/// 相同身份、声明及委托等价时幂等。显式修改须带原登记凭据。模块结束自动释放。
/// </summary>
public interface IBusinessCapabilities
{
    IBusinessCapabilities CreateFeature();
    Result<IReadOnlyList<CapabilityDescriptor>> List();
    Result<CapabilityCall<TIn,TOut>> Bind<TIn,TOut>(CapabilityKey<TIn,TOut> key);
    Result<CapabilityRegistration> RegisterRead<TIn,TOut>(CapabilityDescriptor descriptor,
        CapabilityCall<TIn,TOut> handler, CapabilityRegistration? replace=null);
    Result<CapabilityRegistration> Project<TIn,TValue,TOut>(CapabilityDescriptor descriptor,
        CapabilityKey<TIn,TValue> source, CapabilityCall<TValue,TOut> project, CapabilityRegistration? replace=null);
    Result<Unit> Unregister(CapabilityRegistration registration);
}
