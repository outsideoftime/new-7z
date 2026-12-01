---
version: alpha
name: New7z
description: Windows 11 Fluent 本地归档工具，使用熟悉的文件工作区与蓝色拉链品牌。
colors:
  primary: "#0067c0"
  primary-hover: "#005a9e"
  background: "#edf1f7"
  surface: "#ffffff"
  layer: "#f8f9fc"
  text: "#1b1b1f"
  muted: "#5c6470"
  border: "#dce1e8"
  selected: "#e5f0fb"
  success: "#107c41"
  danger: "#b42318"
  warning: "#8a5200"
typography:
  sans:
    fontFamily: '"Segoe UI Variable", "Segoe UI", "Microsoft YaHei UI", sans-serif'
    fontSize: "14px"
    lineHeight: "1.5"
  mono:
    fontFamily: 'Consolas, "Cascadia Mono", monospace'
rounded:
  DEFAULT: "4px"
  card: "8px"
  window: "12px"
spacing:
  unit: "4px"
  page: "32px"
  section: "24px"
components:
  button:
    rounded: "4px"
    backgroundColor: "{colors.primary}"
  card:
    rounded: "8px"
    backgroundColor: "{colors.surface}"
  dialog:
    rounded: "12px"
    backgroundColor: "{colors.surface}"
---

# New7z Design System

2026-11-04 原生系统集成：Windows 11 Explorer 采用系统绘制的 New7z 子菜单，随文件、文件夹、归档选择切换命令；不使用 HTML 浮层替代系统菜单。快捷压缩和解压进入现有任务界面，错误和密码交互由主程序处理。当前用户开发注册与真实操作证据见 `docs/Explorer右键验收.md`；应用内右键的 HTML 原型与原生 Explorer 扩展分别维护实现范围。

## Overview

设计北极星：Windows 11 文件资源管理器的工作密度，结合当前蓝色拉链 Logo 的归档语义。用户通过目录和文件列表操作，品牌表达集中在归档属性中的体积对照条。产品工具语域，简体中文，Windows 桌面优先；本轮原型不包含日本市场或日语范围。

这是用户委托的首轮候选设计，尚未经用户评审。项目此前仅有 SDK 与图标，无既有 UI、业务文档或共享组件；依据见 [功能设计](docs/功能设计.md)。不引入营销大标题、统计看板或全屏毛玻璃。

当前工程已增加 WinUI 3 原生开发版，真实能力与差异见 [工程说明](docs/工程说明.md)。本文原型 token 规范继续用于设计评审；原生界面通过 Windows ThemeResource 适配系统主题和强调色，尚未完成逐组件对齐。Explorer 菜单已原生实现，HTML 场景页继续保留为设计参考。

Token ownership：本文件 frontmatter 的浅色命名值是规范；`prototype/tokens.css` 用 `--color-<key>` 映射，深色补充在同文件 `[data-theme="dark"]` 中，运行时统一由 `prototype/styles.css` 消费。主题补充值由 `tokens.css` 独占定义，不在页面内另建调色板。HTML 不内嵌视觉值。原生 WinUI 阶段将通过 ResourceDictionary 适配同一语义。

## Colors

蓝用于主操作、选中标记与焦点。白色连续内容层置于偏冷的底材之上。正文 text、辅助 muted，描边 border，选择区域 selected。成功/错误/注意使用图标与文本共同传意，不能仅靠色彩。浅深主题维持相同语义；高对比使用系统颜色覆盖，系统透明关闭时退化为实色。

## Typography

Segoe UI Variable 优先，中文使用 Microsoft YaHei UI 回退。标题 28/600，区块 18/600，正文与控件 14，辅助 12；中文不刻意加字距。数据使用 tabular-nums；路径与扩展名保留原文，不为了紧凑裁切掉必要操作信息。

## Layout

Explorer 任务采用独立 `ShellTaskWindow`，任务窗口目标大小 600 × 380 DIP；配置窗口按表单内容调整高度，并受当前显示器工作区约束，内容较长时可滚动。按用户要求不显示系统标题栏和标题栏按钮，图标/任务标题区域用于拖动，底部「关闭」和 Escape 负责退出；任务执行期间先确认取消并等待安全结束。保留原生边框，内容与错误共用内部滚动，底部按钮固定。压缩、解压与测试不实例化主窗口；只有「用 New7z 打开」进入归档浏览器。这是用户指定的系统快捷任务变体，与主程序任务中心区分入口。

4 px 节奏：页面边距 32，区块间距 24，导航宽 208。窗口外边距 28，设计评审画布 1440 × 960。列表行高 52，主内容与可收起的 248 px 属性栏并列。980 px 以下收起导航文字、属性转下方；640 px 以下导航移为横排且表格局部横向滚动。原生产品最小窗口目标 900 × 620 DIP，与浏览器重排检查分开。

