# 快贴 (QuickSnip)

**当前版本：v1.2.2**（版本号定义在 `src/Program.cs` 的 `App.Version`）

轻量、离线、随叫随到的**文本快贴 + 超级剪切板 + 网址快贴 + JSON 格式化 + SM4 加解密**五合一工具。
单文件 exe，双击即用（直接打开主界面），无需安装，不联网，不收集任何数据。

![主界面](screenshots/manager.png)

## 功能

| 能力 | 说明 |
| --- | --- |
| 文本快贴 | 常用回复 / SQL / 签名 / 命令存成片段，绑关键字，任意输入框按热键搜关键字回车即插入 |
| 超级剪切板 | 自动记录复制过的文本、图片、文件；`Alt+V` 唤出面板，搜索、回车粘回原窗口；支持托盘暂停记录、按进程/窗口标题排除，内置常见密码管理器排除规则 |
| 网址快贴 | 两级分类收藏网址，卡片式管理，标题/网址/简介模糊搜索；`Ctrl+Alt+O` 唤出搜索弹层，回车用指定或系统默认浏览器打开；支持 HTML 书签导入导出、联网获取标题/favicon（默认关闭），换机走统一完整备份（含图标） |
| JSON 格式化 | 左右分栏，自动排版、折叠展开、行号、压缩成一行、历史记录、单击选中、双击可编辑键名与值；顶部整条搜索栏（命中计数 + 上一个 / 下一个 + 清空），键名和值都能搜，只有当前命中那一行铺蓝底，`Enter` / `Shift+Enter` 或箭头逐条跳 |
| SM4 加解密 | 上下两块独立、整页可滚动，ECB / CBC、Pkcs7 / Pkcs5 / None、密钥与 IV（框内小叉一键清空、框外历史各 10 条）、UTF-8 / Hex / Base64、结果实时算出、结果框横跨整块，复制后按钮变「已复制」并弹出提示 |
| 动态占位符 | `{date}` `{time}` `{clipboard}` `{input:提示}` `{uuid}` `{random:1-100}` `{cursor}` |
| 主题 | 浅色 / 深色 / 跟随系统 |
| 快捷入口 | 设置里可为各页面单独配置全局快捷键，并显示每个热键的当前状态（已注册 / 被占用 / 自动降级原因及推荐替代键）；主窗口任意页按 `Ctrl+K` 全局搜索片段、网址和剪贴板收藏文本；有搜索框的页面（文本快贴 / 超级剪切板 / 网址快贴 / JSON 格式化）按 `Ctrl+F` 聚焦当前页搜索框 |
| 备份与维护 | 「设置 → 数据」统一导入导出完整备份（文本快贴、剪贴板收藏文本、网址及图标、成就，压成单行 JSON）；支持每次退出/每周自动备份、保留份数与清理旧残留；可打开日志、导出不含正文和密钥的诊断信息 |

## 使用

1. 双击 `QuickSnip.exe`（直接打开管理界面；托盘图标也会出现）
2. 托盘图标右键 → 打开管理界面
3. 默认 `Ctrl+Alt+Space` 在任意输入框唤出片段搜索，输入关键字后回车插入
4. 默认 `Alt+V` 唤出剪切板面板，`Ctrl+Alt+O` 打开网址快贴，`Ctrl+Alt+J` 直达 JSON 页，`Ctrl+Alt+M` 直达加解密页（这些快捷键都可以在「设置 → 快捷键」里改；若被别的软件占用，程序启动时会自动换成同组里空闲的一个，实际值以设置页显示为准）
5. 主窗口任意页按 `Ctrl+K` 打开全局搜索，同时搜索文本片段、网址快贴和剪贴板收藏文本；`Enter` 跳转/打开/复制，`Esc` 关闭；按 `Ctrl+F` 聚焦当前页搜索框（文本快贴 / 超级剪切板 / 网址快贴 / JSON 格式化）

详细说明见 [使用说明.md](使用说明.md)。

## 构建

