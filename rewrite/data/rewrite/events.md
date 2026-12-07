# 剧本事件（含势力、部队、对话、外交与控制切换）

直接打开 APK 内的 `assets/rewrite/events.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`scenarioEvents`；JSON 中引用为 `rewrite/events.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/SCENARIO_EVENTS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "conquest1": [
    {
      "id": "global-country.example",
      "effects": [
        {
          "type": "faction_create",
          "faction": "republic.instance.1",
          "country": "mod.republic.1792",
          "templateFaction": "@player",
          "camp": "republic.camp"
        }
      ]
    }
  ]
}
```
