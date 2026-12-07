# 在大地图上保存完整格号：CELL v1

包内位置：`assets/original/剧本名.btl`。

编辑完成后把新 BTL 放回 APK 原位置，保存并签名安装。

当设施或部队的地图格号超过 32767 时，使用 `CELL` 扩展保存完整位置。R 版自 2026-10-27 起提供读取能力；制作和游玩都使用支持 CELL 的工具与客户端。

## 什么时候需要

BTL主体仍为版本2，设施16字节、部队32字节记录保持。主体中的格号仍按有符号16位解析；大格号不强制转换成无符号数，也不截断。新图在`EW4XBTL`容器中附加必需的`CELL`块，版本1、flags=1；旧引擎遇到未知必需块会拒绝加载。

## 扩展中填写什么

CELL v1 的载荷是 JSON 对象：

| 字段 | 约束 |
| --- | --- |
| `schema` | 1 |
| `baseSha256` | 原BTL主体SHA256，不含扩展容器 |
| `mapWidth/mapHeight` | 完整底图网格尺寸，加载时与实际BIN核对 |
| `sites` | 按主体设施记录顺序，为每条记录提供一个完整底图格号 |
| `armies` | 按主体部队记录顺序，为每条记录提供一个完整底图格号 |

两数组必须完整，长度与主体记录数一致；元素为`0..mapWidth*mapHeight-1`的整数。生成器对可表示的格号保留主体值，对超过32767的格号写主体占位`-1`，实际位置由CELL提供。桥渡两端的独立设施记录也必须列入`sites`。

## 制作与读取顺序

1. 按完整底图格号准备设施和部队位置，两个数组都保留主体记录顺序。
2. 用 `WithCellIndices()` 校验并写入扩展，再用 `ToBytes()` 保存完整 BTL。
3. 通过 `LegacyBattle.Read` 核对版本、主体摘要、数组长度和格号范围。
4. 用实际配套地图开局，`LegacyScenarioMap.Import` 会核对底图尺寸。

读取后的 `LegacySite.Cell` 与 `LegacyArmy.Cell` 使用 32 位整数。没有 CELL 的 BTL 继续按原来的有符号 16 位格号读取。

## 再次编辑和发布

完整位置保存在 CELL 中，保存 BTL 时保留该块。修改主体后，用对应工具更新完整索引和主体摘要，放回 APK 原位置，再签名安装并检查开局位置。编辑时使用能保留 CELL 的工具。

源码实例：`tools/integrate_japan_hre_runtime.py`、`tools/MapReviewRuntime/`。扩展容器的二进制结构见[JURI 协议](BTL_JURISDICTIONS.md#二进制协议)。