## Elevation & Depth

标题栏/导航模拟 Mica，内容以连续浅色层承托。只在应用窗口与模态浮层使用明显阴影；静态列表不用漂浮卡片。Acrylic 保留给短暂菜单；Smoke 遮罩表示阻塞。CSS 是视觉近似，不是真正 DWM 材质。

## Shapes

控件圆角 DEFAULT、卡片 card、主窗与弹窗 window；分别通过 `--radius-control/card/window` 映射。按钮为轻微圆角矩形；状态小标签可用小胶囊。边界细、间距稳定，不把所有行套入独立大圆角卡片。

## Components

2026-11-25 解压失败反馈：主窗口错误 InfoBar 与 Explorer 解压任务窗口提供「反馈解压问题」入口，先说明预填字段和公开可见性，再由用户确认打开 GitHub Issues 新建表单。表单仅预填 New7z/Windows 版本、进程架构、归档扩展名、错误文本和 HRESULT，并要求补充生成工具、Bandizip 结果及复现步骤。绝不自动附加压缩包、日志、完整路径或密码；错误文本可能包含本地路径，且 Issue 公开可见，打开表单后必须提醒用户检查并删除敏感信息。表单不会自动提交，由用户决定是否发布。

2026-11-17 批量与更新：主页「批量解压」和拖入多个归档共用 `MainWindow.BatchExtraction`，原生多选文件器一次最多 200 包；目标、智能解压和冲突策略沿用现有解压表单。长路径列表及结果内部滚动，每包独立排队、失败和取消可按原参数重试，最近一批保留逐包结果。替换文件须二次确认；密码验证成功后按归档路径加密记住，设置→密码管理可显示或删除。任务中心由 `QueueJob` / `ArchiveJob` 维护卡片，当前文件及速度行预留高度；真实字节进度由 `TransferTracker` 估算速度和剩余时间，只有文件计数时不显示字节速度。更新设置仍由 `MainWindow.Updates` 拥有：原生 ToggleSwitch 与 ComboBox 即时保存，失败回退并在共享 InfoBar 解释；间隔默认每天，可选 15 分钟、1 小时、6 小时或每周，多窗口共用 UTC 检查时间，手动检查立即执行。设置写入合并各窗口修改，安装和卸载须等待所有新版本任务释放共享活动锁。沿用 WinUI ThemeResource、共享 Button/Card/Dialog，不增加视觉 token。原生诊断验证控件与执行流程，不能替代桌面人工视觉、键盘和真机验收。

2026-11-16 单格式图标：独立安装版的格式 PNG 替换与恢复默认同时同步到 New7z 的 Explorer 关联图标，自定义优先于当前主题；主题切换、启动和关联修复沿用同一解析流程。原生设置卡片处理时禁用以防重复提交，保存失败恢复原值，同步失败通过共享 InfoBar 说明应用内已保存及修复入口。默认程序仍由 Windows 设置确认；Store 版说明系统图标由包提供。沿用现有 Button、ComboBox、32 DIP 预览及系统主题资源，不增加视觉 token。

2026-11-16 分卷压缩：主窗口与 Explorer 配置窗口复用 `VolumeSizeField`，使用原生 ComboBox、TextBox 和主题样式。默认「不分卷」，提供 10/100/500 MiB、1/2/4 GiB 及自定义；自定义输入出现于选中「自定义」之后，错误保留草稿并聚焦输入。7z/ZIP/TAR 可用，Zstandard/LZ4 禁用并解释范围。沿用现有滚动表单与固定底部操作，不增加颜色或字体 token。任务栏继续使用透明蓝色拉链；Store 与安装版 Shell 身份包补齐 targetsize 的 unplated/lightunplated 资源及 PRI，避免 Windows 自动绘制彩色底板。

2026-11-14 原生 Explorer 的「解压到同名文件夹 / 分别解压」统一替换为「智能解压 / Smart Extract」，设置页与快捷任务标题保持同名，菜单通过原生 tooltip 解释输出规则。包内只有一个顶层文件或文件夹时解压到源包所在目录，保留包内路径；多个顶层项目或空包使用同名文件夹。批量逐包判断，同名文件继续默认自动改名、保留两者。沿用现有原生命令、设置位、主题资源与任务组件。

