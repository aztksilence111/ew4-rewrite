# 剧本事件（含势力、部队、对话、外交与控制切换）

入口字段：`scenarioEvents`；资源路径：`rewrite/events.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/SCENARIO_EVENTS.md)。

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
