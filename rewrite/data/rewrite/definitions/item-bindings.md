# 装备与消耗品技能绑定

入口字段：`itemBindings`；资源路径：`rewrite/definitions/item-bindings.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](../manual/docs/porting/ITEM_EFFECTS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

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
