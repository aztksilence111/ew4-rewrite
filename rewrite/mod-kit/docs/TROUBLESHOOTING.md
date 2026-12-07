# APK 修改未生效与启动报错

先确认改的是刚刚签名安装的 APK，保存后完全退出游戏再启动。包内修改步骤见[教程](README.md)。

## 直接改 APK 时先查这里

| 现象 | 检查哪里 | 怎样处理 |
| --- | --- | --- |
| 修改后仍是原数值 | APK 内的文件位置 | 将领、兵种等 JSON 在 `assets/data/`；扩展配置在 `assets/rewrite/` |
| JSON 改过，但同时改过原 XML | `assets/original/` 中对应的 XML | 同一规则段以修改后的 XML 重建结果为准，保留一种修改来源 |
| 新规则在旧战局中不明显 | 旧局的开局快照 | 新开对应剧本检查；账户与战局继承见[存档说明](porting/SAVE_PROGRESS.md) |
| 出现 JSON 格式错误 | 报错给出的 JSON | 检查逗号、引号、括号和字段类型，修正后重新保存、签名、安装 |
| 找不到技能、图片或脚本 | `assets/rewrite/extension.json` 与引用路径 | 配置中写 `rewrite/...`、`client/...` 等资源引用，将实际文件放在 APK 的对应目录 |
| 直接修改 R 版后仍显示旧画面 | 新 APK 是否已安装、旧进程是否退出 | 安装签名后的新包，完全退出旧进程后重开 |

## 附录：导入已有 Mod 时排错

这份文档按"从导入到进游戏"的顺序列常见问题。先判断卡在哪一层，再改对应的文件；不要为了绕过报错去手改已安装的哈希目录或删存档。

## 报错时先做什么

1. 记录原 APK/ZIP 名称、Mod 标识、报错原文和出错步骤。
2. 保留源文件，在作者副本上修改后重新导入。
3. 需要求助时，用游戏内"设定 → 存档备份 → 导出存档"导出 ZIP。主菜单和对局暂停后都有这个入口，Android 与电脑版均固定支持。

导出的 ZIP 保留原始账户、各存档槽和备份，不要求存档能成功读取；不改写原档。`export-info.json` 记录版本、平台、前端源码标识、当前 Mod 信息和逐文件 SHA-256，排除安装内容和启动缓存。反馈时附上 ZIP、复现步骤、版本与截图，Mod 问题另附原 Mod 文件或来源。

## 按阶段查表

### 一、导入阶段：资源没被正确读入

| 现象/报错 | 先检查哪里 | 处理方法/源码 |
| --- | --- | --- |
| 未找到原版资源 | ZIP 根目录/统一 assets 前缀 | 去掉多余的作者文件夹；ImportSource 与 LegacyModImporter.Convert |
| 基础资源版本不匹配 | `mod.json.baseRevision` | 用当前工具重新导入原资源，不手工替换 hash |
| 源哈希不匹配 | original XML 与 `legacy/catalog.json.source_sha256` | 重新走原资源转换；LegacyRuntimeCatalog.VerifySources |
| 文件类型或哈希不符 | `mod.json.files` 列出的文件 | 修改后重新 pack；不要在哈希目录里直接刷新 |

### 二、转换与校验阶段：XML、图集、动作、地图

| 现象/报错 | 先检查哪里 | 处理方法/源码 |
| --- | --- | --- |
| XML 结构错误 | 报错文件、行/列及父子标签 | 非标准声明和相连属性已兼容；缺失结束标签等结构错误仍会拒绝 |
| Invalid unit profile | `def_army.xml` 的 strength 等字段 | 精确值 -999 已映射为开火后消耗的一次性武器；其他负值仍需确认语义，不能随便改成正数 |
| 缺少兵种显示配置 | `catalog.profiles` 与 `manifest.profiles` 的 ID | 提供 def_motion 和图集等配套；ConvertProfiles/ResourceValidation.Check |
| 图集裁剪超边界 | XML 的 x/y/w/h 与实际 PNG/PKM 尺寸 | 使用同一套 HD 图片和坐标；Raster.Crop |
| 动作缺失/节点引用越界/循环 | `manifest.profiles[id].motions` 及 animations 库 | 使用存在的 item 名，维护关键帧引用；CheckAnimation |
| 地图缺少索引/图集 | `def_map.xml.tile`、`mapN_hd.bin`、`map/mapN_*@2x.pvr` | 提供同分辨率的完整套件；ConvertMaps |

### 三、剧本与规则阶段：能导入，但开局或战斗出错

