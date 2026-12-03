# 存档与账户

工具和游戏的 save-root 可以不同。2026-12-01新源码中，原版及其本地修改继续使用原有目录；Mod使用 `mods/<稳定标识>/progress/` 保存账户、自动档和手动档。内容指纹仍用于校验和兼容判断；不同Mod进度不自动混用。0.2.52及更早发行包仍使用逻辑指纹目录。

同一ID的兼容更新沿用进度；旧 `mods/<id>/<logicRevision>/` 及 `builtin/<指纹>/` 目录保留，唯一兼容进度复制到新目录，多份进度由用户在存档管理中选择。游戏内存档导入支持按原位置恢复或迁入当前内容，覆盖前保留恢复副本。详见[迁移说明](../docs/porting/SAVE_PROGRESS.md)。

Android 使用应用私有存储，系统文件选择器导入的源文件仍留在用户选择的位置。卸载/清除应用数据会删除应用私有内容，请事先另行备份。

## 实际路径与文件

| 运行方式 | 存档根目录 | Mod安装根目录 |
| --- | --- | --- |
| 独立Web发布默认 | 程序目录/saves | saves/content-mods |
| CLI工具默认 | 工具目录/saves | 工具目录/mods |
| Android | FilesDir/saves | FilesDir/content-mods，系统私有目录，不是下载目录 |
| 开发预览 | 由启动参数--save-root指定 | 默认在save-root下content-mods，可用--mod-root覆盖 |

当前开发5184使用`rewrite/reports/frontend_restoration_20261019/test-profile`，不是CLI工具的saves。路径以启动参数为准，不应依赖某个历史进程号或历史战局快照。

原版根目录有account.json；新模式槽为`saves/mode-1/slot-0.json`（战役）、mode-2（征服）、mode-4（教程），槽0～6。session.json及旧slot文件为兼容路径，不一定是最新模式槽。Mod对应`mods/<id>/progress/`下再出现这些账户和槽文件。

`ModStore.SaveIdentity()/SaveDirectory()`决定稳定的进度空间，`LogicRevision()`识别规则变化，`ClientSaves.SavePath()/ReadSlot()/AutoSave()`决定槽路径。读档和迁移检查地图标识／尺寸、引用定义、兵种层及建设结构，不通过重命名绕过校验。

只复制account.json不等于备份战局；仅复制session.json也不保证保存了最新槽。请使用主菜单或暂停设置中的“导出存档”，账户、各槽、备份和恢复副本按原始字节导出，排除安装内容与启动缓存。CLI export是导出Mod资源，不含存档。
