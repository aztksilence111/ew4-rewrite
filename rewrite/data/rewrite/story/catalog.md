# 剧情场景与事件树

直接打开 APK 内的 `assets/rewrite/story/catalog.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`storyPresentation`；JSON 中引用为 `rewrite/story/catalog.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/STORY_PRESENTATION.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "sceneFiles": ["rewrite/story/opening.json", "rewrite/story/council.json", "rewrite/story/ending.json"],
  "backgrounds": {"campaign": "client/ui/campaign_background.png"},
  "characters": {
    "napoleon": {
      "name": "拿破仑",
      "poses": {"portrait": {"width": 156, "height": 156, "image": "client/ui/commanders1_hd/Napoleon.png"}}
    },
    "wellesley": {
      "name": "威灵顿",
      "poses": {"portrait": {"width": 156, "height": 156, "layers": {
        "body": {"default": "original", "parts": {"original": "client/ui/commanders2_hd/Wellesley.png"}}
      }, "expressions": {"neutral": {"body": "original"}}}}
    }
  },
  "bindings": {
    "conquest1": {
      "openingStory": {"key": "opening", "scene": "sample.opening"},
      "endingStories": [
        {"key": "ending.victory", "scene": "sample.ending", "outcome": "victory"},
        {"key": "ending.special", "scene": "sample.ending", "outcome": "defeat", "ending": "failure.commander_lost"},
        {"key": "ending.defeat", "scene": "sample.ending", "outcome": "defeat"}
      ]
    }
  },
  "theme": {"panel": "#0b1013", "text": "#f2f1e9", "accent": "#dac690", "opacity": 0.88, "dialoguePercent": 26, "fontSize": 24}
}
```
