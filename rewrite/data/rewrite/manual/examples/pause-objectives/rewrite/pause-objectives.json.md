# pause-objectives.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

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
