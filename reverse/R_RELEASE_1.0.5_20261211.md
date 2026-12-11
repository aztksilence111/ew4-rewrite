---
tags: [R平台, 正式发行, 辖区, 兼容]
---

# R 1.0.5 正式发行

2026-12-11 发布 R 通用宿主 1.0.5／Android code78：[GitHub发行页](https://github.com/aztksilence111/ew4-rewrite/releases/tag/v1.0.5-20261211)。远端 main、版本标签及所有附件摘要核对一致。

本版保持 R 通用宿主发行路径。Android APK 与 Windows x64 独立 Web ZIP不内置任何 Mod；玩家继续在 R 内导入自己的内容包。修正友军辖区染色优先级：玩家接管友军中心时统一辖区，AI友军保留玩家地块和农田；友军在玩家辖区击毁敌方要塞后，可接管的地块归玩家。玩家重新进入己方中心可收回旧局遗留的友军色块，普通经过友军地块不改变归属。

| 附件 | 大小 | SHA-256 |
| --- | ---: | --- |
| Android R APK | `ew4-rewrite-1.0.5-20261211-android.apk` | 随附件提供 |
| Windows x64独立Web ZIP | `ew4-rewrite-1.0.5-20261211-web-win-x64.zip` | 随附件提供 |
| 发布清单 | `release-manifest.json` | 随附件提供 |
| SHA-256清单 | `SHA256SUMS.txt` | 随附件提供 |

辖区玩家优先专项及既有邻区／完整Mod回归共1,136项、0错误；Web Release、Android ARM64 Release、APK签名／双ABI／16 KiB对齐及Windows文件校验通过。完整Mod只用于隔离功能回归，没有装入发行包。未进行Android真机执行或新增性能测量。[验证摘要](../build/release-1.0.5-20261211/validation-summary.json) · [发行凭据](../build/release-1.0.5-20261211/release-remote.json)
