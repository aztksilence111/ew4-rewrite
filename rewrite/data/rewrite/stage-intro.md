# 战役说明界面

入口字段：`stageIntroPresentation`；资源路径：`rewrite/stage-intro.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/METAGAME_AND_BRIEFING.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "campaign1_01": {
    "content": [
      { "type": "text", "text": "增援指挥官" },
      { "type": "commander", "commander": "Napoleon", "text": "拿破仑少校将协助作战。" },
      { "type": "image", "image": "rewrite/images/briefing.png", "text": "战役地图参考", "width": 240 }
    ]
  }
}
```
