# commander-skins.json（示例，仅供复制）

下面内容未启用，复制后须修改 ID、引用和数值。

```json
{
  "schema": 1,
  "skins": [{
    "id": "demo.expedition",
    "commander": "ew4.commander.1",
    "name": "远征服",
    "image": "rewrite/skins/expedition.png",
    "marker": "rewrite/skins/expedition-marker.png",
    "unlock": ["demo.first-commander"],
    "unlockDescription": "获得任意一位将领后解锁",
    "automatic": true,
    "priority": 10,
    "panel": {
      "displayName": "远征统帅",
      "abilities": { "artillery": 8 },
      "skillOverrides": { "0": { "id": "ew4.skill.0" } }
    }
  }, {
    "id": "demo.training",
    "commander": "ew4.commander.1",
    "name": "训练演示",
    "image": "rewrite/skins/expedition.png",
    "panel": {
      "replaceAbilities": true,
      "abilities": { "training": 6 },
      "skills": [{ "id": "ew4.skill.1" }]
    }
  }, {
    "id": "demo.portrait",
    "commander": "ew4.commander.1",
    "name": "仅换头像演示",
    "image": "rewrite/skins/expedition.png"
  }]
}
```
