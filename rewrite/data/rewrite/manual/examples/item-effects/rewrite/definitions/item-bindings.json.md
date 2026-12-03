# item-bindings.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
[
  {
    "target": "ew4.item.8",
    "replaceLegacyEffect": true,
    "skills": [
      {"id": "example.item.ward", "instanceId": "ward", "level": 1},
      {"id": "example.item.repair", "instanceId": "repair", "level": 1}
    ]
  },
  {
    "target": "ew4.item.9",
    "value": 17,
    "skills": [{"id": "example.item.ward", "instanceId": "ward", "level": 2}]
  },
  {
    "target": "ew4.item.13",
    "replaceLegacyEffect": true,
    "useSkill": {"id": "example.item.medicine", "instanceId": "use", "level": 2}
  }
]
```
