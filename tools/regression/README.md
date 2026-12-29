# QuickSnip 回归脚本

只操作临时目录，不会读取或覆盖真实用户数据。

> 协作约定：日常构建、纯逻辑、资源/打包改动默认只跑 `build.ps1 -Test`（需要时加 `-Perf`），**不要主动加 `-Ui` 或 `-UpdateVisual`**；只有用户明确要求检查界面 / 跑视觉回归时才运行 UI 与视觉检测。

## 自动回归

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\regression\run-regression.ps1
```

加 `-IncludePerf` 运行大数据量搜索、表格绘制和保存耗时基准；加 `-IncludeUi` 运行离屏界面控件检查，并运行轻量视觉回归（10 个关键界面 × 浅色/深色 × 100%/125%/150% 缩放，共 60 张截图与 `tools\regression\visual-baseline` 基线逐像素对比）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\regression\run-regression.ps1 -IncludePerf -IncludeUi
```

运行视觉回归时测试窗口会在屏幕左上角短暂显示后关闭，不读取或覆盖真实用户数据。想保留本次总览拼图（每张拼图包含该主题/缩放下的 10 个界面，方便人工快速扫一眼边框/白边/灰线）和单张截图，可指定输出目录：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\regression\run-regression.ps1 -IncludeUi -VisualOut .\screenshots\visual-regression
```

如果是有意调整了界面样式，确认新截图没问题后更新基线：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\regression\run-regression.ps1 -IncludeUi -UpdateVisual -VisualOut .\screenshots\visual-regression
```

也可以直接通过构建脚本运行（默认构建不跑测试）：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test -Perf -Ui
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test -Ui -UpdateVisual -VisualOut .\screenshots\visual-regression
```

覆盖内容：

- 默认：主数据与网址数据损坏后的 `.bak1` 恢复、无备份时保存锁定、多词搜索、20k 片段/10k 网址搜索与保存耗时、表格 5000 行绘制和行缓冲复用。
- `BehaviorCheck`（默认）：`TextUtil`、文本快贴保存/读取与合并/替换规则、网址备份图标数据与 `onlineFetch` 过滤、剪贴板收藏文本合并/替换语义、统一完整备份（含网址图标）导出解析与合并/替换/图标回滚、热键冲突推荐替代键规则、剪贴板隐私排除（内置密码管理器 / 自定义进程和窗口标题）、自动备份（每周/每次退出、保留份数）、数据占用统计与清理、诊断报告脱敏、全局搜索（片段/网址/收藏文本、多词匹配、排除未收藏与非文本）。
- `UiCheck`（`-IncludeUi`）：设置数据页存在统一「导出完整备份 / 导入完整备份」按钮，旧「备份一份」和单独成就导入导出按钮已移除；新增清理、打开日志、导出诊断、自动备份选项；通用页有剪贴板排除输入框和提示；快捷键页有 5 行状态标签、5 个默认隐藏的推荐替代键按钮和说明文案；帮助备份与恢复页、关于页第 6 个选项卡正常；全局搜索窗含输入框和结果列表。
- `VisualCheck`（`-IncludeUi`）：固定截图主界面、设置数据页、设置快捷键页、文本快贴弹层、超级剪切板弹层、网址快贴主页、分类管理弹层、添加网址弹层、帮助备份页、Ctrl+K 全局搜索弹层；浅色/深色 × 100%/125%/150% 共 6 组 60 张图，逐张对比 `visual-baseline`，差异超过阈值时输出 `diff-*.png` 并失败；同时生成 6 张 `sheet-*.png` 总览供人工快速检查。

## 手工界面回归清单

- 100% / 125% / 150% DPI：主窗口、设置、网址快贴、片段编辑、气泡不重叠、不裁切（可先扫一遍 `-VisualOut` 输出的 6 张总览图）。
- 浅色 / 深色主题：窗口边框四角和四条边对称，无多余阴影、白边或锯齿；内部列表圆角正常。
- 文本快贴：输入停顿后筛选正确；空格多词匹配；Esc 清空；空结果提示正确。
- 网址快贴：多词搜索、Ctrl 多选、多选拖动、多选删除、底部说明在有/无二级分组时都显示。
- 托盘气泡：连续触发时一次只显示一个，悬停暂停，移出继续，关闭按钮可关闭。
