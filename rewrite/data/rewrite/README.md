# 内置 Mod 接口

所有入口文件与说明直接随 Android APK、Windows 运行目录和作者工程提供。
APK 路径为 `assets/rewrite/`，Windows 为 `data/rewrite/`，作者工程为 `project/rewrite/`。引用一律使用 `rewrite/...`。

`extension.json` 已注册全部扩展入口。保留 `emptyTemplates:true` 时，空对象 `{}` 和空数组 `[]` 表示继承原规则；零字节文件、null、缺失文件、错误类型及未知字段仍会报错。填写时以同名 .md 的格式为准，带 schema 的对象须补 schema。已有非空配置保留，不能把地理、外交等现用设置清空来套模板。

| 接口 | 配置 | 说明 |
| --- | --- | --- |
| 自定义技能（含原版效果组合、战术与指令） | [definitions/skills.json](definitions/skills.json) | [.md](definitions/skills.md) |
| 兵种特性 | [definitions/traits.json](definitions/traits.json) | [.md](definitions/traits.md) |
| 持续状态 | [definitions/statuses.json](definitions/statuses.json) | [.md](definitions/statuses.md) |
| 兵种技能与特性绑定 | [definitions/unit-bindings.json](definitions/unit-bindings.json) | [.md](definitions/unit-bindings.md) |
| 将领技能绑定 | [definitions/commander-bindings.json](definitions/commander-bindings.json) | [.md](definitions/commander-bindings.md) |
| 装备与消耗品技能绑定 | [definitions/item-bindings.json](definitions/item-bindings.json) | [.md](definitions/item-bindings.md) |
| 装备完整属性与Lua技能引用 | [EquipmentSettings.json](EquipmentSettings.json) | [.md](EquipmentSettings.md) |
| 将领技能名称与原数值 | [SkillSettings.json](SkillSettings.json) | [.md](SkillSettings.md) |
| 原版技能统一数值 | [definitions/legacy-skill-parameters.json](definitions/legacy-skill-parameters.json) | [.md](definitions/legacy-skill-parameters.md) |
| 战役与征服胜负条件 | [definitions/victory-rules.json](definitions/victory-rules.json) | [.md](definitions/victory-rules.md) |
| 技能界面排列 | [presentation/skill-layout.json](presentation/skill-layout.json) | [.md](presentation/skill-layout.md) |
| 剧本事件（含势力、部队、对话、外交与控制切换） | [events.json](events.json) | [.md](events.md) |
| 结算界面 | [victory-screen.json](victory-screen.json) | [.md](victory-screen.md) |
| 将领喊话 | [commander-dialogues.json](commander-dialogues.json) | [.md](commander-dialogues.md) |
| 上将派遣名额 | [deployment-limits.json](deployment-limits.json) | [.md](deployment-limits.md) |
| 账户、商品、任务、成就与奖励 | [metagame.json](metagame.json) | [.md](metagame.md) |
| 战役说明界面 | [stage-intro.json](stage-intro.json) | [.md](stage-intro.md) |
| 编制显示数量 | [formation-counts.json](formation-counts.json) | [.md](formation-counts.md) |
| 战役显示与隐藏 | [campaign-visibility.json](campaign-visibility.json) | [.md](campaign-visibility.md) |
| 山地、海洋与地图地理 | [geography.json](geography.json) | [.md](geography.md) |
| 暂停目标界面 | [pause-objectives.json](pause-objectives.json) | [.md](pause-objectives.md) |
| 阵营地图颜色 | [map-colors.json](map-colors.json) | [.md](map-colors.md) |
| AI设定界面 | [ai-control.json](ai-control.json) | [.md](ai-control.md) |
| 剧情场景与事件树 | [story/catalog.json](story/catalog.json) | [.md](story/catalog.md) |
| 指挥部布局与按钮 | [headquarters.json](headquarters.json) | [.md](headquarters.md) |
| 空地分层 | [unit-layers.json](unit-layers.json) | [.md](unit-layers.md) |
| 自定义建造 | [construction.json](construction.json) | [.md](construction.md) |
| 剧本建筑经济 | [economy.json](economy.json) | [.md](economy.md) |
| 将领能力栏与高星显示 | [commander-abilities.json](commander-abilities.json) | [.md](commander-abilities.md) |
| 独立兵种招募 | [unit-recruitment.json](unit-recruitment.json) | [.md](unit-recruitment.md) |
| 部队协防命令 | [ai-orders.json](ai-orders.json) | [.md](ai-orders.md) |
| 多主副兵种属性 | [unit-types.json](unit-types.json) | [.md](unit-types.md) |
| 部队容量（固定路径） | [army-capacity.json](army-capacity.json) | [.md](army-capacity.md) |
| 外交与索取（固定路径） | [diplomacy.json](diplomacy.json) | [.md](diplomacy.md) |
| 将领皮肤与面板（固定路径） | [commander-skins.json](commander-skins.json) | [.md](commander-skins.md) |
| 通用界面样式（固定路径） | [ui-presentation.json](ui-presentation.json) | [.md](ui-presentation.md) |

其他已支持的资源接口直接在既有文件中编辑，不往 extension.json 注册：

| 资源 | 说明 |
| --- | --- |
| legacy/*.json：将领、兵种、装备、建筑、招募与成长 | [基础表](manual/docs/porting/SPLIT_CATALOG.md) |
| client/manifest.json：侧栏、地图文字、布局、图集 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |
| client/unit-visuals.json：国家兵模与动画 | [兵模](manual/docs/porting/UNIT_VISUALS.md) |
| client/countries.json：国家与资源 | [国家](manual/docs/porting/GLOBAL_COUNTRIES.md) |
| client/effects.json、音乐、音效与贴图 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |
| original/*.btl：地图、部署、辖区及嵌入胜负 | [辖区](manual/docs/porting/BTL_JURISDICTIONS.md) · [战役](manual/docs/porting/SCENARIO_ARMIES.md) |
| scripts/*.lua：扩展脚本 | [脚本说明](scripts/README.md) |

Markdown 仅作说明，随 Mod 导出保留，但不执行且不计入规则指纹。修改生效数据仍需重新封包导入；不是实时热加载。现有正式旧客户端不识别 emptyTemplates，须使用包含本接口的新宿主。
