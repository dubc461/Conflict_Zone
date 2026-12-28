# 《战争启示录》简体中文启动器与补丁

用于 Windows 版 **Conflict Zone 1.5**。启动器集成简体中文补丁、战役直达、宽屏显示和 DirectSound 初始化修复。运行时需要本机已安装的英文版游戏。

## 首次安装

准备好 `ConflictZone_LaunchCN.exe`，关闭游戏。建议在安装前备份游戏目录，并将一份启动器保留在游戏目录外，方便还原。

> **选择目录时就可能写入文件。** 启动器会检查游戏根目录的 `ijl15.dll`。文件缺失时会自动补齐，版本不同时会先备份已有文件再替换。请选择要处理的游戏副本。

1. 打开 **补丁安装**，浏览到同时包含 `CONFLICT ZONE.exe` 和 `DATA` 的游戏根目录。
2. 查看检测结果。如果数据或音频不完整，选择包含 `files.bf` 和 `US.bf` 的官方英文版 1.5 补丁目录，点击 **升级 1.5**。升级会从原有的 331 个 MP3 生成游戏需要的 WAV，保留原 MP3。数据升级不会替换游戏主程序。
3. 确认启动器已识别可安装汉化的官方 1.5 主程序。若版本不受支持，请先核对游戏版本及主程序来源。
4. 如需图形兼容层，选择自行准备的 dgVoodoo2 2.87.8 ZIP 或解压目录，架构保留 **自动**，点击 **安装 dgVoodoo2**。已有可用图形环境时可以跳过。
5. 点击 **安装汉化补丁**。完成后点击 **启动游戏** 进入主菜单。

## 启动和设置

| 操作 | 入口 |
| --- | --- |
| 进入主菜单 | 点击底部的 **启动游戏** |
| 直接开始任务 | 在 **战役任务** 中选择阵营与难度，点击任务右侧的 **载入**。ICP 和 GHOST 各有 17 个任务，另有 1 个教学任务 |
| 修改分辨率 | 在 **画面设置** 中选择预设、跟随游戏或输入自定义分辨率。宽屏视野修正默认开启 |
| 调整图形效果 | 在 **画面设置** 中切换 **画面细节打磨**。安装 dgVoodoo2 后也可打开其设置面板 |

启动器偏好保存在 `%APPDATA%\ConflictZone_CN\launcher.ini`。安装后的简要说明见 [Readme_CN.txt](assets/files/Readme_CN.txt)。

## 修复和还原

退出游戏后，在 **补丁安装** 中操作。

- **重新安装 / 修复** 默认保留 `dgVoodoo.conf` 和 `hkcz.ini`。需要覆盖这两个文件时，勾选 **修复时重置补丁配置**。
- **还原英文原版** 使用 `_backup_EN_v1.5`。请保留整个备份目录，包括 `installed_files.txt` 和 `originals.sha256`。
- **撤销升级** 使用 `_backup_CZ15` 恢复本启动器升级前的数据。若也安装了汉化，请先还原英文原版，再撤销升级。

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

| 位置 | 内容 |
| --- | --- |
| [src/Launcher](src/Launcher) 和 [src/UI](src/UI) | 启动参数、任务列表、偏好设置和 WPF 界面 |
| [src/Installation](src/Installation) 和 [src/Update](src/Update) | 目录校验、安装、备份、数据升级和音频转换 |
| [src/Patches](src/Patches) | 主程序适配、显示、鼠标和声音修复 |
| [src/Resources](src/Resources) 和 [assets/files](assets/files) | 版本校验清单及安装资源 |
| [tests/Test-LauncherUi.ps1](tests/Test-LauncherUi.ps1) | 离线界面测试，可提供游戏副本和补丁文件进行集成测试 |
| [tests/Test-Patch15.ps1](tests/Test-Patch15.ps1) | 使用 `-RetailDir`、`-CompatibleExe` 和 `-PatchDir` 测试升级及回滚 |
| [tests/Test-DirectSound.ps1](tests/Test-DirectSound.ps1) | 使用 `-GameDir` 指定已安装目录，或用 `-OriginalExe` 指定汉化前的兼容主程序，在内存中检查声音修复 |

第三方组件的版本、来源和许可信息见 [第三方说明](THIRD_PARTY_NOTICES.md)。
