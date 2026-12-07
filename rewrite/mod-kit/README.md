# R 版 APK 包内修改说明

用 APK 编辑器打开 R 版 APK，直接改里面的文件，保存后重新签名并安装。完整操作见[包内修改教程](docs/README.md)，教程以“拿破仑炮兵能力改为六星”为例。

## 先找到文件

| APK 内位置 | 修改内容 | 原版对应 |
| --- | --- | --- |
| `assets/data/commanders.json` | 将领能力和初始技能 | `def_commander.xml` |
| `assets/data/units.json`、`unit-variants.json` | 兵种属性和各国配置 | `def_army.xml` |
| `assets/data/items.json` | 原装备属性和价格 | `def_item.xml` |
| `assets/data/recruitment.json` | 招募、建造和运输卡 | `def_card.xml` |
| `assets/data/buildings.json` | 建筑等级、收入和防御 | `def_construction.xml` |
| `assets/rewrite/` | 新技能、剧情、外交等扩展配置 | 按对应功能说明填写 |
| `assets/www/content/` | 兵模、贴图、动画、声音和显示配置 | 原动作与美术资源 |
| `assets/original/` | 原 XML、BTL 剧本和地图 | 原格式资源 |

完整的文件和字段对应关系见[XML 与 JSON 对照](docs/CONFIG_REFERENCE.md#原版文件与-r-版文件对应表)。

## 改好后怎样生效

1. 在包内保存改动，保留同一 JSON 中的其他记录。
2. 保存新 APK，完成签名并安装。
3. 完全退出旧进程后重新进入游戏；剧本、部署和技能等用新开局检查。
4. 进入详情、招募或战斗预览，查看实际结果。

习惯改 XML 时，在 R 版 APK 的 `assets/original/` 中修改对应文件。启动时会重建该部分规则；同一部分同时改了 XML 和 JSON 时，以修改后的 XML 为准。具体重建范围见[教程](docs/README.md#习惯改-xml-时怎么做)。

重新安装前的进度备份与恢复见[存档说明](docs/porting/SAVE_PROGRESS.md)。签名安装后出现问题时，按[包内修改排错](docs/TROUBLESHOOTING.md)检查。

## 按需要查说明

- [调整装备属性、技能倍率和概率](docs/porting/NUMERIC_SETTINGS.md)。
- [新增技能的三步写法](docs/porting/SKILL_PRESETS.md)与[技能总册](docs/porting/PRESET_SKILL_CATALOG.md)。
- [新增独立兵种](docs/porting/INDEPENDENT_UNITS.md)。
- [剧情事件](docs/porting/SCENARIO_EVENTS.md)、[部队增援](docs/porting/SCENARIO_ARMIES.md)和[势力响应](docs/porting/SCENARIO_FACTIONS.md)。
- [修改界面](docs/porting/UI_PRESENTATION.md)、[头像皮肤](docs/porting/COMMANDER_SKINS.md)和[兵模](docs/porting/UNIT_VISUALS.md)。

目录内的示例可用来复制格式，文件放入 APK 对应目录，配置中的资源引用按示例填写。

## 附录：电脑工具

`Ew4.ModTool.exe` 和配套 `data/` 用于电脑端资源转换、校验以及导入已有作品，说明见[导入附录](docs/porting/README.md)。包内修改的主流程按前面的保存、签名和安装步骤完成。
