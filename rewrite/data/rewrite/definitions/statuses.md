# 持续状态

直接打开 APK 内的 `assets/rewrite/definitions/statuses.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`statuses`；JSON 中引用为 `rewrite/definitions/statuses.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `[]`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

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
