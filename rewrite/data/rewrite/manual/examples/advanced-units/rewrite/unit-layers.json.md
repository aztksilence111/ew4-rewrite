# unit-layers.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
{
  "enabled": true,
  "surfaceCapacity": 1,
  "airCapacity": 1,
  "profiles": {
    "ew4.unit.fra.light_infantry.0": {
      "layer": "air",
      "occupies": ["air", "surface"],
      "attackLayers": ["air", "surface"]
    },
    "ew4.unit.fra.militia.0": {
      "layer": "air",
      "attackLayers": ["air"]
    }
  }
}
```
