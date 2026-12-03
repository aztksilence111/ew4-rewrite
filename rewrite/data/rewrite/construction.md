# 自定义建造

入口字段：`construction`；资源路径：`rewrite/construction.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/CUSTOM_CONSTRUCTION.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "enabled": true,
  "builderProfiles": ["ew4.unit.fra.guards.0"],
  "buildings": {
    "airfield": {
      "name": "Airport",
      "cost": {"money": 100, "industry": 40, "food": 0},
      "scenarios": ["conquest1"],
      "levels": [
        {"image": "stable_west_lv1.png"},
        {"image": "stable_west_lv2.png", "upgradeCost": {"money": 80, "industry": 30, "food": 0}}
      ],
      "recruitment": [
        {"id": "demo.heli", "profile": "ew4.unit.fra.light_infantry.0", "cost": {"money": 150, "industry": 60, "food": 0}, "minimumLevel": 1, "countries": ["fra"]},
        {"id": "demo.fighter", "profile": "ew4.unit.fra.militia.0", "cost": {"money": 100, "industry": 40, "food": 0}, "minimumLevel": 2, "countries": ["fra"]}
      ]
    }
  }
}
```
