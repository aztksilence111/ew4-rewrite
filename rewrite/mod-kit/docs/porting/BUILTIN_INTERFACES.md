# 从内置接口开始制作 Mod

包内位置：`assets/rewrite/README.md`、`assets/rewrite/extension.json`。

在 APK 中修改这些文件，保存后签名安装。配置内部的资源引用按示例填写。

R 版已经把配置入口和说明放进包内。打开 `rewrite/README.md`，按要改的功能找到 JSON；旁边的同名 `.md` 介绍填写格式，并链接到完整手册和示例。

## 先找到文件

| 使用位置 | 配置目录 |
| --- | --- |
| Android APK | `assets/rewrite/` |
| Windows 运行目录 | `data/rewrite/` |
| 作者工程 | `project/rewrite/` |

配置中的资源引用统一写成 `rewrite/...`。先阅读说明中的示例，再把需要的内容填入对应 JSON。

## 空模板怎样填写

`extension.json` 预注册了 32 个扩展入口，并设置 `emptyTemplates:true`。数组文件的初值为 `[]`，对象文件为 `{}`，均表示沿用原规则。需要启用某项功能时，按同名说明填写完整结构；带 `schema` 的对象同时填写 `schema` 和必要字段。保留空模板时也要保留文件和正确的数组／对象类型。

直接在包内现有配置上增加所需字段，保留原有入口、绑定和非空内容。

## 直接修改原数值

数值类配置例外：`SkillSettings.json`直接列出29种技能名称及36项原参数，`EquipmentSettings.json`按54款物品列出中文名、价格、具名属性、旧ID归属及JSON/Lua技能引用，保留228个实际ID。完整原值表也表示继承原规则；只有改动的条目覆盖导入Mod。`legacySkillParameters`和`itemBindings`旧入口继续支持。字段见[完整属性配置](NUMERIC_SETTINGS.md)。

## 修改后怎样生效

填写规则后保存 APK，签名安装并重新启动。逻辑指纹记录有效规则；空模板和 Markdown 作为模板与说明保留。新增 JSON 或图片时，放到配置引用对应的包内位置。

`emptyTemplates:true` 控制空模板的处理。未启用时，配置按通常的完整结构校验。使用旧客户端制作的工程，先升级到支持此字段的 R 版客户端和工具。

## 固定路径与基础资源

固定路径接口另提供 `army-capacity.json`、`diplomacy.json`、`commander-skins.json`、`ui-presentation.json` 及说明，不向 extension.json 添加虚构的同名字段。已有地理、容量、外交和颜色设置保持原内容；皮肤空对象表示没有皮肤覆盖，通用界面 `schema:1` 表示不覆盖控件。

其他功能继续编辑原有 `legacy/` 基础表、`client/` 图集与兵模／国家／音效／音乐、`original/` 剧本与地图。Lua `scripts` 初始为空数组，需要脚本时按说明引用；技能、事件中的脚本也会加载。技能效果、nativeEffects、战术、指令、事件条件／结果等属于这些文件内的字段，不各自另造未实现的入口。

## R 版源码维护

维护者运行 `python tools/sync_interface_templates.py`，从制作源更新内置说明和入口，已有非空运行配置会保留。`--check` 用于核对生成物是否同步。Web 与 Android 的构建会带入同一份接口树，作者包从对应运行目录复制。

维护原版缺省数值时，先编辑两份数值 JSON，再运行 `python tools/sync_numeric_defaults.py` 更新缺省表、样例与对照，随后运行接口同步器；两个生成器的 `--check` 都应通过。普通 Mod 作者按前文编辑自己的配置并封包即可。