2026-11-13 原生归档浏览器：名称、大小、压缩后大小、修改时间使用可聚焦的原生排序按钮，文件夹始终在前，未知元数据在后；排序保留选择。目录切换复用同一个虚拟化 ListView，关闭条目插入/移除过渡；搜索等待中文组合输入结束，非空输入合并 180 ms 内的更新。按用户要求，右侧改为常显的 240 DIP 整包属性栏，与左侧文件列表用 1 DIP 竖线分隔，移除「属性」按钮。栏内标题 16/600，辅助标签 12，数值 18/600，分别显示文件数量、原始大小、压缩后大小；文件名和数值可选择复制。统计不随选择、目录或搜索变化，压缩后大小为归档文件本身的实际字节数（包含头部，适用于固实压缩），打开或修改归档后重新计算。窄窗口仍保留右侧属性，左侧最小 680 DIP 的表格内部横向滚动，ListView 继续拥有纵向滚动。竖线消费 `DividerStrokeColorDefaultBrush`，辅助文字消费 `TextFillColorSecondaryBrush`，由 WinUI ThemeResource 跟随浅深及高对比主题，不另设配色。归档路径、搜索、排序仅保留在当前窗口，不写入共享 URL。

归档内容支持列表与网格两种原生 ListView 布局，模式和网格卡片尺寸写入用户设置。列表沿用虚拟化行、列排序与列宽拖动；网格以图片缩略图（读取失败时回退文件类型图标）、名称和大小为卡片内容，卡片左上角提供选择框，网格左上方提供全选。图片只为已实现的可见条目读取，缩略图缓存有界。列表/网格使用无文字图标按钮，置于目录搜索框前；按钮保留工具提示和可访问名称。使用 144–320 DIP 的键盘可调滑杆改变卡片尺寸。切换布局保留当前选择、搜索、目录、排序和右侧属性栏；滑杆只在网格模式显示。控件沿用 WinUI 与现有 ThemeResource，不增加独立视觉 token。

2026-11-26 网格模式在左侧属性栏之外的可用视口宽度内换行，不启用归档表格的横向滚动；列表模式继续使用内部横向滚动与最小表格宽度。避免 `ScrollViewer` 的无限宽测量让 `ItemsWrapGrid` 把所有卡片排成单行。

2026-11-26 网格缩略图区域不绘制装饰性底板，直接显示图片或文件类型图标；条目选择反馈继续使用原生状态。

2026-11-27 Windows 10 兼容资源管理器菜单将各个可用 New7z 命令作为一级项目注册，不再增加 New7z 父级子菜单。Windows 11 现代菜单沿用系统主菜单入口。2026-12-01 哈希命令从现代与兼容菜单中完全移除。

列表表头右键可以显示或隐藏压缩包条目元数据列。名称、大小、压缩后、修改时间默认显示；创建时间、访问时间、属性、加密、注释、CRC、算法、特征、主操作系统、版本、卷索引、偏移、文件夹数和文件数默认隐藏。可选元数据仅在列显示时向 7-Zip 请求，后续归档重载按当前可见列读取；格式不提供的值显示为短横线，仅目录显示其子文件夹和文件计数。右键菜单复用 `VisibleColumns` 用户设置和 WinUI 原生菜单，不添加独立样式。

文件类型图标由 `FileTypeIcons` 统一映射扩展名与特殊文件名，复用缓存的 48 px PNG ImageSource，以 24 DIP 显示；文件夹继续使用系统主题图标，未知类型回退文本文件图标。SVG 源及 MIT 声明保留在 `Assets/FileTypes/Source`，导入脚本为 `scripts/import-file-icons.cjs`。本轮不替换品牌、强调色、原生主题资源或系统关联图标。

共享任务卡片按任务 ID 复用，只更新文字和进度，任务文件在后台读取；当前文件行预留高度，进度更新不重建卡片。压缩与快捷任务共用 7z/ZIP/TAR/Zstandard/LZ4 选择，后两种明确标为单文件流，不提供密码，多个文件需先打包为 TAR。

系统集成设置沿用原生卡片、按钮与 InfoBar。菜单修复与关联注册均在原位反馈，按钮处理中保持原尺寸并禁用。默认应用的格式选择交给 Windows 设置；应用不绘制替代的系统选择器。

安装向导是独立的系统流程：复用 Inno Setup 的原生现代 Windows 11 控件与简体中文消息，主题跟随系统，保持目录选择→可选任务→安装→完成的顺序。只把安装位置、菜单和快捷方式作为用户决策，不在向导中暴露构建参数。现代菜单条件及兼容回退放在安装前说明中；不会代用户启用开发者模式或信任证书。用户数据保留、卸载与覆盖安装属于同一安装器责任边界，来源见 `docs/安装包发布.md`。

原生系统图标来自 `图标/logo.png`，由 `scripts/build-icons.ps1` 转为七种尺寸的 `Assets/New7z.ico`；App EXE、Shell DLL、启动器嵌入同一资源，窗口通过共享 `WindowAppearance` 设置。`ShellTaskWindow` 的进度、输入、密码、InfoBar 和 ContentDialog 使用 WinUI 原生组件与 ThemeResource，同主程序保持语义与主题一致，不增加独立调色板。小窗口默认保留完成结果与「打开文件夹」，也可在设置中选择成功后自动关闭；错误与取消始终保留结果供查看，取消需确认且等待引擎安全退出。

