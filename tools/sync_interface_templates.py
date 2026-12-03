"""Generate distributable interfaces and local Markdown from maintained guides.

Existing nonempty runtime configurations are never overwritten. --check verifies
the generated files without writing. Examples are documentation, never live JSON.
"""
import argparse
import hashlib
import json
import os
import re
from pathlib import Path

INTERFACES = [
    ("skills", "definitions/skills.json", "array", "RULE_EXTENSIONS", "自定义技能（含原版效果组合、战术与指令）"),
    ("traits", "definitions/traits.json", "array", "RULE_EXTENSIONS", "兵种特性"),
    ("statuses", "definitions/statuses.json", "array", "RULE_EXTENSIONS", "持续状态"),
    ("unitBindings", "definitions/unit-bindings.json", "array", "RULE_EXTENSIONS", "兵种技能与特性绑定"),
    ("commanderBindings", "definitions/commander-bindings.json", "array", "RULE_EXTENSIONS", "将领技能绑定"),
    ("itemBindings", "definitions/item-bindings.json", "array", "ITEM_EFFECTS", "装备与消耗品技能绑定"),
    ("equipmentSettings", "EquipmentSettings.json", "array", "NUMERIC_SETTINGS", "装备完整属性与Lua技能引用"),
    ("skillSettings", "SkillSettings.json", "array", "NUMERIC_SETTINGS", "将领技能名称与原数值"),
    ("legacySkillParameters", "definitions/legacy-skill-parameters.json", "object", "NATIVE_SKILL_COMPOSITION", "原版技能统一数值"),
    ("victoryRules", "definitions/victory-rules.json", "object", "RULE_EXTENSIONS", "战役与征服胜负条件"),
    ("presentation", "presentation/skill-layout.json", "object", "RULE_EXTENSIONS", "技能界面排列"),
    ("scenarioEvents", "events.json", "object", "SCENARIO_EVENTS", "剧本事件（含势力、部队、对话、外交与控制切换）"),
    ("victoryPresentation", "victory-screen.json", "object", "VICTORY_MODDING", "结算界面"),
    ("commanderDialogues", "commander-dialogues.json", "object", "RULE_EXTENSIONS", "将领喊话"),
    ("deploymentLimits", "deployment-limits.json", "object", "RULE_EXTENSIONS", "上将派遣名额"),
    ("metagame", "metagame.json", "object", "METAGAME_AND_BRIEFING", "账户、商品、任务、成就与奖励"),
    ("stageIntroPresentation", "stage-intro.json", "object", "METAGAME_AND_BRIEFING", "战役说明界面"),
    ("formationCounts", "formation-counts.json", "object", "RULE_EXTENSIONS", "编制显示数量"),
    ("campaignVisibility", "campaign-visibility.json", "object", "RULE_EXTENSIONS", "战役显示与隐藏"),
    ("geography", "geography.json", "object", "GEOGRAPHY", "山地、海洋与地图地理"),
    ("pauseObjectivesPresentation", "pause-objectives.json", "object", "PAUSE_OBJECTIVES", "暂停目标界面"),
    ("mapColors", "map-colors.json", "object", "MAP_COLORS", "阵营地图颜色"),
    ("aiControl", "ai-control.json", "object", "AI_CONTROL", "AI设定界面"),
    ("storyPresentation", "story/catalog.json", "object", "STORY_PRESENTATION", "剧情场景与事件树"),
    ("headquartersPresentation", "headquarters.json", "object", "HEADQUARTERS_LAYOUT", "指挥部布局与按钮"),
    ("unitLayers", "unit-layers.json", "object", "UNIT_LAYERS", "空地分层"),
    ("construction", "construction.json", "object", "CUSTOM_CONSTRUCTION", "自定义建造"),
    ("economy", "economy.json", "object", "SCENARIO_ECONOMY", "剧本建筑经济"),
    ("commanderAbilities", "commander-abilities.json", "object", "COMMANDER_ABILITIES", "将领能力栏与高星显示"),
    ("unitRecruitment", "unit-recruitment.json", "object", "INDEPENDENT_UNITS", "独立兵种招募"),
    ("aiOrders", "ai-orders.json", "object", "AI_DEFEND_ORDERS", "部队协防命令"),
    ("unitTypes", "unit-types.json", "object", "UNIT_TYPES", "多主副兵种属性"),
]
FIXED = [
    ("army-capacity.json", "ARMY_CAPACITY", "部队容量", {}),
    ("diplomacy.json", "DIPLOMACY", "外交与索取", {}),
    ("commander-skins.json", "COMMANDER_SKINS", "将领皮肤与面板", {}),
    ("ui-presentation.json", "UI_PRESENTATION", "通用界面样式", {"schema": 1}),
]


