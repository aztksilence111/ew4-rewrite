# preset-skills.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "preset.march",
    "nameKey": "行军",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "movementBonus": 1
      }
    }
  },
  {
    "id": "preset.guard",
    "nameKey": "坚守",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "defenseBonus": 1
      }
    }
  },
  {
    "id": "preset.supply",
    "nameKey": "补给",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "fieldHealing": 3
      }
    }
  },
  {
    "id": "preset.attack",
    "nameKey": "强攻",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "attackBonus": 2
      }
    }
  },
  {
    "id": "preset.attack_flag",
    "nameKey": "进攻军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentAttack": 1
      }
    }
  },
  {
    "id": "preset.defense_flag",
    "nameKey": "防御军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentDefense": 1
      }
    }
  },
  {
    "id": "preset.healing_flag",
    "nameKey": "救护军旗",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "adjacentHealing": 2
      }
    }
  },
  {
    "id": "preset.drum",
    "nameKey": "军鼓",
    "preset": {
      "type": "equipment",
      "equipmentEffects": {
        "fullAttackRolls": true
      }
    }
  },
  {
    "id": "preset.item_reference",
    "nameKey": "引用军鼓装备",
    "preset": {
      "type": "equipment",
      "equipmentItem": "ew4.item.7"
    }
  },
  {
    "id": "preset.hydrology",
    "nameKey": "水文学",
    "preset": {
      "type": "hydrology"
    }
  },
  {
    "id": "preset.instructor",
    "nameKey": "教官",
    "preset": {
      "type": "instructor",
      "trainingDiscountPercent": 10,
      "unitExperienceMultiplier": 2
    }
  },
  {
    "id": "preset.anti_cavalry",
    "nameKey": "骑兵克制",
    "preset": {
      "type": "anti_unit",
      "targetCategories": [
        "cavalry"
      ],
      "damageBonusPercent": 10
    }
  },
  {
    "id": "preset.crossfire",
    "nameKey": "交叉火力",
    "preset": {
      "type": "crossfire",
      "counterattackBonusPercent": 10
    }
  },
  {
    "id": "preset.artillery_close",
    "nameKey": "炮兵冲锋",
    "preset": {
      "type": "artillery_close",
      "damageBonusPercent": 10
    }
  },
  {
    "id": "preset.tactical_mastery",
    "nameKey": "战术精通",
    "preset": {
      "type": "tactical_mastery",
      "chancePercent": 10
    }
  },
  {
    "id": "preset.surprise",
    "nameKey": "出其不意",
    "preset": {
      "type": "surprise",
      "chancePercent": 10
    }
  },
  {
    "id": "preset.arrogant",
    "nameKey": "傲慢",
    "preset": {
      "type": "arrogant",
      "incomingDamagePercent": 5,
      "targetPriorityBonus": 10
    }
  },
  {
    "id": "preset.reckless",
    "nameKey": "鲁莽",
    "preset": {
      "type": "reckless",
      "damageBonusPercent": 10,
      "counterattackPenaltyPercent": 10
    }
  },
  {
    "id": "preset.aged",
    "nameKey": "衰老",
    "preset": {
      "type": "aged",
      "defensePenalty": 1
    }
  },
  {
    "id": "preset.careless",
    "nameKey": "疏忽大意",
    "preset": {
      "type": "careless",
      "chancePercent": 5,
      "incomingDamagePercent": 100
    }
  }
]
```
