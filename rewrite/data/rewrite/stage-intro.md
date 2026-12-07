# 战役说明界面

直接打开 APK 内的 `assets/rewrite/stage-intro.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`stageIntroPresentation`；JSON 中引用为 `rewrite/stage-intro.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/METAGAME_AND_BRIEFING.md)。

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
