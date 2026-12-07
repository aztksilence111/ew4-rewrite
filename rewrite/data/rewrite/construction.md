# 自定义建造

直接打开 APK 内的 `assets/rewrite/construction.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`construction`；JSON 中引用为 `rewrite/construction.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/CUSTOM_CONSTRUCTION.md)。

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
