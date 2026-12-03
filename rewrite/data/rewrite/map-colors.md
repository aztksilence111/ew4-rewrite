# 阵营地图颜色

入口字段：`mapColors`；资源路径：`rewrite/map-colors.json`。已在 `extension.json` 注册。

空文件应写 `{}`，含义是继承默认规则。原文件已有配置时保留原内容。

全部字段、可选值、限制及触发条件见[接口说明](manual/docs/porting/MAP_COLORS.md)。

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
