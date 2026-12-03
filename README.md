# GameSaveBackup

基于 WinUI 3 的游戏存档自动备份工具。前端负责界面与交互，后端以独立进程常驻托盘，通过命名管道 IPC 通信；检测存档变化后自动生成带数量上限的备份副本。

## 功能

- 多任务备份：为每个任务配置备份目录、原文件列表、最多保留副本数。
- 自动检测：按设定间隔检查文件哈希，内容变化时才生成新备份，超出副本上限自动删除最旧的一份。
- 前后端分离：界面关闭不影响后台备份；系统托盘可查看状态、开机自启、退出。
- 统计视图：按存档文件展示副本数量与备份活动时间轴。
- 多语言：界面语言可跟随系统或手动切换；`lang/*.ts` 采用 Qt Linguist 格式，放入运行目录后重新进入设置页即可热加载，无需重启。
- 外观：浅色 / 深色 / 跟随系统主题，导航栏可选左侧或顶部。

## 环境要求

- Windows 10 1809（build 17763）及以上
- .NET 8 SDK
- Visual Studio 2022（含 Windows 应用开发工作负载）或仅用 `dotnet build`

项目使用 WinUI 3（WindowsAppSDK `2.6.6-experimental`），unpackaged x64 部署。

## 构建与运行

```bash
dotnet build -p:Platform=x64
cd bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64
GameSaveBackup.exe
```

首次启动时前端会连接后端；若后端未运行，会自动拉起带 `--backend` 参数的进程。

## 配置与数据

- 界面设置：`%LOCALAPPDATA%\GameSaveBackup\ui-settings.json`
- 任务配置：`%LOCALAPPDATA%\GameSaveBackup\config.json`
- 运行日志：`%LOCALAPPDATA%\GameSaveBackup\backup.log`

## 添加 / 修改语言

复制 `lang/zh_CN.ts` 为新的 `<语言代码>.ts`，把根元素的 `language` 改为对应代码（如 `it_IT`），`displayName` 改为语言中显示的名称，然后翻译 `<translation>` 节点。

- 随程序发布：把文件放进源码 `lang\` 目录后重新编译。
- 热加载测试：直接把 `.ts` 放进输出目录 `bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\lang\`，回到“设置”页即会重新扫描并出现在语言列表中。
- 翻译键缺失时自动回退到简体中文。

## 许可证

[MIT](LICENSE) © 2026 TRSEIMC
