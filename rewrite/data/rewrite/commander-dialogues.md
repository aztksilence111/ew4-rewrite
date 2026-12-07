# 将领喊话

直接打开 APK 内的 `assets/rewrite/commander-dialogues.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`commanderDialogues`；JSON 中引用为 `rewrite/commander-dialogues.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/RULE_EXTENSIONS.md)。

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