| 现象/报错 | 先检查哪里 | 处理方法/源码 |
| --- | --- | --- |
| 未实现技能 ID | `def_commander.xml` 的 skill1～4 | 原格式 0～39，空位 -1；新原生编号清为 -1 后通过 [API 1](porting/RULE_EXTENSIONS.md) 定义/绑定 JSON 与 Lua |
| extension.lua_missing / lua_function | `extension.json` 的 scripts、effect/VICT 的 script/function | VICT 专用脚本也须登记；检查大小写与全局函数名，重新打包 |
| extension.victory_reference | 条件的国家/单位/格子 ID | 从该剧本初始 API 或存档查 ID，格子用整图绝对编号；不是国家简称或裁切内编号 |
| extension.slot / instance | unitBindings 与 commanderBindings | 同单位合并后实例 ID 不可重复，建议用 `unit.`/`commander.` 前缀 |
| 城市名称不存在 | `def_areaname.xml` 及 BTL 地点 ID | 已保留据点并允许名称为空；同图同剧本同位置/ID/类型时才补原名，Mod 已有名称优先 |
| Missing legacy unit grade | `def_army.xml` 国家、兵种、grade 及 BTL | 全局卡对缺定义国家不可用；显式剧本单位仍需真实定义，不自动借用其他国家属性 |
| Unknown commander rank or title | `def_commander.xml` 的 rank/nobilityrank 及规则表 | 军衔生命、爵位治疗/商业/经验表必须配套；不能只截断等级 |
| 多个剧本无法启动 | 错误列出的 BTL ID 及各自字段 | 会汇总全清单的开局错误；没有绕过、静默删除或隐藏问题关卡 |

### 四、界面与表现阶段：数据对了，显示不对

| 现象/报错 | 先检查哪里 | 处理方法/源码 |
| --- | --- | --- |
| 菜单没有新征服 | `mod.json.scenarios` 与 `conquest-pages.json` | 两层都需登记；直接 pack 不会默认增加新场景 |
| 标题变了但属性没变 | UI 文字和 original XML 是否都修改 | 文字和实际规则不同层；检查新局而不是旧实例 |
| 头像/按钮还是旧图 | `manifest.atlases`、ui 裁剪图、HD 优先级 | 同时核对预裁剪图，不只改 images |
| 菜单字仍旧/字体不一 | `stringtable_cn.ini`、`def_areaname.xml`、TextRenderer.element | 文字内容可改；统一使用 rewrite 自带字体，不再沿用 Mod 位图字形/描边 |
| 战役/征服背景混乱 | `layout-568h.xml` 的 back 与 tx/ty/tw/th、menuTextures | 选择页与关卡预览可用不同纹理；ConvertMenuAssets、MenuArt.prepare 按引用及比例读取，重新导入可更新派生缓存 |
| 切回原版背景残留 | FrontendResources.Frontend/ReadContent 生成的 r-hash 地址 | 更新客户端并刷新；原版和每个包必须有不同资源 URL，不能让 CSS 固定地址复用旧的解码图 |
| 中文地名切不到英文 | `frontend/city-names.json` | 可反向匹配已知中文名；自定义名称需作者补充对应翻译，不能从字库图案推导英文 |
| 城市名全黑或描边被染色 | TextRenderer.element、填充/描边、客户端版本 | 当前使用内置 WOFF2，城市名白填充黑描边；检查现行文本绘制路径，见字体说明 |
| UI 图正确但点击区/返回错误 | Menus、app.js、index.html 与原布局对照 | 部分交互仍由客户端绑定；按移植指南适配，不因导入 layouts 自动恢复 |
| 音效没响 | `effects.sounds` 和时间轴 sound、sounds 文件、音量 | 检查通知、时间轴和音效文件的绑定；Effects.sound |

### 五、存档与启用阶段

| 现象/报错 | 先检查哪里 | 处理方法/源码 |
| --- | --- | --- |
| 更新后找不到旧进度 | `saves/mods/<id>/progress/` 与 Mod ID | 保持同一作品 ID；旧指纹目录可自动继承唯一兼容来源，多份来源在存档管理中选择 |
| 已启用但变成原版 | `active.json` 指向的包及启动报错 | 损坏包启动会回退；重新导入正确包 |

## 导入通过后仍需测试

校验验证的是格式、引用和后端剧本能否启动，不证明所有菜单、兵种、特效都可见，也不证明长期 AI 能完整结束战役。真实改版必须实测这条路径：

主菜单/将领 → 征服选国 → 战役章节 → 新局 → 移动/攻击/生产 → 回合 → 保存重载。

只测原包，或只看到"导入完成"，都不能算兼容通过。

原生 SO/DEX 新增的机制不会执行。如果资源与原生行为强耦合，需要明确指出缺失行为，不能默默把不支持的技能替换成另一个技能再称兼容。

## 报告文件

- 安装包内的 `import-report.json`：输入来源 hash、原生库 hash 和提示；`sources` 逐项记录 resource/source/sourceHash/resolvedHash/reason，可区分输入包、内置回退、XML 规范化及精确补名。
- `validation-report.json`：成功安装时各剧本的地图诊断。

两份报告分别用于定位资源来源和转换问题。反馈时附当前报错、原文件名称和复现步骤；需要还原战局时，再附游戏内导出的存档 ZIP。

## 判断改哪一层

先判断错误属于原格式解析、目录生成、资源验证还是前端加载，再改对应层，不要一律放宽 Validate 来掩盖损坏输入。具体代码文件名见[源码索引](SOURCE_INDEX.md)。
