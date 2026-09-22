# 冒险历程与官方美餐 CG 修复验收（2026-09-22）

本次修复已更新仓库内产品包。实际 Steam 安装目录未覆盖；原始玩家数据库与存档未修改。

## 冒险历程

- 正式进入冒险后建档，准备阶段不建立记录；按存档与玩家视角续接。
- 返回主菜单、切换存档、离开房间、退出程序时暂存；原生删除旧存档只结算对应记录为丢弃。
- 正常结算先记录真实结果，后续重复结算或存档删除不覆盖终态。
- 累计单调时钟时长，包含暂停菜单、思考和配置，排除离线及主菜单间隔；10 秒检查点支持中断恢复。
- Schema 4 保留旧事件、快照和战斗关联；缺少计时依据的历史记录不伪造时长，不按相近时间强行合并。

## CG

- 官方默认资源包升级至 v5，协议仍为 v4；解决 career_18 内容更新导致同版本安装冲突、整个包未激活的问题。
- 为 16 个官方美餐资源补齐现有 CG 声明中的中文展示名；覆盖 18 个官方角色身份。
- 美餐空列表区分资源包加载失败；MOD 健康检查报告默认资源激活失败。
- 保留玩家资源与覆盖；重复注册幂等，继续拒绝同版本不同内容。

## 已执行验证

| 验证 | 结果 |
| --- | --- |
| `AuraToolsExp-Dev.Tests --suite adventure-archive` | 109 项断言通过 |
| `tools/Test-AuraToolsExp.ps1 -SkipBuild -SkipModelIntegration` | 2282 项行为断言及内容、边界验证通过 |
| `tools/Test-AuraSharedCore.ps1` | 1325 项断言通过，含旧资源安装→冲突拒绝→升级激活与覆盖保留 |
| `tools/Test-AuraCgShared.ps1` | 207 项断言通过 |
| `tools/Test-OfficialFeastCg.ps1` | 官方身份、资源、展示名和 v4 升级边界通过 |
| 产品构建、唯一发布器与 DLL 包装校验 | 通过，编译无警告或错误 |
| 48 条玩家历史记录的一致性副本迁移 | 通过；全部非档案主表逐行内容哈希、档案 ID 和 SQLite 完整性校验不变 |
| `tools/Test-AdventureArchiveGame.ps1` | 隔离真实游戏中 20 项检查通过 |

真实游戏检查使用当前安装的原生程序集及资源、仓库产物的独立副本和隔离存档路径。
通过真实 `RoleTable.Listen`、`GameSaveManager.Select`、`SaveInfo.Delete`、
`GameApp.ReturnToMenu` 和结算 UI 回调验证采集；验证 `Time.timeScale=0` 下仍计时。
官方 career_17/18 从生产目录可查询、可由 Unity 解码；生产配置页经 URP 离屏渲染与像素检查，
缩略图和中文名称已人工检查。测试没有完整跑完一轮冒险，也没有启动多人房间；多人关联和恢复由行为测试覆盖。

当前安装原生 Witch.dll 与仓库 Managed 参考并非同一哈希，隔离验收的两者哈希和产品 DLL 一致性
记录于验收收据。未以隔离测试替代生产安装流程，未修改部署器的 Managed/验证收据检查。

- [验收收据](../../artifacts/adventure-cg-fix/2026-09-22/acceptance.json)
- [玩家历史副本迁移结果](../../artifacts/adventure-cg-fix/2026-09-22/migration-result.json)
- [隔离真实游戏结果](../../artifacts/adventure-cg-fix/2026-09-22/native-game-result.json)
- [阿米莉娅美餐配置页截图](../../artifacts/adventure-cg-fix/2026-09-22/feast-career-17.png)
