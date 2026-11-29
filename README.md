# Aura MOD

本仓库保存《魔女的终末旅途》的 Terrias 内容 MOD、AuraToolsExp 工具 MOD，以及两个产品使用的共享实现。

| 内容 | 位置 |
| --- | --- |
| Terrias 玩法、事件与宿主接入 | [Terrias Runtime](src/Terrias/Runtime/) |
| Terrias 的卡牌、角色、文本与资源 | [Terrias](src/resource/Terrias/) |
| AuraToolsExp 工具模块与战斗逻辑 | [AuraToolsExp Runtime](src/AuraToolsExp/Runtime/)、[BattleCore](src/AuraToolsExp/BattleCore/) |
| AuraToolsExp 配置和资源 | [AuraToolsExp](src/resource/AuraToolsExp/) |
| 共享程序集的源码范围 | [Aura.Shared.csproj](src/shared/Aura.Shared/Aura.Shared.csproj) |
| 游戏宿主程序集与原生依赖 | [Managed](src/host/Managed/)、[Plugins](src/host/Plugins/) |
| 旧玩法、架构和美术设计参考 | [Terrias 技术索引](docs/Terrias/README.md)、[AuraToolsExp](docs/AuraToolsExp/)、[战斗 AI](docs/AuraCombatAI/README.md)、[项目 skills](.codex/skills/) |

## 当前设计与目录

[双 Mod 架构讨论稿](docs/重构设计/README.md)列出实际目录、游戏包映射、两个产品的模块划分、共享依赖和逐模块验收要点。编译输出放在 `build/`；可安装包使用 `dist/<Mod>/`，本地其他资料使用 `materials/`。

## 重构约定

两个 MOD 将重新设计，允许破坏式、不兼容的改动。现有代码、资源、设计文档和 skill 用于盘点已有能力、讨论取舍。新架构和最终玩法以接下来的设计为准。

先为各系统明确完整的玩法和行为、自动测试、所需日志与分析方法，以及手动验收步骤和通过条件，再统一安排分阶段开发。每个阶段覆盖该阶段设计中的全部内容。阶段内只执行自动测试；阶段完成表示已具备手动验收条件。手动验收失败时，保留复现操作和对应日志，分析原因并据此制定下一阶段方案。
