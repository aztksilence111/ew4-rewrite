# 山地、海洋与地图地理

直接打开 APK 内的 `assets/rewrite/geography.json` 修改。保存 APK 后重新签名安装，重启游戏读取。

入口字段：`geography`；JSON 中引用为 `rewrite/geography.json`。已在 `assets/rewrite/extension.json` 注册。

空配置写 `{}`，表示沿用默认规则。修改时保留其他记录和已有配置。

全部字段与示例见[接口说明](manual/docs/porting/GEOGRAPHY.md)。

以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：

```json
{
  "schema": 1,
  "maps": [
    {
      "map": "europe",
      "width": 79,
      "height": 68,
      "baseTerrainSha256": "cbab47e29b6eeda038a9c529e68298550ed7a7d652b61482eed63181e97c8efa",
      "terrainOverrides": [
        {
          "column": 14,
          "row": 3,
          "type": "impassable_mountain"
        },
        {
          "column": 2,
          "row": 3,
          "type": "impassable_sea"
        }
      ]
    },
    {
      "map": "eastasia",
      "width": 158,
      "height": 136,
      "baseTerrainSha256": "dcd1d5dc6777742b1cb0d677178097ea29e81b0f7db09bfe80cdf2c9bc0b3ed1",
      "terrainOverrides": [
        {
          "column": 0,
          "row": 0,
          "type": "impassable_mountain"
        },
        {
          "column": 122,
          "row": 0,
          "type": "impassable_sea"
        }
      ]
    }
  ],
  "visuals": null
}
```
