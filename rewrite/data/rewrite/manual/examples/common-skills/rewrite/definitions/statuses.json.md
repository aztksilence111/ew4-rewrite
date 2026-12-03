# statuses.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.vigor", "nameKey": "鼓舞", "descriptionKey": "移动力上限增加3，造成伤害乘1.2，受到普通战斗伤害乘0.8。",
    "stacking": "refresh", "maxStacks": 1,
    "effects": [
      {"event": "movement.modify", "operation": "movement_add", "value": 3},
      {"event": "combat.modify_damage", "operation": "damage_multiplier", "value": 1.2},
      {"event": "combat.modify_incoming_damage", "operation": "damage_multiplier", "value": 0.8}
    ]
  },
  {
    "id": "example.poisoned", "nameKey": "中毒", "descriptionKey": "所属回合开始时每层受到4点直接伤害。",
    "stacking": "stack", "maxStacks": 3,
    "effects": [{"event": "turn.start", "operation": "damage", "value": 4,
      "script": "rewrite/scripts/abilities.lua", "function": "poison_tick"}]
  }
]
```
