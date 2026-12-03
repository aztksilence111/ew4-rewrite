# commander-dialogues.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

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
