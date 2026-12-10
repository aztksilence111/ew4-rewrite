# 地图选择征服势力

在 `assets/www/content/manifest.json` 的 `strategic` 中，把目标征服条目的 `selection` 设为 `"map"`，即可使用 BTL 地图选择势力。Windows对应文件是运行资源中的 `client/manifest.json`。Mod制作源使用同一路径；打包工具会转换APK资源位置。

```json
{
  "strategic": {
    "conquest16": { "name": "legion1916", "age": "1916", "selection": "map" }
  }
}
```

选择器复用实际战场绘制、BTL归属、地形／地图贴图和国家旗帜图集。地图可拖动、滚轮／双指缩放；点击有资格的势力地块或中心旗帜打开确认窗。确认仍调用原 `start(scenario,country)`。预览不建立正式战局、触发事件、使用战斗随机数或写账户／战局存档。

各参战势力使用唯一国家ID。默认仍沿用原选国规则：阵营4不开放；同阵营的多个势力各自独立。旗帜中心位于该势力最大连续陆地中的真实地块，飞地点击仍按所在格的实际归属判定。

需要只开放地图内部分国家时，添加可选的 `rewrite/conquest-selection.json`；APK对应 `assets/rewrite/conquest-selection.json`。它只筛选玩家可选身份，不改变国家阵营、AI或外交。

```json
{
  "schema": 1,
  "scenarios": {
    "conquest16": ["l16by", "l16mn", "l16hl", "l16tv"]
  }
}
```

名单必须非空、无重复，且只包含该BTL实际存在的非中立国家的规范ID。名单同时用于选国列表、地图预览、同机多人、后端开局与Mod启动校验。没有该文件／没有列出的剧本继续原有规则。把一个国家改入同盟阵营，不会自动把它加入显式名单。

本接口不提供历史疆界和将领配置。势力归属、驻军、资源、自带将领均须在BTL／Mod中完成；界面不会补齐这些内容。历史图校准精度与实际游戏规模由对应Mod验收。
