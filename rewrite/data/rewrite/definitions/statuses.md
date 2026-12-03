# 持续状态

入口字段：`statuses`；资源路径：`rewrite/definitions/statuses.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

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
