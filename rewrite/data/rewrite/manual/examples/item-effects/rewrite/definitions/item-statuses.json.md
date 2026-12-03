# item-statuses.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.item.vigor", "nameKey": "振奋", "descriptionKey": "移动上限+2，普通战斗承伤降低10%。",
    "stacking": "refresh", "maxStacks": 1,
    "effects": [
      {"event": "movement.modify", "operation": "movement_add", "value": 2},
      {"event": "combat.modify_incoming_damage", "operation": "damage_multiplier", "value": 0.9}
    ]
  }
]
```
