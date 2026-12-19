# 场景工具箱中的记录与大厅状态

与 [Core 换装和工具箱](../../../../Core/GUI/Masters/SceneTools/README.md) 共同组成第二阶段 A 美术母版。[分层清单](ArtSheet.json) 记录各张的尺寸、位置和素材引用。联机头像与记录使用排样数据。战斗底图为单人实机画面，双人统计用于核对两行布局。

| 玩家入口 | 样张 |
| --- | --- |
| 备战 | [大厅状态](LobbyStatus.svg) · [最近五局 DPT](DptHistory.svg) · [单局统计](PastScore.svg) · [历史历程](TripHistory.svg) · [历程详情](PastTrip.svg) |
| 冒险地图 | [本局累计](RunDpt.svg) · [最近战斗](Latest.svg) · [事件时间线](Journey.svg) · [交易详情](Purchase.svg) |
| 本局没有记录 | [DPT](NoScores.svg) · [冒险历程](NoHistory.svg) |
| 战斗统计 | [单人](SoloDpt.svg) · [双人](FightDpt.svg) · [本局](FightRun.svg) · [回合](Round.svg) · [成员](Member.svg) |
| 保持显示 | [单人固定](SoloPin.svg) · [双人固定](Pinned.svg) · [出牌期间](Action.svg) |
| 战斗历程 | [当前事件](FightJourney.svg) · [查看战斗](FightEvent.svg) |
| 临时统计 | [尚未开启](TempOff.svg) · [手动开始后](TempOn.svg) |

队伍 DPT 以同一范围内的有效生命伤害与实际破盾总和除以已开始的回合数。成员合计含其伙伴贡献。示例中的 1,100 点生命伤害和 180 点破盾构成 1,280 点总伤害，4 回合的队伍 DPT 为 320。战斗窗口不显示历史 MVP。

当前数据缺失时保留原位说明，历史记录由玩家主动进入。临时统计样例从第 3 回合开始，较早的回合不补数。收起不等于停止，结束战斗自动清除。以上为已确认的显示语义，母版只切换画面。
