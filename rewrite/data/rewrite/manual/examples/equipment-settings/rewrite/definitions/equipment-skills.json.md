# equipment-skills.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.equipment.ward",
    "nameKey": "护卫",
    "descriptionKey": "每级减少2%的普通战斗伤害。",
    "kind": "passive",
    "effects": [{"event": "combat.modify_incoming_damage", "operation": "damage_multiplier", "value": 1,
      "script": "rewrite/scripts/equipment.lua", "function": "ward"}]
  },
  {
    "id": "example.equipment.medicine",
    "nameKey": "战地治疗",
    "descriptionKey": "每级回复10点生命，另加本局此实例的使用次数。",
    "kind": "active",
    "target": "self",
    "endsAction": false,
    "cooldown": 0,
    "cost": {"money": 0, "industry": 0, "food": 0},
    "effects": [{"event": "skill.activate", "operation": "heal", "value": 10,
      "script": "rewrite/scripts/equipment.lua", "function": "medicine"}]
  }
]
```
