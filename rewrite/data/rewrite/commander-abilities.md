# 将领能力栏与高星显示

直接打开 APK 内的 `assets/rewrite/commander-abilities.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`commanderAbilities`；JSON 中引用为 `rewrite/commander-abilities.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/COMMANDER_ABILITIES.md)。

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
