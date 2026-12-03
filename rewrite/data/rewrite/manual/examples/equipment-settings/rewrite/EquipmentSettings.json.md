# EquipmentSettings.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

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
