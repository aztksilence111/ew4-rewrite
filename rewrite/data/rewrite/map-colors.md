# 阵营地图颜色

直接打开 APK 内的 `assets/rewrite/map-colors.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`mapColors`；JSON 中引用为 `rewrite/map-colors.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/MAP_COLORS.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "*": {
    "campPalette": ["#79AADD60", "#D67B7B60", "#DCB36A60", "#85B38A60"],
    "camps": {
      "ew4.camp.1": "#4080C080",
      "ew4.camp.2": "#C0505080",
      "civil.rebels": "#237A4D80"
    }
  },
  "conquest1": {
    "camps": {
      "ew4.camp.1": "#70904080"
    }
  }
}
```
