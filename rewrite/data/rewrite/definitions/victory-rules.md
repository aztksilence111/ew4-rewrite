# 战役与征服胜负条件

入口字段：`victoryRules`；资源路径：`rewrite/definitions/victory-rules.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](../manual/docs/porting/RULE_EXTENSIONS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "campaign1_01": {
    "win": { "type": "round_reached", "round": 3 },
    "roundLimit": 8,
    "requirePlayerSurvival": true,
    "descriptionKey": "保持己方存续，坚守至第3回合。"
  }
}
```
