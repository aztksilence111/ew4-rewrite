# skills.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "id": "example.siege_logistics",
    "nameKey": "攻城补给",
    "descriptionKey": "对要塞伤害乘2.25，炮兵移动额外增加4点，补充兵力仅支付原价的30%。保留原版兵种、将领及行动条件。",
    "kind": "passive",
    "nativeEffects": [
      {"type": "ew4.skill.4", "parameters": {"multiplier": 2.25}},
      {"type": "ew4.skill.6", "parameters": {"bonus": 4}},
      {"type": "ew4.skill.26", "parameters": {"percent": 30}}
    ]
  },
  {
    "id": "example.steadfast_training",
    "nameKey": "坚毅传习",
    "descriptionKey": "免除低落士气惩罚；受主动攻击时25%概率将伤害降至最低；整编传授步兵能力增加2级，最高8级。",
    "kind": "passive",
    "nativeEffects": [
      {"type": "ew4.skill.3"},
      {"type": "ew4.skill.32", "parameters": {"percent": 25}},
      {"type": "ew4.skill.33", "parameters": {"gain": 2, "maximum": 8}}
    ]
  }
]
```
