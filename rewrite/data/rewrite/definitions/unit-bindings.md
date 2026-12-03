# 兵种技能与特性绑定

入口字段：`unitBindings`；资源路径：`rewrite/definitions/unit-bindings.json`。已在 `extension.json` 注册。

空文件应写 `[]`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
[
  {"target": "ew4.unit.fra.heavy_artillery.1", "mode": "append", "skills": [
    {"id": "example.summon", "instanceId": "unit.summon", "order": 0},
    {"id": "example.teleport", "instanceId": "unit.teleport", "order": 1},
    {"id": "example.blast", "instanceId": "unit.blast", "order": 2, "level": 2},
    {"id": "example.rally", "instanceId": "unit.rally", "order": 3},
    {"id": "example.poison", "instanceId": "unit.poison", "order": 4},
    {"id": "example.cleanse", "instanceId": "unit.cleanse", "order": 5}
  ]}
]
```