原生设置页的系统集成区由 `MainWindow.Settings.cs` 维护：右键菜单总开关、九项命令勾选共用一个「应用菜单设置」提交；未修改时按钮禁用，保存失败保留草稿并显示 InfoBar。设置页采用分类入口（常规、压缩、右键菜单、外观与图标、文件关联、关于），进入分类后顶部返回，分类内只保留该领域的卡片。弹窗关闭策略和 Windows 11 24H2+「压缩到」菜单开关均即时保存，失败回退已保存值并显示 InfoBar。Windows 菜单开关只修改当前用户的 Shell 扩展屏蔽项，保存前备份原始值，关闭开关或卸载时按原值恢复；不触碰其他压缩菜单命令。应用需通知资源管理器刷新，并告知用户必要时重启资源管理器。

共享原型模块位于 `prototype/app.js`：`render` 导航；`archiveTable` 表格；`showDialog` 模态；`notify` 提示；`addTask` 任务状态机；`setTheme` 主题适配。控件统一用按钮、输入、标签和原生 select，不自造列表框。

`prototype/preview.js` 复用 `showDialog` 提供图片与纯文本只读预览，窗口最大宽度 1120 px；图像画布使用 background 层，文本使用 surface 层与 mono 字体。行号用 muted，查找高亮使用 selected + primary 描边。顶部位置/切换/缩放与底部关闭保持稳定，内容自身滚动；首尾切换禁用，不跨越当前目录。样式位于 styles.css，继续消费既有语义 token，不引入独立配色。

原生预览由 `MainWindow.Preview.cs` 维护独立的 owner 窗口，归属当前主窗口；双击事件完成后排队打开一次，不使用定时置顶或重复抢焦点。首个条目的控件显隐和加载状态在窗口激活前配置完成，查找提示与底部元数据预留高度。文本预览复用同一个只读 TextBox：查找只更新匹配选择，换行只更新布局属性；不因输入重建控件或重读归档。关闭窗口立即取消当前读取并丢弃过期结果。

`prototype/context-menu.js` 是菜单定义与浮层的共享 owner，`context-menu-app.js` 连接原型选择与已有操作，场景图在 `context-menu-design.html`。短暂菜单使用 surface、border、hover、muted、既有浮层阴影，默认宽 284 px、行高至少 38 px，具备浅深/高对比降级。原生交付改用 WinUI flyout，不照搬 HTML 层。菜单行为及 Shell 作用域见 [右键菜单设计](docs/右键菜单设计.md)。

按钮 hover 加深/背景、active 减弱、focus-visible 双像素强调轮廓；disabled 不响应。一个任务区域一个主按钮。输入在焦点时强调边框，错误文字直接关联字段。密码掩码与显示切换统一使用可访问名称。加载使用文字和不定进度，不画假骨架。空/无结果有下一步，错误保留上下文。

搜索清除按钮与输入为同一组件；中文组合输入期间不筛选。模态使用原生 `<dialog>` 的焦点隔离和 Escape，关闭后恢复触发器焦点。表格是语义 table，排序按钮配 aria-sort，选择用 checkbox，不把只读数据伪装成 spreadsheet grid。

工具图标是内联 SVG 线稿 18–20 px；文件图标是代码原生 SVG 轮廓，格式文本仍可辨识。提供的 Logo 使用去背景版本；格式图标合集已导出为 `Assets/Formats` 下的透明 PNG/ICO，供文件关联与格式展示使用。图标替换按逻辑 ID，缺失可回退，具体范围见功能设计 §6。

动效 120–180 ms，任务进度演示单独标明；reduced-motion 关闭过渡。共享通知在稳定位置显示，live region 宣告；错误不依赖通知存活时间。字节单位示例采用 MB/GB，正式实现应在设置中统一十进制或二进制并准确标注。

全局滚动条使用 `--scroll-thumb/track/hover/active`，标准属性与 WebKit 回退均实现；新滚动区自动继承。强制颜色模式回到系统色。长表格拥有自己的横向滚动，长表单拥有模态内部滚动。

## Do's and Don'ts

- 保持命令、路径、列表、属性四层清晰；同一操作跨页面保持同名与同结果。
- 真实能力才可用，模拟与后续规划都显式说明。
- 使用现有品牌素材，同时保留清晰文字和回退图标。
- 不将格式图标等同引擎支持，不承诺实时修改已签名程序图标。
- 不自动覆盖或删除源文件，不用持续装饰动画吸引注意。
