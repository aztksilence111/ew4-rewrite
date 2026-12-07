# 装备与消耗品技能绑定

直接打开 APK 内的 `assets/rewrite/definitions/item-bindings.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`itemBindings`；JSON 中引用为 `rewrite/definitions/item-bindings.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `[]`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](../manual/docs/porting/ITEM_EFFECTS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
[
  {
    "target": "ew4.item.8",
    "replaceLegacyEffect": true,
    "skills": [
      {"id": "example.item.ward", "instanceId": "ward", "level": 1},
      {"id": "example.item.repair", "instanceId": "repair", "level": 1}
    ]
  },
  {
    "target": "ew4.item.9",
    "value": 17,
    "skills": [{"id": "example.item.ward", "instanceId": "ward", "level": 2}]
  },
  {
    "target": "ew4.item.13",
    "replaceLegacyEffect": true,
    "useSkill": {"id": "example.item.medicine", "instanceId": "use", "level": 2}
  }
]
```
