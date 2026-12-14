---
name: aura-instrument-diagnostics
description: 为《魔女：终末旅途》的 Core、Terrias、AuraTools 或接入 Core 的 MOD 设计、接入和排查结构化日志。适用于新增业务、追踪主客机操作、定位重复异常、数据提交和高频开销。
---

# 运行诊断埋点

从一次玩家行为开始。需要明确业务模块、可见结果、写入所有者、所在作用域和异步边界。宿主流程尚不清楚时，先沿运行时入口定位读取、写入和退出点。核对[诊断契约](../../../docs/Core系统/Core公共接口.md#运行诊断)和[运行链路](../../../docs/Core/架构/日志与运行诊断.md)。

## 选择事件

1. 画出发起、校验、暂存、权威提交、回执、投影、界面刷新。仅在确有这些阶段时记录。对拒绝、重发与部分提交加分支。标清哪些步骤已产生副作用，哪些步骤可恢复。提交成功只能在取得权威结果后记录。
2. 为每个事件列出稳定英文 ID、系统、类别、等级、可见性、字段类型和聚合规则。逐帧、逐段、逐资源使用 Trace 或 Debug。一般业务拒绝用错误码表达。出现能力降级、数据不一致或真实执行失败时说明受影响范围。
3. 查找并复用已有的作用域、意图、票据、操作、父操作、步骤和修订。以主机真实连接决定执行人，票据关联收发，操作身份关联事务，批次或窗口串起投递、持久化与确认。避免用时间相近推断同一笔操作。对照[共享预设](../../../src/Core/Settings/SharedPresetNetwork.cs)和[记录窗口](../../../src/Core/Records/RecordProjection.cs)。

## 接入

- Core 内部先在 [EventCatalog](../../../src/Core/Diagnostics/Events/EventCatalog.cs) 声明策略，再使用 `Diag.For(log, "system.event")?.Write(("operation", op), ("step", step))`。沿用当前服务绑定的回调。把昂贵参数放在条件调用内部。业务写入、随机消耗、回执发送和计数推进必须独立完成，防止关掉日志时改变结果。
- MOD 通过会话取得 `ILogEventRegistry` 和 `IModuleLogger`。注册 `LogEventSpec`，声明字段和可见性。先判 `IsEnabled` 再构造字段，用有效 `LogContext` 传递身份。对照[洛奈尔注册](../../../src/Mods/Terrias/Roles/Loneer/LoneerMorning.cs)、[星谱进度](../../../src/Mods/Terrias/Roles/Loneer/MorningScore.cs)和[设置保存](../../../src/Mods/AuraTools/Presentation/SettingsPanel.cs)。日志能力缺失时保留原有业务。
- 一次 UI 行为横跨多步时，可用 `ITraceApi.BeginTrace` 建立本机追踪。异步续步显式携带标识。用 `IPerformanceApi` 汇总次数、耗时和字节。不要为采集日志额外读取 Unity 对象、序列化整个存档或复制回放。
- 不记录原始账号、连接凭据、文件正文、隐藏手牌、网络负载、个人路径或草稿。身份字段使用 Identifier，枚举使用 Code。私有事件的重复汇总、错误与重试也必须保持相同可见范围。

- 资源池复用用 `media.open` 与 `media.reuse` 对照，记录首次和再次打开、同时预览、关闭与换版。指标只覆盖同步领取调用。单独观察异步完成和实际帧耗时。核对解码、原图核验和释放失败已在 [事件目录](../../../src/Core/Diagnostics/Events/EventCatalog.cs)登记系统、等级与原因。

## 判断结果

用同一输入核对标准模式与指定范围追踪。确认禁用明细后不会执行字段计算，触发相同意图时只有首次真实提交。查询使用脱敏后的编号。缺页时先区分队列丢失、窗口过期、权限裁剪和真实业务缺段。对照事务回执及最终数据判断结果。诊断文件可以关闭，事务恢复与战斗记录继续沿各自机制工作。

仓库的无界面诊断检查入口为 `./tools/Test/Test.ps1 -Case diagnostics`。联机变化按实际影响选择 actions 与 consistency。明确区分静态核对、隔离运行和开发者实机观察。
