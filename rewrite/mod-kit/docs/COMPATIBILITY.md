# 真实改版兼容状态

这里保存六个 APK 在 2026-10-19 的兼容测试记录，可用来查找当时的通过范围和具体问题。当前版本的接口用法见[手册导航](README.md)。

## 怎么读这张表

- 测试项目包括逐剧本开局、代表行动、保存和重载；表内列出各包完成的项目。
- “阻塞”一栏记录测试中遇到的读取或规则问题。
- 下表保留当时结果，后续版本如需确认某个包的状态，按相同步骤复测。

## 结果一览

| APK | 当前结果及定位 |
| --- | --- |
| 欧陆战争4_1.6.6 | 95 剧本开局验证通过，三个模式代表场景行动与保存重载通过；未完整通关 |
| 大鏖战 老友版 | 108 份剧本资源、其中 102 个单人剧本开局视图通过；18 个 strength=-999 配置已映射为开火后消耗的飞弹，并逐一验证伤害、移除与保存重载 |
| 大前线 | `def_commander.xml` 第 984 行结构不闭合；另有 40～50 号原生技能尚未实现 |
| 皇凯字库补全版 | 97 个单人剧本开局视图通过；士气 3、非标准 BTL 编队索引已按原读取语义修复 |
| 君临天下 mod 整合版 | nobilityrank=10/12 超出现有爵位表，不能靠截断值处理 |
| 一战 MOD64 位适配 | 原 27 处开局错误已修；势力/城市名/重复及场景外设施/生命/粮食与初始负资源按原读取方式处理，代表行动和存档重载通过 |

## 已修复的读取问题

- XML 词法兼容、FNT 残尾、重复图集/动作键、空 UI 区域。
- 损坏 HD 动画只能回退到同一输入包内的完整 SD 动画与 SD 图集，并记录提示。
- 合法 XML 保持原字节，以维护源 hash；DTD/结构错误、越界引用和未实现玩法不会被默默忽略。

## 还没做的事

- 皇凯、一战与目录内原版使用同一份 ARM64 游戏 SO，这些缺口主要在 rewrite 的读取规则。
- 大鏖战的飞弹含义由用户确认后实现；其他 SO 新增的规则仍需逐项确认。导入包里的原生代码不会被执行。
- 当前实现会汇总所有剧本的开局错误，失败不会安装或覆盖正在使用的包。

## 菜单背景与统一文字

转换器版本 3 按 `layout-568h.xml` 的 `form_selcampaign.back`、`form_selconquest.back` 以及 tx/ty/tw/th 选择并裁剪背景，不再假设两者都是 `tex_campaign_back`。同名高清资源优先，坐标乘分辨率比例；缺少所引用的背景会阻止安装。大鏖战的选择页 `tex_campaign_back1` 与关卡预览用的 `tex_campaign_back` 各自保留。主菜单的 `bg1/bg2` 按原裁剪、旋转和缩放拼接。

`client/manifest.json.menuTextures` 保存原纹理名到实际 PNG 及 ratio 的映射；修改布局或纹理后重新导入。版本 2 内容包可以直接由新前端按布局读取其原始 PNG；版本 3 重新导入会同时修复派生缓存。

文字内容仍来自 `stringtable_cn.ini`、`def_areaname.xml`、将领 XML 等；不再使用导入 FNT/PNG 的字形、颜色、描边或行高。rewrite 使用内置 Noto Serif SC、Jigmo 和 Unifont 六份 WOFF2 及固定字号角色，不依赖系统字体；文件清单与覆盖索引见 `data/client/fonts/README.md` 和 `coverage.json`。城市名为白色填充、黑色描边；`frontend/city-names.json` 提供中英映射并支持反向查找。自创地名没有翻译时保持原名，不编造译名；标题 logo 和场景图等美术资源仍可替换。

资源 URL 包含当前内容包的 hash，原版使用基础版本 hash；切换后 CSS、脚本、位图、字体各自使用正确资源集。尚未完成的旧页面请求仍读取原来的包，不会收到新包图片。这套缓存隔离同时用于 Web 和 Android 本地入口。

## 证据与下一步

- 开发证据：源码仓库 `reverse/MOD_RESOURCE_COMPAT_20261019.md`，以及 `rewrite/reports/real-mod-compat-20261019/20261019-225347/results.json`。
- 旧 `REAL_MOD_COMPAT_20261019.md` 及 215416 报告保留的是初始失败，不能当作当前结果。
- 六个包的检查逐包记录源 SHA256 和失败步骤；报告不随普通工具包附带完整 APK 或作者原素材。

修改作者副本时，按[配置字段](CONFIG_REFERENCE.md)、[函数入口](SOURCE_INDEX.md)和[排错表](TROUBLESHOOTING.md)定位；修正后重新导入，并复查出错剧本、规则和保存恢复。

完整移植步骤见[移植指南](porting/README.md)。现行配置可使用[UI 换肤](porting/UI_PRESENTATION.md)、[指挥部布局](porting/HEADQUARTERS_LAYOUT.md)、[剧情事件](porting/SCENARIO_EVENTS.md)和[手工辖区](porting/BTL_JURISDICTIONS.md)。界面改动同时检查画面、点击范围、按钮命令、返回和动画。
