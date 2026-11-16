# BUFF 创建、合并与生命周期程序

本轮 implementation-r18 仅修改 AuraToolsExp 及其专用核心、测试和工具。生产核心新增统一 BUFF 程序与通用程序宿主；本体全部战斗依赖仍未闭合，P2 不标记完成。

## 本轮落地

NativeBuffPrograms 将创建、合并、设置层数、持续时间减少、激活、清理、贡献回滚、表现后事件及销毁放入既有 VM 和事件调度栈。动态调用 ApplyScript／ClearScript 也使用同一保存栈。暂停点不再只位于内容回调内部，回调前后的生命周期步骤都能恢复。

NativeBuffEnvironment 从冻结规则包构建内容和框架程序集合。它使用共同的 NativeBuffRuntime 状态步骤，要求宿主明确绑定表现、命令、PropertyWatcher 和销毁效果；缺失能力必须拒绝。IStatusManager.AddBuff(string,int)、IBuffItem.ClearBuff 和 Level setter 已能转入这些程序。ScriptExecutor.AddBuff 的完整 ForEachObject／来源事件链还未接通，不能把这些接口绑定算成全部加 BUFF 入口完成。

旧 NativeBuffLifecycle 同步执行实现移出产品核心，仅保留在专用测试工程中作为回归参照；不再作为产品执行入口。对应源码保留在历史版本归档中。

## 与本体一致的顺序

- StatusManager 字符串入口检查 BUFF 栏、对象有效性和零层数；零层数直接返回，不触发 GetBuff 或旁白。配置重载保留其不同入口行为。
- BuffBarUI 字符串入口先触发 GetBuff，再查字典。已有条目使用同一物理实例合并层数；配置重载不触发 GetBuff。
- 新建配置恢复默认 Vars、Tag 和缓存脚本委托，创建独立 executor 和目标列表。
- 初始层数写 backing field 并限制上限，不提前调用 Level setter。Init 插入字典，设置 Self、目标列表及 stack，再激活 ApplyScript，最后触发层数事件和 UpdateBuff。
- 匹配源码中，这个创建位置没有直接运行 InitScript；工具提示更新另有调用，不能自行补一次 Init。
- 清理先设置 HasClear、撤销旧监听，再运行 ClearScript。ClearScript 的重入受到保护，新注册的监听保留到销毁时再次清理。
- 销毁任务保存在状态中，不能仅靠宿主收到一次通知；销毁完成才从队列移除。

BUFF 字典现在保存原生槽位和空槽链。删除后重新创建会复用正确槽位，不能简单追加到列表尾部。诊断编码升至 v13，同时补采本体语言、BUFF 栏可用性／权限和 executor 的 PropertyWatcher 数量。

规则导出补充配置缓存的编译状态及脚本委托清单，构造时据此复制缓存。旧规则包仍可读取，但缺少这些构造证据时不能执行新建 BUFF。

## 身份和表现边界

新 DataConfig 的 Guid 是不可预知的原生对象身份。纯环境分配新的不透明身份，不读取未来实机 Guid。对照验证实例保持、引用别名和其余 Vars；不能据此声称任意依赖 Guid 字符内容的程序都已适配。

新 BUFF 提示使用本体新建的私有 System.Random。当前验证宿主显式观察已审查的提示、动画和命令阶段，没有将其冒充共享战斗 RNG，也没有宣称完整界面状态已逐字段对齐。未知表现、非空 PropertyWatcher、远程目标或未绑定的原子 ScriptExecute 监听仍会拒绝。

## 验证范围

离线覆盖在 Apply 选择处暂停、确认／取消后的继续执行、创建不重复、合并保持身份、上限、减少、清理重入、晚注册监听和延迟销毁。

实机使用 buff_impregnable：清除场景起始条目后，先独立预测再调用本体 AddBuff，检查构造字段、初始变量、executor 引用、目标列表版本、字典顺序／空槽、属性贡献位值、正负层数合并、清理和销毁。预测文件在对应原生操作之前保存。表现和命令仍有明确的测试绑定；该结果是机械创建／合并与生命周期对照，不是任意 BUFF 或整场战斗的全部后置状态证明。

普通攻击和防御继续保留原有完整后置状态差分。版本回执记录最终实机场景、核心断言、发布件与受保护文件校验。

## 继续工作

接下来仍需绑定完整 ScriptExecutor.AddBuff 来源事件／运输分支、非空 PropertyWatcher、附加效果和未适配内容，再把整个出牌／伤害外层与一般 BUFF 战斗接入同一续执行栈。当前通用 BUFF 程序宿主不等于已经放开普通出牌宿主的所有能力限制。完整本体规则闭包通过前，模型、搜索、训练和 200 ms 资格保持关闭。
