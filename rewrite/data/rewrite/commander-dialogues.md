# 将领喊话

入口字段：`commanderDialogues`；资源路径：`rewrite/commander-dialogues.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/RULE_EXTENSIONS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "commanders": {
    "ew4.commander.1": {
      "kill": [
        "士兵们，继续前进！",
        "胜利属于我们的军队！"
      ],
      "occupy": [],
      "retreat": []
    },
    "ew4.commander.20104": {
      "kill": [
        "士兵们，继续前进！",
        "胜利属于我们的军队！"
      ],
      "killRules": [
        {
          "id": "defeat-ushakov",
          "when": {
            "victimCommanders": ["ew4.commander.9501"],
            "scenarios": ["conquest1"],
            "minRound": 1,
            "maxRound": 10000
          },
          "chance": 100,
          "selection": "first",
          "lines": ["乌沙科夫的部队已被击溃，继续前进！"]
        },
        {
          "id": "defeat-dobeln",
          "when": {
            "victimCommanders": ["ew4.commander.6401"]
          },
          "chance": 50,
          "selection": "random",
          "lines": ["德贝伦的部队已被击溃！", "战线已经突破，继续进攻！"]
        }
      ]
    }
  }
}
```