需要 Windows 自带的 .NET Framework 4.x（Win10/11 已预装），无需 SDK、无需 Visual Studio：

```bat
powershell -ExecutionPolicy Bypass -File build.ps1
```

回归测试与发布打包：

```bat
powershell -ExecutionPolicy Bypass -File build.ps1 -Test
powershell -ExecutionPolicy Bypass -File build.ps1 -Test -Perf -Ui
powershell -ExecutionPolicy Bypass -File release.ps1
```

`release.ps1` 会重新构建并跑默认回归，在 `dist\QuickSnip-v版本号-win-x64\` 生成只含 `QuickSnip.exe`、使用说明和 LICENSE 的绿色包与同名 zip，并输出 `SHA256SUMS.txt`。

脚本调用 `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` 把 `src\*.cs` 编译成单文件 `QuickSnip.exe`（约 1.1 MB，其中包含应用图标与内嵌的两张徽章位图）。

不想用脚本也可以直接手敲（**必须先 cd 到项目根目录**，否则 `/win32icon:app.ico` 找不到）：

```bat
cd /d <项目根目录>
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /platform:anycpu /optimize+ ^
  /unsafe /win32icon:app.ico /out:QuickSnip.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  src\*.cs
```

语言级别为 **C# 5**（csc 自带编译器不支持更高语法），修改代码时不要用字符串插值、`?.`、`out var` 等特性。
覆盖 `QuickSnip.exe` 前先把正在运行的实例退掉，否则会报 `CS0016`（文件被占用）。

## 截图

| 文本快贴 | 剪切板历史（`Alt+V`） |
| --- | --- |
| ![文本快贴](screenshots/manager.png) | ![剪切板](screenshots/clipboard.png) |

| JSON 格式化 | SM4 加解密 |
| --- | --- |
| ![JSON](screenshots/json.png) | ![SM4](screenshots/sm4-demo.png) |

| JSON 搜索 | SM4 解密（滚到下半块） |
| --- | --- |
| ![JSON 搜索](screenshots/json-search.png) | ![SM4 解密](screenshots/sm4-demo2.png) |

| 设置 |
| --- |
| ![设置](screenshots/settings.png) |

## 目录

```
src\            全部源码（C# 5 / WinForms，无第三方依赖）
tools\          辅助脚本：生成图标、造测试数据、SM4 国标向量自检
tools\regression\ 自动回归（行为 / 恢复 / 性能 / 界面 / 视觉基线）
app.ico         应用图标
screenshots\    界面截图与视觉回归总览图
build.ps1       一键构建（可带测试）
release.ps1     发布打包（干净 zip + SHA-256）
使用说明.md      面向使用者的手册
```

## 第三方

- 图标路径大多来自 [Phosphor Icons](https://phosphoricons.com)（MIT License，版权声明见 `src\IconsData.cs` 顶部）。
- 除 Windows 自带的 .NET Framework 与上述图标外，无其它第三方依赖。

## 数据

所有运行数据都在 exe 同目录的 `data\` 子目录，纯文本 JSON，可直接备份或编辑（首次运行自动创建；旧版根目录数据会在首次启动时自动迁移并删除旧文件）：

- `QuickSnip.data.json` 片段与全部设置
- `QuickSnip.clipboard.json` + `clips\` 剪切板历史与图片
- `QuickSnip.sites.json` + `QuickSnip.sites.favicons\` 网址快贴数据与 favicon
- `QuickSnip.jsonhistory.json` / `QuickSnip.sm4history.json` 两个工具各自的历史
- `backups\` 自动完整备份（开启后生成，可在设置中改目录）

程序目录下的 `quicksnip.log` 是运行日志。

换机请使用「设置 → 数据」的统一完整备份/导入（包含文本快贴、剪贴板收藏文本、网址及图标、成就），或在退出程序后复制整个程序目录。软件纯离线运行，不联网、不收集任何数据。

## 许可

MIT，见 [LICENSE](LICENSE)。
