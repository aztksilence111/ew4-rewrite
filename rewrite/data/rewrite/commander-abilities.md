# 将领能力栏与高星显示

入口字段：`commanderAbilities`；资源路径：`rewrite/commander-abilities.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/COMMANDER_ABILITIES.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "order": ["infantry", "demo.air", "cavalry", "artillery", "naval", "fort", "commerce", "movement", "training"],
  "abilities": [
    {"id": "demo.air", "nameKey": "航空能力", "icon": "upgrade_tag_ship.png", "defaultValue": 0}
  ],
  "commanders": {
    "ew4.commander.1": {"demo.air": 8}
  },
  "units": {
    "ew4.unit.fra.light_infantry.0": "demo.air"
  },
  "inheritance": [
    {"skill": "demo.teach.air", "ability": "demo.air", "gain": 2}
  ]
}
```
