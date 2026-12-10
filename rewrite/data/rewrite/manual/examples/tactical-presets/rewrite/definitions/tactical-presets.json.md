# tactical-presets.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.breakthrough", "nameKey": "突击行军",
    "descriptionKey": "本部步兵每个所属方回合开始移动预算+2，主攻结束后额外获得1次完整行动。对要塞伤害乘1.5。",
    "nativeEffects": [{"type": "ew4.skill.4", "parameters": {"multiplier": 1.5}}],
    "presets": [
      {"type": "movement_support", "source": {"categories": ["infantry"]}, "bonus": {"movement": 2}},
      {"type": "extra_action", "source": {"categories": ["infantry"]}, "perTurn": 1}
    ]
  },
  {
    "id": "example.layered_command", "nameKey": "梯次协同",
    "descriptionKey": "本国步兵在来源3格内主攻伤害+15%，2格内所受反击伤害−15%，1格内最大射程+1；1格内无将步兵按满血档位结算攻击次数。",
    "presets": [
      {"type": "combat_support", "recipients": {"categories": ["infantry"], "radius": 3, "count": 32}, "bonus": {"attack": 0.15}},
      {"type": "combat_support", "recipients": {"categories": ["infantry"], "radius": 2, "count": 32}, "bonus": {"counterDefense": 0.15}},
      {"type": "range_support", "recipients": {"categories": ["infantry"], "radius": 1, "count": 32}, "bonus": {"range": 1}},
      {"type": "full_strength", "recipients": {"categories": ["infantry"], "conditions": ["no_commander"], "radius": 1, "count": 32}}
    ]
  },
  {
    "id": "example.cohesion", "nameKey": "整队互助",
    "descriptionKey": "所属方回合开始，为2格内生命比例最低的3支受损本国步兵各恢复6点或最大生命的8%，取较大值；另使2格内士气最低的3支本国步兵恢复至正常。",
    "presets": [
      {"type": "recovery_support", "recipients": {"categories": ["infantry"], "conditions": ["damaged"], "radius": 2, "count": 3}, "bonus": {"heal": 6, "healFraction": 0.08}},
      {"type": "morale_support", "recipients": {"categories": ["infantry"], "radius": 2, "count": 3, "sort": "morale"}, "bonus": {"moraleFloor": 0}}
    ]
  },
  {
    "id": "example.pursuit", "nameKey": "战果接续",
    "descriptionKey": "1格内处于高昂士气的本国步兵主攻击毁目标后恢复攻击并保留战前剩余移动，每队每个所属方回合1次。本部击毁后为1格内生命比例最低的2支其他本国步兵各恢复最大生命的10%，并为士气最低的1支其他本国步兵鼓舞一级；两种支援各每回合1次。",
    "presets": [
      {"type": "kill_continuation", "recipients": {"categories": ["infantry"], "conditions": ["high_morale"], "radius": 1, "count": 32}, "perTurn": 1},
      {"type": "battle_recovery", "trigger": "kill", "recipients": {"categories": ["infantry"], "other": true, "radius": 1, "count": 2}, "bonus": {"healFraction": 0.1}, "perTurn": 1},
      {"type": "battle_morale", "trigger": "kill", "recipients": {"categories": ["infantry"], "other": true, "radius": 1, "count": 1, "sort": "morale"}, "bonus": {"moraleChange": 1}, "perTurn": 1}
    ]
  }
]
```
