# Android：使用 MT 默认签名

后续 APK 与作者包采用经过参考样本核对的 MT 管理器默认签名身份。实际证书以 `signing/signing-info.json` 的 `certificateSha256` 为准，不按“默认”“debug”或别名猜测。私钥文件为该配置中登记的 `keystoreFile`，新作者包使用 `android-signing.keystore`。

2026-12-01 已按用户提供的 MT 重签 APK 核实：证书为 AOSP 公开 `testkey`，SHA-256 是 `a40da80a59d170caa950cf15c18c454d47a39b26989d8b640ecd745ba71bf5dc`。项目构建及作者包核对这一完整指纹；对应公开密钥来自 AOSP android-14.0.0_r1，私钥与证书已通过签名挑战验证。旧 R 自有证书 `82e8ba69…` 与其不同。

首次切换与旧 R 自有证书不同，不能直接覆盖旧证书安装。先通过游戏主菜单或暂停设定导出账户和全部存档，保留原始导出。之后在允许的安装方式下换签安装，并用游戏导入功能恢复；不自动卸载应用或删除数据。后续用同一 MT 证书签的包才能互相覆盖，仍须保持包名、versionCode 等安装条件。

## 作者操作

完整解压作者包。保存改过资源的 APK，再拖到 `03-sign-apk.cmd`；也可运行：

```powershell
.\sign-apk.ps1 -Apk 'D:\改版\modified.apk'
```

工具读取 `signing/signing-info.json`，核对密钥文件摘要，对齐到 16 KiB，签名后复查证书和全部非签名条目字节。输出为 `exports/apk-时间-随机号/*-signed.apk`，另附 `signing-result.json` 和签名工具报告。签完再修改 APK 会破坏签名，须重签。

APK内扩展配置位于 `assets/rewrite/`，完整目录对应关系见[JSON路径指南](JSON_PATHS.zh-CN.md)。修改时保留已有注册字段，填写相邻 `.md` 所说明的结构，保存后再签名。

`signing-info.json` 记录 profile、keystoreFile、alias、storePassword、keyPassword、keystoreSha256 与 certificateSha256。只改配置里的指纹无法改变实际证书，也不能保证覆盖安装。旧作者包未登记 keystoreFile 时，脚本仍可读取其旧文件名；这不会把旧证书变成 MT 默认证书。

## 构建维护

仓库使用 `tools/configure_mt_signing.ps1`，先核对用 MT 默认选项签过的参考 APK 或证书 SHA-256，再验证匹配私钥。私钥和生成配置只保存到 `%USERPROFILE%/.codex/keys/`，不写入 Git。需要有效的 keystore、别名和密码；参考 APK 或证书本身不包含用于重签的私钥。

核对成功后生成 `mt-default.keystore`、`mt-default-signing.json` 和 `mt-default-signing.props`。Android Release 构建与作者包打包器读取该配置，未配置时明确停止，不回退旧自有密钥。作者包复制目标密钥，并按实际证书指纹验收。

配置参考：

```powershell
.\tools\configure_mt_signing.ps1 -KeyStore 'D:\signing\mt.jks' -Alias '<实际别名>' -StorePassword '<实际密码>' -KeyPassword '<实际密码>' -ReferenceApk 'D:\signing\MT默认签名样本.apk'
```

核验签名属于电脑检查，不等于已经在手机上完成安装。设备测试另行记录。
