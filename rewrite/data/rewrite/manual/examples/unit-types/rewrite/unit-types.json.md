# unit-types.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
{
  "schema":1,
  "types":{"demo.motorized":{"nameKey":"摩托化","ability":"demo.motorized","damageCategory":"cavalry"}},
  "profiles":{
    "ew4.unit.fra.light_infantry.0":{
      "primaryTypes":["infantry","cavalry"],
      "secondaryTypes":["demo.motorized"],
      "stars":{"mode":"primary"},
      "primaryStars":{"mode":"max"},
      "counters":{"mode":"max"},
      "counterScope":"matched",
      "categoryEffects":"stack"
    }
  }
}
```
