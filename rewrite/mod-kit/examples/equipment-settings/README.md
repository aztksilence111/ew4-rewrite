# 完整装备属性与Lua特殊效果

本例通过 `EquipmentSettings.json` 修改帐篷一组4个实际ID：名称、价格、野外回复与防御，并引用Lua被动技能。医疗包改为Lua使用技能，计数随战局保存。原库存不赠送，新数值仅在启用此Mod后生效。

Skills和UseSkill填写已注册技能ID；技能定义的script/function再引用包内Lua。普通数值不需要Lua。两个根配置均为数组，原物品及旧ID仍须存在。完整字段和限制见[作者指南](../../docs/porting/NUMERIC_SETTINGS.md)。

```powershell
.\Ew4.ModTool.exe pack .\project --id=equipment-settings-example --name="装备属性与Lua" --version=1.0
```

需要包含equipmentSettings的新宿主；本例不自动修改正式R、玩家账户或已安装Mod。
