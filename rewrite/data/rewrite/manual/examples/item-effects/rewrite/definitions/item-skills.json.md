# item-skills.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.item.ward", "nameKey": "护佑", "descriptionKey": "普通战斗承伤降低20%，所属方回合开始恢复生命。",
    "kind": "passive",
    "effects": [
      {"event": "combat.modify_incoming_damage", "operation": "damage_multiplier", "value": 0.8},
      {"event": "turn.start", "operation": "heal", "value": 4,
       "script": "rewrite/scripts/items.lua", "function": "ward"}
    ]
  },
  {
    "id": "example.item.repair", "nameKey": "野战补给", "descriptionKey": "恢复20点生命，冷却2回合。",
    "kind": "active", "target": "self", "range": 0, "cooldown": 2, "endsAction": false,
    "effects": [{"event": "skill.activate", "operation": "heal", "value": 20}]
  },
  {
    "id": "example.item.medicine", "nameKey": "振奋药剂", "descriptionKey": "恢复生命并获得持续2个所属方回合的振奋状态。",
    "kind": "active", "target": "self", "range": 0, "cooldown": 0, "endsAction": false,
    "effects": [
      {"event": "skill.activate", "operation": "heal", "value": 10,
       "script": "rewrite/scripts/items.lua", "function": "medicine"},
      {"event": "skill.activate", "operation": "apply_status", "status": "example.item.vigor", "duration": 2, "value": 1}
    ]
  }
]
```
