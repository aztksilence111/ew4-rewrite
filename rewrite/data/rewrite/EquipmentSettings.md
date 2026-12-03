# 装备完整属性与Lua技能引用

入口字段：`equipmentSettings`；资源路径：`rewrite/EquipmentSettings.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/NUMERIC_SETTINGS.md)。

## 直接编辑原属性

本文件已展开原版实际使用的属性和数值，不再只提供空模板。保留 `emptyTemplates:true` 与现有路径；完整原值表表示继承默认规则，不改变原存档身份。修改后重新封包导入，无须重编 APK；加载后使用缓存，局内不读取 JSON。

共54款装备和消耗品，LegacyIds保留228个实际ID的归属；修改一款即作用于整组。Skills引用已注册的JSON/Lua技能，UseSkill引用消耗品使用技能。[装备数值对照](definitions/numeric-items.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
[
  {
    "Id": 8,
    "Name": "战地帐篷",
    "Description": "野外回复6，防御增加2，承受普通战斗伤害减少4%。",
    "LegacyIds": [10801, 10802, 10803],
    "Price": 250,
    "TargetCategory": "all",
    "FieldHealing": 6,
    "DefenseBonus": 2,
    "Skills": [{"id": "example.equipment.ward", "instanceId": "ward", "level": 2}]
  },
  {
    "Id": 13,
    "Name": "战地药包",
    "Description": "回复量随技能等级和本局使用次数增长。",
    "LegacyIds": [],
    "Price": 50,
    "Consumable": true,
    "ReplaceLegacyEffect": true,
    "UseSkill": {"id": "example.equipment.medicine", "instanceId": "medicine", "level": 2}
  }
]
```
