# 魔女：终末旅途 · Aura MOD

本项目为《魔女：终末旅途》开发两个独立 MOD。Terrias 扩展角色、卡牌、游玩模式与奖励；AuraTools 为开放的数据和设置提供管理界面。

重构期间按本次改动选择测试。参见[按需测试](docs/测试/按需测试.md)、[开发环境与构建](docs/构建发布/开发环境.md)、[Core 公共接口](docs/Core系统/Core公共接口.md)和[项目开发规范](AGENTS.md)。

从[项目结构与运行架构](docs/总体架构/项目结构与运行架构.md)查看两张总图。重构详细设计给出了[源码目录](docs/总体架构/项目结构与运行架构.md#业务与目录)、[工程引用与装载](docs/总体架构/项目结构与运行架构.md#程序集与装载)和[安装包与玩家文件](docs/总体架构/项目结构与运行架构.md#安装包与玩家文件)。业务盘点按[Core 系统](docs/Core系统/业务与流程.md)、[AuraTools 功能](docs/AuraTools功能/业务与流程.md)和[Terrias 内容](docs/Terrias内容/业务与流程.md)分别维护。

本机 Unity 工程入口、游戏反编译与资源索引见[开发环境与游戏资料](docs/构建发布/开发环境.md)。

发布前从 [MOD 文案维护](docs/构建发布/MOD信息/文案维护.md)进入两款 MOD 的介绍、公告和游戏内概要。用 [MOD 信息更新 Skill](.codex/skills/aura-update-mod-info/SKILL.md) 按各自上次实际发布的提交整理变化。

设计 MOD 调用时查阅 [Core 公共接口的 C# 类型与服务目录](docs/Core系统/Core公共接口.md#c-调用入口与类型)，或直接看[自制卡联机与战后领奖](docs/Core系统/Core公共接口.md#两条端到端调用)。从宿主流程推导接口的查证方法见[业务接口设计 skill](.codex/skills/aura-design-core-interfaces/SKILL.md)。
