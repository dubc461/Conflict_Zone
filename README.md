# 《战争启示录》简体中文启动器与补丁

适用于 Windows 英文版 **Conflict Zone 1.5**，提供简体中文补丁、战役直达、宽屏显示和 DirectSound 初始化修复。

## 下载前请准备

> **启动器不包含游戏本体、官方 1.5 升级包或 dgVoodoo2。** 首次从光盘安装时，请自行准备以下文件。

| 文件                      | 版本与使用方式                                                                                        |
| ------------------------- | ----------------------------------------------------------------------------------------------------- |
| **游戏光盘镜像**          | 使用《战争启示录》（Conflict Zone）Windows 英文原版光盘镜像。挂载镜像后，将游戏安装到本地硬盘。       |
| **官方英文版 1.5 升级包** | 从光盘版升级时，请保留原始升级包。启动器升级数据和音频时需要同一目录下的 `files.bf` 和 `US.bf`。      |
| **dgVoodoo2 v2.87.8**     | 如需图形兼容层，请准备此版本的 ZIP 压缩包或解压目录。启动器会校验组件版本，其他版本可能无法通过校验。 |



## 首次安装

准备好 `ConflictZone_LaunchCN.exe`，关闭游戏。

1. 打开 **补丁安装**，选择游戏根目录。
2. 选择升级包目录，点击 **升级 1.5**。
3. 确认启动器已识别可安装汉化的官方 1.5 主程序。
4. 如需图形兼容层，选择 dgVoodoo2 v2.87.8 的 ZIP 压缩包或解压目录，架构保留 **自动**，点击 **安装 dgVoodoo2**。
5. 点击 **安装汉化补丁**。完成后点击 **启动游戏** 进入主菜单。

启动器偏好保存在 `%APPDATA%\ConflictZone_CN\launcher.ini`。安装后的简要说明见 [Readme_CN.txt](assets/files/Readme_CN.txt)。

## 修复和还原

- **重新安装 / 修复** 默认保留 `dgVoodoo.conf` 和 `hkcz.ini`。
- **还原英文原版** 使用 `_backup_EN_v1.5`。
- **撤销升级** 使用 `_backup_CZ15` 恢复本启动器升级前的数据。若安装了汉化，请先还原英文原版，再撤销升级。

## 从源码构建

建议使用 Windows、.NET Framework 4.8 和 Windows PowerShell 5.1。构建使用系统提供的 C# 编译器及 WPF 程序集。依赖和资源清单已在仓库内，无需联网下载。

在项目根目录运行以下命令，生成 `dist\ConflictZone_LaunchCN.exe` 并执行离线界面测试。只构建时可省略 `-Test`。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build\build.ps1 -Test
```

### 检查游戏目录

将示例路径换成本机游戏根目录。安装汉化后，正常结果应包含 `EXE=LOCALIZED`、`DATA=OK`、`AUDIO=OK` 和 `INTEGRITY=OK`。如果菜单、简报和战场都无声，先查看音频检查结果，再检查 Windows 音量混合器中的游戏音量和输出设备。

```powershell
$game = 'D:\Games\Conflict Zone'
.\dist\ConflictZone_LaunchCN.exe --verify --dir $game
```

### 开发与测试

| 位置                                                             | 内容                                                                                             |
| ---------------------------------------------------------------- | ------------------------------------------------------------------------------------------------ |
| [src/Launcher](src/Launcher) 和 [src/UI](src/UI)                 | 启动参数、任务列表、偏好设置和 WPF 界面                                                          |
| [src/Installation](src/Installation) 和 [src/Update](src/Update) | 目录校验、安装、备份、数据升级和音频转换                                                         |
| [src/Patches](src/Patches)                                       | 主程序适配、显示、鼠标和声音修复                                                                 |
| [src/Resources](src/Resources) 和 [assets/files](assets/files)   | 版本校验清单及安装资源                                                                           |
| [tests/Test-LauncherUi.ps1](tests/Test-LauncherUi.ps1)           | 离线界面测试，可提供游戏副本和补丁文件进行集成测试                                               |
| [tests/Test-Patch15.ps1](tests/Test-Patch15.ps1)                 | 使用 `-RetailDir`、`-CompatibleExe` 和 `-PatchDir` 测试升级及回滚                                |
| [tests/Test-DirectSound.ps1](tests/Test-DirectSound.ps1)         | 使用 `-GameDir` 指定已安装目录，或用 `-OriginalExe` 指定汉化前的兼容主程序，在内存中检查声音修复 |

第三方组件的版本、来源和许可信息见 [第三方说明](THIRD_PARTY_NOTICES.md)。