def generate(root: Path, check: bool):
    source = root / "rewrite/mod-kit"
    target = root / "rewrite/data/rewrite"
    errors = []
    changed = 0

    def write(path: Path, text: str):
        nonlocal changed
        data = text.replace("\r\n", "\n").encode("utf-8")
        if path.is_file() and path.read_bytes().replace(b"\r\n", b"\n") == data:
            return
        changed += 1
        if check:
            errors.append(str(path.relative_to(root)))
        else:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)

    # Mirror documentation and text examples. Sample JSON/Lua becomes .md and
    # cannot be discovered as active rule configuration by any loader.
    docs = {}
    for branch in ("docs", "examples"):
        for path in (source / branch).rglob("*"):
            if path.is_file() and path.suffix in (".md", ".json", ".lua"):
                rel = path.relative_to(source)
                output = target / "manual" / (str(rel) if path.suffix == ".md" else str(rel) + ".md")
                docs[path.resolve()] = output
    for path, output in docs.items():
        text = path.read_text("utf-8-sig")
        if path.suffix != ".md":
            text = f"# {path.name}（示例，仅供复制）\n\n下面内容未启用，复制后须修改 ID、引用和数值。\n\n```{path.suffix[1:]}\n{text.rstrip()}\n```\n"
        else:
            def link(match):
                image, label, destination = match.groups()
                if re.match(r"^(https?://|mailto:|#)", destination):
                    return match.group()
                location, _, fragment = destination.partition("#")
                resolved = (path.parent / location).resolve()
                if resolved in docs:
                    rel = os.path.relpath(docs[resolved], output.parent).replace("\\", "/")
                    return f"[{label}]({rel}{'#' + fragment if fragment else ''})"
                return f"{label}（原工程路径：`{destination}`）"
            text = re.sub(r"(!?)\[([^\]]*)\]\(([^)]+)\)", link, text)
        write(output, text)

    manifest_path = target / "extension.json"
    manifest = json.loads(manifest_path.read_text("utf-8-sig"))
    manifest["emptyTemplates"] = True
    list_fields = {"skills", "traits", "statuses"}
    index = ["# 内置 Mod 接口\n", "所有入口文件与说明直接随 Android APK、Windows 运行目录和作者工程提供。",
             "APK 路径为 `assets/rewrite/`，Windows 为 `data/rewrite/`，作者工程为 `project/rewrite/`。引用一律使用 `rewrite/...`。\n",
             "`extension.json` 已注册全部扩展入口。保留 `emptyTemplates:true` 时，空对象 `{}` 和空数组 `[]` 表示继承原规则；零字节文件、null、缺失文件、错误类型及未知字段仍会报错。填写时以同名 .md 的格式为准，带 schema 的对象须补 schema。已有非空配置保留，不能把地理、外交等现用设置清空来套模板。\n",
             "| 接口 | 配置 | 说明 |", "| --- | --- | --- |"]
    examples = sorted((source / "examples").glob("*/rewrite/extension.json"))
    for field, path, kind, guide, title in INTERFACES:
        if field in manifest:
            configured = manifest[field]
            if field in list_fields:
                path = configured[0] if configured else "rewrite/" + path
            else:
                path = configured
            path = path.removeprefix("rewrite/")
        manifest[field] = ["rewrite/" + path] if field in list_fields else "rewrite/" + path
        config = target / path
        if not config.exists():
            write(config, "[]\n" if kind == "array" else "{}\n")
        sibling = config.with_suffix(".md")
        relative = os.path.relpath(target / f"manual/docs/porting/{guide}.md", sibling.parent).replace("\\", "/")
        sample = ""
        for example in examples:
            registration = json.loads(example.read_text("utf-8-sig")).get(field)
            if registration:
                sample_path = example.parent.parent / (registration[0] if isinstance(registration, list) else registration)
                if sample_path.is_file():
                    sample = sample_path.read_text("utf-8-sig").strip()
                    break
        body = f"# {title}\n\n入口字段：`{field}`；资源路径：`rewrite/{path}`。已在 `extension.json` 注册。\n\n空文件应写 `{'[]' if kind == 'array' else '{}'}`，含义是继承默认规则。原文件已有配置时保留原内容。\n\n全部字段、可选值、限制及触发条件见[接口说明]({relative})。\n"
        if field == "skills":
            extra = os.path.relpath(target / "manual/docs/porting/NATIVE_SKILL_COMPOSITION.md", sibling.parent).replace("\\", "/")
            body += f"\n原版技能拼接使用 [nativeEffects]({extra})；普通效果、战术和指令均写在此技能数组内，无须另造入口。\n"
        if field in ("equipmentSettings", "skillSettings"):
            body += ("\n## 直接编辑原属性\n\n本文件已展开原版实际使用的属性和数值，不再只提供空模板。"
                     "保留 `emptyTemplates:true` 与现有路径；完整原值表表示继承默认规则，不改变原存档身份。"
                     "修改后重新封包导入，无须重编 APK；加载后使用缓存，局内不读取 JSON。\n")
            if field == "skillSettings":
                body += "\n共29种技能、36个参数，每行包含Id、Name和具名参数。[技能数值对照](definitions/numeric-skills.md)。\n"
            else:
                body += ("\n共54款装备和消耗品，LegacyIds保留228个实际ID的归属；修改一款即作用于整组。"
                         "Skills引用已注册的JSON/Lua技能，UseSkill引用消耗品使用技能。[装备数值对照](definitions/numeric-items.md)。\n")
        if sample:
            body += f"\n以下是填入时的格式示例，尚未启用；请修改 ID、引用及数值，不能覆盖整个 extension.json：\n\n```json\n{sample}\n```\n"
        else:
            body += "\n该接口的完整示例与相关子接口见上述说明，填写后重新校验、封包并导入。\n"
        if field == "metagame":
            body += ('\n## 同款装备\n\n'
                     '`equipment` 控制每位将领的同款装备。默认允许重复，只受装备槽与库存约束；'
                     '`allowDuplicates:false` 将同款限制为一件。`maximumCopiesPerCommander` 可为任意正整数或null；'
                     '上限可以大于当前槽数，实际取槽数与同款上限的较小值。'
                     '例如上限8、槽数2时最多2件，扩展到10槽后最多8件。卸下操作每次移除一件。\n\n'
                     '```json\n{"schema":1,"equipment":{"allowDuplicates":true,"maximumCopiesPerCommander":8}}\n```\n')
        write(sibling, body)
        index.append(f"| {title} | [{path}]({path}) | [.md]({sibling.relative_to(target).as_posix()}) |")
    manifest.setdefault("scripts", [])
    write(manifest_path, json.dumps(manifest, ensure_ascii=False, indent=2) + "\n")
    for path, guide, title, default in FIXED:
        config = target / path
        if not config.exists():
            write(config, json.dumps(default, ensure_ascii=False, indent=2) + "\n")
        sibling = config.with_suffix(".md")
        write(sibling, f"# {title}\n\n固定路径 `rewrite/{path}`，不需要往 extension.json 增加同名字段。已有配置须保留。\n\n[全部字段与示例](manual/docs/porting/{guide}.md)。\n")
        index.append(f"| {title}（固定路径） | [{path}]({path}) | [.md]({sibling.name}) |")
    write(target / "scripts/README.md", "# Lua 脚本\n\n脚本放在本目录，按 `rewrite/scripts/名称.lua` 引用。extension.json 的 scripts 默认空数组，可填脚本路径；技能或事件中的 script 引用也会加载脚本。\n\n[函数、上下文与预算](../manual/docs/porting/RULE_EXTENSIONS.md)。空脚本不会自动提供 handler，不生成可执行示例。\n")
    index += ["", "其他已支持的资源接口直接在既有文件中编辑，不往 extension.json 注册：",
              "", "| 资源 | 说明 |", "| --- | --- |",
              "| legacy/*.json：将领、兵种、装备、建筑、招募与成长 | [基础表](manual/docs/porting/SPLIT_CATALOG.md) |",
              "| client/manifest.json：侧栏、地图文字、布局、图集 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |",
              "| client/unit-visuals.json：国家兵模与动画 | [兵模](manual/docs/porting/UNIT_VISUALS.md) |",
              "| client/countries.json：国家与资源 | [国家](manual/docs/porting/GLOBAL_COUNTRIES.md) |",
              "| client/effects.json、音乐、音效与贴图 | [配置索引](manual/docs/CONFIG_REFERENCE.md) |",
              "| original/*.btl：地图、部署、辖区及嵌入胜负 | [辖区](manual/docs/porting/BTL_JURISDICTIONS.md) · [战役](manual/docs/porting/SCENARIO_ARMIES.md) |",
              "| scripts/*.lua：扩展脚本 | [脚本说明](scripts/README.md) |", "",
              "Markdown 仅作说明，随 Mod 导出保留，但不执行且不计入规则指纹。修改生效数据仍需重新封包导入；不是实时热加载。现有正式旧客户端不识别 emptyTemplates，须使用包含本接口的新宿主。\n"]
    write(target / "README.md", "\n".join(index))
    write(target / "extension.md", "# 扩展注册入口\n\n[全部内置接口](README.md)。入口只登记路径，技能对象应写在 definitions/skills.json 的数组中。\n\n`schema:1`、`apiVersion:3`、`emptyTemplates:true` 保留。空配置继承原规则，已有字段和路径不能重复。scripts 是 Lua 路径数组。其他字段的类型与内容见各同名 .md。\n")
    index_path = root / "rewrite/data/runtime-content.json"
    runtime = json.loads(index_path.read_text("utf-8-sig"))
    records = {entry["path"]: entry for entry in runtime["files"]}
    for path in sorted(target.rglob("*")):
        if path.is_file():
            name = path.relative_to(target.parent).as_posix()
            raw = path.read_bytes()
            records[name] = dict(path=name, bytes=len(raw), sha256=hashlib.sha256(raw).hexdigest())
    ordered = [entry["path"] for entry in runtime["files"]]
    ordered.extend(sorted(set(records) - set(ordered)))
    runtime["files"] = [records[name] for name in ordered]
    write(index_path, json.dumps(runtime, ensure_ascii=False, indent=2) + "\n")
    if errors:
        raise SystemExit(json.dumps({"errors": len(errors), "stale": errors[:12]}, ensure_ascii=False))
    print(json.dumps({"registeredInterfaces": len(INTERFACES), "fixedInterfaces": len(FIXED), "manualFiles": len(docs), "changed": changed, "errors": 0}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    generate(args.root.resolve(), args.check)
