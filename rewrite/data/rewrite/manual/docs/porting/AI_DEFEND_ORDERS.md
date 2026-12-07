# 为 AI 部队指定防守区域

包内位置：`assets/rewrite/ai-orders.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

想让 AI 围绕某个据点作战，可以用 `aiOrders` 给指定部队设置防守中心和半径。它约束敌我非玩家单位的行动；玩家托管界面使用另一项配置 [aiControl](AI_CONTROL.md)。本接口使用 API 3，R 0.2.42 起支持。

## 配置步骤

在`rewrite/extension.json`加入`"aiOrders":"rewrite/ai-orders.json"`，文件结构如下：

```json
{
  "schema": 1,
  "scenarios": {
    "campaign7_02": {
      "campaign7_02.unit.31": {"center": 306, "radius": 3},
      "rc02.enemy.naval.yingrui": {"center": 306, "radius": 3}
    }
  }
}
```

先在 `extension.json` 设置 `apiVersion:3`，再填写上面的注册项和配置。字段含义如下：

| 字段 | 填法 |
| --- | --- |
| `scenarios` 的键 | 剧本 ID，如 `campaign7_02` |
| 剧本下的键 | 稳定部队实例 ID，也可以提前填写事件增援的 ID；命令在该部队入场后生效 |
| `center` | 从 0 开始的完整地图格号，必须位于当前剧本地图内 |
| `radius` | 0～6 格的六角距离，范围包含中心格 |

## 部队会怎样行动

部队在区域内正常射击、移动后射击，战术移动的终点保持在区域内。区域外的部队会按地形、占位和实际移动成本寻找返回路径，必要时分几个回合返回；暂时没有路径时等待后续回合。海军的返回终点必须是可通行水格，防守中心可以设在陆上据点。

这项命令使用部队现有的移动和运输能力，作战目标集中在指定区域。

## 更新与存档

命令属于剧本配置，读档后会重新应用，部队位置和已完成行动照常保存。修改命令后保存回 APK 后签名安装；同一 Mod 的进度仍在固定目录中，战局能否继续由兼容检查决定，操作见[进度继承](SAVE_PROGRESS.md)。

源码入口：`ExtensionLoader`、`ClientContent.Start`、`WorldAi.TacticalMoveCandidates`、`WorldAi.StrategicCandidates`。
