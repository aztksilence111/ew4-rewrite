# 暂停目标界面

入口字段：`pauseObjectivesPresentation`；资源路径：`rewrite/pause-objectives.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/PAUSE_OBJECTIVES.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "*": {
    "title":"战局目标",
    "width":350,
    "maxHeight":650,
    "fontSize":16,
    "rowGap":3,
    "background":"#e9e7e1",
    "headerBackground":"#414442",
    "textColor":"#393b39",
    "accentColor":"#58735e",
    "sections":["win","limits","ratings"],
    "stagesTitle":"阶段目标",
    "stageObjectives":[
      {"id":"bridge","text":"夺取桥头，接应援军",
       "detail":"将此说明替换为本剧本真实目标；在对应夺城事件中设置scenario/bridge.secured=1。",
       "completeWhen":{"type":"state","key":"scenario/bridge.secured","value":1}}
    ]
  }
}
```
