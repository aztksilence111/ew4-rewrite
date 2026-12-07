# 兵种技能与特性绑定

直接打开 APK 内的 `assets/rewrite/definitions/unit-bindings.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`unitBindings`；JSON 中引用为 `rewrite/definitions/unit-bindings.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `[]`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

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
