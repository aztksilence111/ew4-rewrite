# R 1.0.0 正式版

本版将可选预设技能纳入正式宿主，版本统一为1.0.0；Android内部版本递增至code73，沿用正式包名 `org.ew4.reconstruction`、MT签名及ARM64／x64双ABI。Windows提供x64独立Web程序。

## 预设技能与作者调用

全部技能已汇总到 [预设技能总册](mod-kit/docs/porting/PRESET_SKILL_CATALOG.md)：12种新预设／20定义、40种原版效果、3种战术接口、6种主动示例、8种特性、101个军令机制键及条件索引。每类标注注册、定义和调用方式，JSON使用缩进与具名参数。Windows发行内路径为 `docs/porting/PRESET_SKILL_CATALOG.md`。

新增装备效果、水文学、教官、兵种克制、交叉火力、炮兵冲锋、战术精通、出其不意、傲慢、鲁莽、衰老、疏忽大意12种预设，提供20项可读JSON定义。百分比直接写0—100整数，省略说明时按当前参数生成文字。

作者先在 `rewrite/extension.json` 注册技能文件，再通过 `commanderBindings/unitBindings/itemBindings` 绑定。见 [完整调用指南](mod-kit/docs/porting/SKILL_PRESETS.md) 与 [最小示例](mod-kit/examples/skill-presets/README.md)。Windows发行内随附 `docs/porting/SKILL_PRESETS.md` 和 `examples/skill-presets/`。

装备预设可填写具名属性，或引用当前Mod的永久装备效果。水文学调整渡河消耗，教官减少训练资源并增加部队经验；战术精通每个本方回合最多成功一次，履历随存档保留，骑兵歼灭续击优先；衰老扣除防御加值和护甲合计，最低为0。

## 内容与存档

普通正式R包含原版内容、Mod导入及双端存档导出导入，不内置Mod和原生性能采样桥。现有Mod继续使用原入口；新增预设需要由作者注册并绑定。使用 `preset` 字段的Mod须使用1.0.0或后续兼容宿主，旧0.2.58不支持该字段。

保留既有规则、渲染、输入、规划及资源寿命改进。性能专项保持结束，本版不新增整轮提速结论；大型Mod后期停顿和设备持续运行表现沿用已记录的边界。Android真机执行及热状态未在本轮验证。
