# 暂停目标界面

直接打开 APK 内的 `assets/rewrite/pause-objectives.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`pauseObjectivesPresentation`；JSON 中引用为 `rewrite/pause-objectives.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/PAUSE_OBJECTIVES.md)。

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
