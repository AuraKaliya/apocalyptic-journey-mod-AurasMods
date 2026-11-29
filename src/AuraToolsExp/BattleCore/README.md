# AuraToolsExp BattleCore

BattleCore 是 AuraToolsExp 的战斗规则与状态模拟模块。规则执行、状态快照和决策接口保留为重构参考。

| 内容 | 源码 |
| --- | --- |
| 目标框架与编译范围 | [工程文件](AuraToolsExp.BattleCore.csproj) |
| 战斗规则与执行过程 | [Rules](Rules/) |
| 状态表示与序列化 | [BattleSnapshot](BattleSnapshot.cs)、[SnapshotCodec](SnapshotCodec.cs) |
| 决策请求、动作和返回值 | [DecisionContracts](DecisionContracts.cs) |

模拟、原生行为和训练方案的历史设计见[战斗 AI 设计索引](../../../docs/AuraCombatAI/README.md)。
