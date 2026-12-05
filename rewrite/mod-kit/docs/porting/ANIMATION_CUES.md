# 原版动画与通知接入

R 的 Android 与 Windows Web 共用 `effects.js`、兵模和原始关键帧。攻防战术分别读取后端 `offensiveProc`、`defensiveProc`；两项同时触发时分别演出，伤害保持防御战术的结算与白字。攻击特效在发起者位置播放，防御特效在目标命中时播放。胜利反馈 `getrefresh` 对应有明确击杀通知的玩家存活部队。

原 `5b6a8` 的备用攻击选择为：`gun` 攻击舰船或要塞时请求 `index=1`，无备用动作时沿用主动作。其他目标使用 `index=0`。所有国家变体共用这一条件。施工、建筑升级、炮台建造使用原施工粒子；科技升级与将领获得根据高清设置选用原 SD／HD 粒子，保持逻辑尺寸。东西方工厂及三级马厩的烟雾在可见范围内按原元素布局绘制，独立于地形缓存。

## Mod 通知

在 Mod 的 `client/effects.json` 中保留原有字段并增加 `noticeCues`。可以把任何已有、真实产生的通知绑定到原版时间轴、粒子定义或动画片段。没有此字段的旧 Mod 沿用原流程。

```json
{
  "noticeCues": {
    "skill.used": [
      { "profile": "my.unit", "effect": "effect_exploraton.xml" },
      { "profile": "my.unit", "animation": { "library": "anim_upgrade", "name": "refresh" }, "y": -12 }
    ],
    "building.upgraded": { "timeline": "getmedal", "cell": "subject" }
  }
}
```

这是向原文件增加的字段示例，不是完整 `effects.json`。一次绑定只选 `timeline`、`effect`、`animation` 中的一项。默认以通知 `subject` 对应部队为中心；`unit: "target"` 改用目标部队；`cell: "subject"` 或 `"value"` 将该字段按地块号解释。`profile`、`category` 是可选过滤条件。`x`、`y` 为逻辑坐标偏移，`scale` 必须大于零；`layer` 可选 `ground`、`air`、`foreground`。通知动画仅在新提交时播放，读档／重复状态／跳过 AI 沿用既有演出隔离。

原始片段也可通过 `effects.animation(library, name, x, y, options)` 播放；复合资源通过 `effects.play({timeline: name}, x, y, options)` 或 `{effect: name}` 播放。库按需加载，场景清理会使未完成的旧播放失效。现存未绑定兵模也可在 `client/unit-visuals.json` 的 `definitions` 中声明动作，再绑定到相应兵种；包括装甲车库 150–158 的备用素材。

## 原始资源边界

原包共 143 条特效时间轴，其中 139 条的依赖完整。`airstrike`、`airborne`、`antiaircraftfire`、`antiaircraftexp` 分别引用原包也没有提供的 `effect_airstrike.xml`、`effect_parachuter.xml`、`effect_airgun.xml`、`effect_airfire.xml`。它们的原始配置保留；绑定到真实通知前，Mod 必须提供相应定义与图像。加载校验会拒绝缺依赖的绑定。

完整时间轴中的 16 条仅安排舰炮／骑兵音效，视觉动作由兵模播放；其余 123 条包含可绘制特效。计数按时间轴区分，不能要求音效时间轴额外出现图像。

41 份原粒子定义中有 39 份依赖完整。`effect_rocketartillery1.xml`／`effect_rocketartillery2.xml` 引用 `rocket.png`，原包图集只提供 `rocket1.png`；原始名称保留，未猜测二者等价或自动替图。这两份备用定义也需要先补齐依赖再绑定。

原包保留的 `bombing`、`seabombing`、`fortfireleft`／`fortfireright`、`bunkerfire left`／`bunkerfire right`、`xx left`／`xx right` 均可通过通知接口选用。原版现有动作表与可执行代码未检出这些名称的触发引用；保留原定义作为可用素材，不为它们增加战斗规则。火箭炮、鱼雷、机枪、探索等备用粒子也通过同一接口使用。

核对脚本：`tools/audit_original_animations.py`。验收同时覆盖资源依赖、实际战斗响应、备用攻击分支、Canvas／Pixi 可见帧与场景清理；静态资源引用数量不作为逐帧视觉验收。
