# 全部接口直接内置

包含本次更新的宿主在 Android `assets/rewrite/`、Windows `data/rewrite/` 与作者工程 `project/rewrite/` 中提供完整接口树。总索引为 `rewrite/README.md`；每个 JSON 旁边都有同名 `.md`，包含正确根结构、可填写格式以及通向本地完整字段文档的链接。全部示例仅作为 Markdown 中的参考，不自动启用。

`extension.json` 预注册当前32个扩展入口，并设置 `emptyTemplates:true`。技能、特性、状态、绑定等数组文件初始为 `[]`；对象文件初始为 `{}`。两者表示继承原规则，不加载相应功能，不额外启用默认配置，也不替换原版界面。不能使用零字节文件、null 或不存在的文件。开始填写带schema的对象时须补齐schema和必要字段，具体以同名说明为准。

数值类配置例外：`SkillSettings.json`直接列出29种技能名称及36项原参数，`EquipmentSettings.json`按54款物品列出中文名、价格、具名属性、旧ID归属及JSON/Lua技能引用，保留228个实际ID。完整原值表也表示继承原规则；只有改动的条目覆盖导入Mod。`legacySkillParameters`和`itemBindings`旧入口继续支持。字段见[完整属性配置](NUMERIC_SETTINGS.md)。

空模板归一化保留有效入口原来的字节布局，新增空注册不改变原有效扩展指纹；Mod 逻辑指纹排除空模板和 Markdown。填写实际数据后正常计入规则版本，文档修改不改变规则版本。完整封包仍记录文件的哈希，Markdown 会随导出与重导入保留。

原有 Mod 不设置 `emptyTemplates:true` 时继续按旧规则校验，不会因新模板而把原来有错的对象当有效配置。新增开关要求新版宿主，现有旧客户端不识别它。已有工程合并前先保留自己的入口、绑定和非空配置；不能把整套空模板覆盖进现用 Mod。

固定路径接口另提供 `army-capacity.json`、`diplomacy.json`、`commander-skins.json`、`ui-presentation.json` 及说明，不向 extension.json 添加虚构的同名字段。已有地理、容量、外交和颜色设置保持原内容；皮肤空对象表示没有皮肤覆盖，通用界面 `schema:1` 表示不覆盖控件。

其他功能继续编辑原有 `legacy/` 基础表、`client/` 图集与兵模／国家／音效／音乐、`original/` 剧本与地图。Lua `scripts` 初始为空数组，需要脚本时按说明引用；技能、事件中的脚本也会加载。技能效果、nativeEffects、战术、指令、事件条件／结果等属于这些文件内的字段，不各自另造未实现的入口。

维护时运行 `python tools/sync_interface_templates.py` 更新空入口及本地说明，非空运行配置不会覆盖；`--check` 只核查。新增接口须同步生成器目录，并通过反射覆盖检查、空开局对照与真实 ModStore 导入／导出／重导入验证。Web 和 Android 项目已有资源通配项，会把整套文件打入下一次本地构建；作者打包器从匹配运行目录复制同一份接口树。

维护原数值先编辑上述两份JSON，再运行 `python tools/sync_numeric_defaults.py` 生成缺省表、样例与对照，随后运行接口同步器。两个生成器的 `--check` 均须通过；作者工程中的一般修改不运行此维护步骤。
