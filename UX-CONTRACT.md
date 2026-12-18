# New7z UX Contract

2026-11-13 原生应用补充（实现与证据：[稳定性与安全加固](docs/稳定性与安全加固.md)）：归档列表由 `MainWindow.ArchiveView.cs` 与 `ArchiveSorting` 管理排序、过滤、选择恢复和属性；采用 WinUI 虚拟化 ListView 内部滚动，搜索与路径属于当前窗口内的临时状态。当前目录切换保留排序，排序保留仍可见的选择，过滤后的选择仅覆盖可见结果。按用户要求，右侧常显整包属性，通过竖线与文件列表隔开，不再提供「属性」按钮；条目级属性改为列表右键菜单中的「属性」，用只读对话框显示。文件数量和原始大小汇总整包文件，压缩后大小读取归档文件实际字节数；选择、目录和搜索不改变统计。属性栏可纵向滚动并复制完整值，窄窗口通过左侧表格横向滚动保留全部列和右侧属性。任务更新复用卡片，后台读取共享状态，不因进度改变内容层级。文件图标映射由 `FileTypeIcons` 独占，配色与尺寸见 DESIGN.md。原型继续使用示例数据，原生诊断与原型浏览器测试分别提供证据。

归档浏览器允许切换列表和网格布局；图标切换按钮紧邻搜索框前方，并提供可访问名称和工具提示。模式与 144–320 DIP 网格卡片尺寸由 `UserSettings` 持久化，尺寸滑杆只在网格模式出现且支持键盘调整。网格选择框位于卡片左上角，全选控件位于网格内容左上方；图片缩略图只为虚拟化视口中的可见条目加载，并限制缓存数量，读取失败时显示文件类型图标。切换模式不清除当前目录、过滤、排序或选择；列表列排序与调整宽度仅在列表模式可见，右侧整包属性保持显示。

列表表头右键可开关元数据列，名称、大小、压缩后和修改时间为默认显示的原有列；创建/访问时间、属性、加密、注释、CRC、算法、特征、主操作系统、版本、卷索引、偏移、文件夹数和文件数默认关闭。7-Zip 未提供的字段显示为「—」，子文件夹/文件数量只对目录行显示。

主窗口首次激活前应用最终尺寸和位置，并在导航栏首次布局前恢复展开状态。内容区使用稳定的 XAML 边距，不依据导航栏过渡中的测量值延迟改写边距。归档列表在挂入页面前完成视图模板和数据源设置；隐藏的元数据字段不随基础目录读取，首次显示对应列时才向引擎请求，后续重载按当前可见列请求。

首轮设计候选，2026-11-03。范围：本地交互原型，不连接压缩引擎。用户任务以 [功能设计](docs/功能设计.md) 为提案来源，已存在能力以 SDK 目录与 `7zr.exe i` 为证据。

范围说明：当前已有真实 WinUI 原生工程，其实现边界见 `docs/工程说明.md`。下表的 JavaScript owner 与模拟任务行为专指 HTML 设计原型；2026-11-04 已另行实现并注册 Windows 11 Explorer 现代菜单，原生 owner 为 `native/New7z.Shell.cpp`、`ShellRequest.cs` 与 `ShellTaskWindow`。

## Product context

简体中文 `zh-CN`；日期按用户本地系统显示，原型固定示例日期为 2026-11-03，时区 Asia/Shanghai。桌面工具语域，文件、扩展名、命令原文保留。可访问性目标 WCAG 2.2 AA；本轮只报告实际自动化与键盘验证，不宣称已通过全部标准认证。

## Business-context sources

| 范围 | 来源 | 性质 |
|---|---|---|
| 产品/平台/图标替换 | 当前用户要求；docs/功能设计.md | 用户 brief / 候选设计 |
| 格式能力 | 7zSdk/DOC/lzma-sdk.txt；7zr.exe i | 本地技术证据 |
| 覆盖/取消/输出安全 | docs/功能设计.md §5 | 待产品评审的流程提案，原型不产生真实写入 |
| 权限 | 本地操作系统权限；本轮不访问注册表 | 系统约束 |
| 账户、计费、云端权限 | 不适用 | 本地工具，无外部服务 |
| 隐私 | docs/功能设计.md §5–7；当前用户明确要求记住压缩包密码 | 原生客户端使用 DPAPI 当前用户保护的独立密码库；不写入普通设置、任务记录或 URL |

## Visual contract

视觉依据 `DESIGN.md`。浅色规范映射到 `prototype/tokens.css`；深色补充 token 由该 CSS 独占定义。共享样式在 `styles.css`，组件行为在 `app.js`。主题系统/浅/深；原生高对比遵守系统色。

## Canonical UI Map

| Capability | Canonical owner | Source of truth | Allowed variants | Verification |
|---|---|---|---|---|
| Native Batch Extraction | MainWindow.BatchExtraction / QueueJob | 当前用户要求 / DESIGN.md | 主页与多包拖入；最多 200 包；逐包密码、独立任务及最近一批结果；失败/取消按原参数重试 | --verify-ui BatchExtraction / TaskRetry |
| Native Transfer Progress | NativeArchiveEngine / TransferTracker / ArchiveJob | DESIGN.md | 提取字节进度、速度与剩余时间；计数进度不展示字节速度；卡片行高稳定 | StaleEntryTests / New7z.Settings.Tests |
| Native Task Retention | MainWindow.CompleteJob / SharedTaskStore / MainWindow.ClearEndedTasksAsync | 当前用户要求 / 本文件 | 成功后自动移除、不保留历史；失败与取消保留；读取时清理旧成功快照；任务中心「清空已完成任务」常驻，仅在存在失败/取消记录时可用，移除失败/取消记录并保留运行中/等待中的任务 | New7z.TaskStore.Tests / --verify-ui Tasks |
| Native Split Volumes | VolumeSizeField / ArchiveVolumes / ArchiveEngine | 本文件 / DESIGN.md | 主窗口与 Shell 压缩表单共享预设、自定义与校验；7z/ZIP/TAR；默认不分卷；MiB/GiB 为二进制；自定义至少 1 MiB | VolumeTests / --verify-ui Volumes / test-icons.ps1 |
| Native Archive Properties | MainWindow.ArchiveView.CreateArchivePropertiesPanel | 本文件 / DESIGN.md | 右侧常显整包统计（200 DIP）；独立纵向滚动；ListView 纵向与表格横向滚动；表头分隔线可拖动调整大小/压缩后/修改时间列宽，行在松手后同步；ZIP/RAR 备注有则显示并可选中复制；条目级属性在列表右键菜单 | --verify-ui：选择/目录/搜索统计不变、真实包大小、无属性按钮（条目属性在右键菜单）、900 DIP 布局、ArchiveComment；列宽拖动为人工鼠标验证 |
| Native Preview | MainWindow.Preview.ShowPreviewAsync | 本文件 / DESIGN.md | 主窗口所属的独立图片/文本只读窗口；一次激活；加载取消与控件复用 | --verify-ui：文本/图片、重复打开、查找/换行布局稳定、读取中关闭 |
| Table Selection | app.js archiveTable / selection Set | 本文件 | 当前可见目录 | browser-check.cjs |
| Select/Listbox | native select | DESIGN.md | native，接受操作系统弹层 | browser-check.cjs |
| Form | app.js showDialog / validateName | 本文件 | 压缩 / 解压 | browser-check.cjs |
| Scrollbar | styles.css 全局规则 | DESIGN.md / tokens.css | table 横向、dialog 纵向 | 浏览器检查 |
| Toast | app.js notify | 本文件 | info / success / error | live region 检查 |
| CRUD | app.js render / addTask / icon input | 本文件 | 内存创建任务、取消确认、替换会话图标 | browser-check.cjs |
| Context Menu | context-menu.js / context-menu-app.js | docs/右键菜单设计.md | 应用内条目/多选/空白原型；Shell 场景设计 | context-menu-check.cjs |
| Explorer Context Menu | native/New7z.Shell.cpp / ShellRequest.cs | docs/右键菜单设计.md | Windows 11 现代 New7z 菜单；Windows 10 兼容菜单将可用命令直接列为一级项；按归档/普通文件/文件夹/多选筛选 | test-shell.ps1 / docs/Explorer右键验收.md |
| Shell Task | ShellTaskWindow / ArchiveEngine | 本文件 | 独立快捷任务窗口；原生输入/下拉/密码/进度/结果 | test-shell.ps1 / 原生窗口检查 |
| Smart Extract | SmartExtraction / ShellTaskWindow.ProcessArchiveAsync | 当前用户要求 / 本文件 | 替换原同名文件夹命令；单个顶层项目输出到源包目录，多个顶层项目或空包用同名目录；逐包判断 | SmartExtractionTests / test-shell.ps1 / test-shell-preferences.ps1 |
| Windows Icon | WindowAppearance / build-icons.ps1 | DESIGN.md | 主程序/小窗口/EXE/Explorer 菜单 | test-icons.ps1 |
| Explorer Settings | MainWindow.Settings / ExplorerPreferencesStore | 本文件 | ToggleSwitch 总开关/CheckBox 命令/ComboBox 关闭方式 | test-shell-preferences.ps1 / test-popup-close.ps1 / Core integration |
| Windows Compression Menu Setting | MainWindow.Settings / WindowsCompressMenuSettingsStore | 本文件 | 当前用户、Windows 11 24H2+「压缩到」菜单开关；保存前备份、恢复原注册表值 | test.ps1 隔离注册表键 15 项 + 安装脚本恢复 7 项；真实 Explorer 菜单待验收 |
| Windows Integration | MainWindow.Integration / installer/Integrate-Shell.ps1 | docs/安装包发布.md | 注册修复按钮；Windows 默认应用选择器由系统拥有 | test-installer.ps1 / published UI diagnostic |
| Archive Editing | MainWindow.ShowArchive / ArchiveEngine.ModifyAsync | 本文件 | 仅 7z/ZIP 添加、删除与同名替换；临时文件成功后替换原包 | tests/New7z.Integration |
| Archive File Copy | MainWindow.CopySelectedAsync / ArchiveEngine.ResolveOutputs / SetClipboardFilesAsync | 本文件 / docs/右键菜单设计.md | 主命令栏「复制选中」、列表右键「复制」与 Ctrl+C；选中条目解压到 `%TEMP%\New7z-copy-*` 后以 CF_HDROP 写入剪贴板供资源管理器粘贴；按可见行顺序；文件夹按根条目整体复制；不支持链接条目；临时副本 7 天后随启动清理。右键「复制文件名 / 复制包内路径」只写文本剪贴板，每行一项，包内路径带 `包名!/` 前缀 | CopyPlanTests / --verify-ui ArchiveContextMenu, ArchiveCopyCommand / --verify-copy |
| Run Installer In Archive | MainWindow.RunEntryAsync / IsInstallerEntry | 本文件 / docs/操作说明.md | 双击 exe/msi/msix/appx/msu 条目先确认，再解压到 `%TEMP%\New7z-run-*` 并 ShellExecute 启动；失败或拒绝时清理；启动时清理两天前的残留；文件夹与链接条目排除 | --verify-ui InstallerRun |
| Drag Extraction | MainWindow.FileListDragItemsStarting / ArchiveEngine.CreateDragData / native DragDataObject | 本文件 | WinUI 负责手势、选择与鼠标反馈；IDataObjectProvider 接入原生延迟数据；按住鼠标悬停不解压，释放后准备真实 CF_HDROP 条目，由系统复制/移动临时文件；准备阶段显示可取消进度；释放后的临时副本不按计时删除，下次启动清理超过两天的残留 | test-drag-extraction.ps1 / --verify-drag-ui / 真实鼠标验证 / 下次启动清理 |
| App Update | MainWindow.Updates / UpdateChecker / UserSettings / ArchiveActivity | docs/安装包发布.md | 启动及运行时按间隔检查；默认每天；多窗口共享时间；手动立即；超时回退；SHA-256 校验、确认后安装；任务期间拒绝安装卸载 | New7z.Settings.Tests / --verify-ui UpdateInterval / test-installer.ps1 |

Date 不适用：只读示例日期，无日期输入控件。引擎 API、登录、远程请求、真实磁盘修改本轮不适用。

## Component behavior

2026-11-16 任务保留策略（当前用户要求）：原生任务中心在任务成功完成后自动移除卡片，不保留成功历史；主窗口队列与拖动解压共用 `MainWindow.CompleteJob`，Explorer 快捷任务由 `SharedTaskStore` 按写入顺序删除成功快照，并在读取时清理旧版中英文成功记录。100% 进度本身不代表完成，失败与取消记录仍可查看。任务全部移除后显示空状态；成功提示和 Shell 小窗口结果页沿用现有行为。

2026-11-23 清空任务（当前用户要求）：任务中心标题右侧提供「清空任务」，确认后移除失败与取消的任务，运行中和等待中的任务不受影响，已生成文件不删除；同时清理最近一批的逐包结果。设置新增「任务历史」开关，默认保留；关闭后失败与取消记录立即移除，`SharedTaskStore` 在写入与读取时丢弃结束快照。成功任务仍不保留。

2026-11-23 任务历史设置移至常规（当前用户要求）：设置 → 常规页新增「任务历史」卡片，位于主题之后、应用更新之前；右键菜单页不再显示该卡片，设置入口页的类别描述同步调整。

2026-11-23 最近使用开关（当前用户要求）：设置 → 常规新增「最近使用」开关，默认开启；关闭后主页不渲染最近使用列表，打开压缩包也不再写入最近记录，已有记录保留；重新开启后恢复显示与记录。

2026-11-23 主页精简（当前用户要求）：主页拖放卡片只保留标题和「选择文件 / 选择文件夹」，不再显示「压缩包可查看内容，普通文件可打包为 7z、ZIP 或 TAR。无需另装 7-Zip。」说明。资源管理器菜单默认仍为除「哈希值」外的全部命令。

2026-11-23 移除任务历史开关（当前用户要求）：设置 → 常规删除「任务历史」卡片和 `KeepTaskHistory` 设置项，失败与取消的记录默认始终保留；任务中心右上角「清空已完成任务」常驻，存在失败/取消记录时可用，确认后移除这些记录并保留运行中/等待中的任务，已生成文件不删除；同时清理最近一批的逐包结果。成功任务仍自动移除、不保留。

原生图片/文本预览统一由 `MainWindow.Preview.cs` 打开独立的主窗口所属窗口；每次打开只激活一次，不以延时循环抢焦点。双击由 ListView 完成手势和选择后排队处理；重复打开请求共用当前会话。首次显示前确定控件显隐与加载状态；查找/换行保留同一文本控件，匹配提示不挤压内容区。关闭立即使异步读取失效并请求取消。原生 `--verify-ui` 分别检查文本、图片、重复请求、查找/换行实例和高度稳定性、关闭释放；不等同于当前桌面逐帧视觉验收。

原生设置页的菜单修复和文件关联注册复用 Button、Card 与 InfoBar，处理中禁用触发按钮，完成后恢复；错误就地显示且可重试。文件关联注册只加入 Capabilities、RegisteredApplications 和 OpenWithProgids，不修改 UserChoice；「选择默认应用」打开系统拥有的 Windows 设置页面，由用户确认格式。两项注册动作通过同一个系统集成脚本执行。文件关联页的「双击压缩包」选择即保存，默认打开压缩包，可选智能解压；只改资源管理器双击已关联压缩包的启动分流，右键「用 New7z 打开」和应用内打开不变。替换单个格式图标并同步成功后，若该扩展名的默认程序不是 New7z（UserChoice 优先，其次用户与机器类注册），InfoBar 说明资源管理器仍会显示其他程序的图标，并提供「设置默认应用」按钮跳转同一个系统页面；检测只读注册表，不写入关联。

设置页采用分类入口：首页列出「常规 / 压缩 / 右键菜单 / 外观与图标 / 文件关联 / 关于」，点击进入单一领域的详情页，左上角返回入口；从其他页面重新进入设置或切换页面时回到入口，切换语言或主题后就地重绘当前分类。分类页只承载该领域的卡片，避免设置内容增长后形成超长单页。

按钮原生语义，hover/focus/pressed/disabled 统一；输入均有 label。select 使用原生控件，不改变弹出层归属。密码默认隐藏；密码提示不写 URL、日志、普通设置或任务记录。原生客户端在压缩包密码验证成功后按完整路径自动记住，密码与路径均存入 DPAPI 当前用户加密的独立文件；设置→密码管理默认遮蔽密码，用户可逐条显示或删除。Web 原型不持久化密码。搜索即时本地筛选，输入法组合期间暂停，非空有清除按钮。表单 novalidate，自有校验、第一错误聚焦；字段错误以 aria-invalid / aria-describedby 关联。

## Dataset navigation

原型仅有限示例条目全量展示，不暗示大规模性能。正式大归档用虚拟化/增量枚举，状态计数真实。筛选/进入目录时清空选择，排序保留按 ID 选择。搜索、选择、路径为当前会话内存，不写 URL，以免泄露文件名；导航回来保留当前包状态。最近记录清空仅影响示例历史。

## Flow ledger

| 操作 | 触发 | 处理中 | 成功去向 | 反馈 | 失败恢复 | 焦点 | 来源 |
|---|---|---|---|---|---|---|---|
| 打开 | 主页打开/最近项 | 原型直接进入示例 | 压缩包 | 显示名称与根路径 | 演示失败可重试 | 页面标题 | 功能设计 §5.1 |
| 新建 | 新建压缩 | 提交去重 | 任务中心 | 模拟任务行 | 保留错误字段 | 第一错误/任务标题 | §5.2 |
| 解压 | 解压按钮 | 提交去重 | 任务中心 | 模拟进度 | 保留配置 | 同上 | §5.3 |
| 取消任务 | 任务取消 | 模态确认 | 任务中心 | 已取消 | 返回保留运行 | 任务按钮 | §5.4 |
| 替换图标 | 图片选择器 | 解码校验 | 保持设置 | 会话内应用 | 显示原因，保留旧图 | 导入按钮 | §6 |
| 恢复默认 | 恢复按钮 | 即时、可再次导入 | 保持设置 | 默认图标 | 不适用 | 原按钮 | §6 |
| 清空最近 | 清空按钮 | 确认 | 保持主页 | 空列表 | 返回保留 | 打开入口 | §5.1 |
| 预览 | 文件名 / 单选预览 / 属性入口 | 有界加载，取消旧结果 | 只读共享模态 | 图片/文本与元数据 | 原位重试/解压单个文件 | 关闭回到触发器 | §5.1a / 用户补充要求 |

## Navigation and responsive behavior

四个导航保留，更新 document.title；主内容标题接收程序化焦点。980 px 收起导航标签，640 px 转顶部横排。表格内部横向滚动，属性下移，弹窗内部纵向滚动，不把设置长表单裁切。长文件名可换行，路径有完整可读值。

## Overlays and feedback

统一 `<dialog>` / showModal；背景隔离由浏览器维护，Tab 限制、Escape 关闭与焦点恢复。严重操作初始焦点落在「返回」。取消任务、清空最近确认写清对象与后果；原型不模拟未授权真实删除。压缩/解压表单取消会保留本次草稿，再次打开仍可编辑；草稿仅内存，刷新清除，密码不进入草稿。主题自动应用，无待保存设置。

原生应用解压失败反馈先展示将收集的数据和公开可见性，再由用户确认打开 GitHub Issues 新建表单。只预填应用/Windows 版本、架构、归档扩展名和错误文本/HRESULT；不附加归档、日志、完整路径或密码。Issue 公开可见，错误文本可能带本机路径，打开表单后提示用户检查并删除敏感信息；用户补充压缩包生成工具、Bandizip 结果和复现步骤，只有用户在 GitHub 点击提交后才会发布。

图片/文本预览由 `preview.js openPreview` 拥有，复用 showDialog；大小/编码为 native select，接受平台弹层。图片与文本限当前可见目录切换，保留原表格筛选排序与选择。读取通过 sequence 标记丢弃过期结果，关闭也使旧读取失效。预览采用固定内容区，加载/错误/成功不推动底部操作。用户文本通过 esc 后显示，查找用字面量匹配，不当 HTML 执行。文字查找有组合输入保护与清空；清空恢复输入焦点。大小限制与真实临时缓存的产品规则引用功能设计 §5.1a。

共享状态提示 aria-live polite、稳定右下、不遮主要操作。必须处理的问题保留为页面/字段错误。modal z=100，toast z=110；native top layer 仍由浏览器管理。

原型右键菜单使用 native popover 非模态 top layer 和共享键盘行为；命令执行前关闭。单项右键更新选择，多选内右键保留集合，空白清空；排序和复制按当前可见行顺序。Shift+F10、菜单键和可见「更多」是等效入口。Escape 恢复触发控件，外部点击关闭不抢焦点；滚动/resize 关闭。只接管归档列表，文本输入仍保留浏览器文字菜单。HTML 场景页不执行磁盘或注册表操作；实际 Explorer 扩展由系统绘制菜单，并通过受控 JSON 请求触发真实任务，默认冲突保留两者。

## Async and resilience

2026-11-14 智能解压：沿用 `extract-named` 请求与 `ExtractNamed=2` 持久化设置位。归档列表读取成功且完成密码询问后，`SmartExtraction` 按 Windows 不区分大小写的顶层名称判断结构，包含没有显式目录条目的隐式文件夹；只有一个顶层项目时输出到源包目录，多个顶层项目或空包输出到预分配的同名目录，保留全部包内路径。批量逐包判断，多顶层包继续使用原有唯一目录分配；同名文件自动改名，安全预检与取消逻辑复用引擎。单包确定输出目录后更新任务路径与「打开文件夹」目标；批量结果打开首个源包所在目录。「解压到…」「解压到当前文件夹」与主窗口手动选目录流程维持各自规则。

设置 → 常规中的「完整解压后将原压缩包移到回收站」默认关闭，适用于全部解压、批量解压和资源管理器整包解压。失败、取消、密码错误、跳过条目、分卷或选中条目解压都会保留原包。资源管理器中的批量任务在整批解压结束后再移入回收站，整批失败时保留所有原包供重试。系统无法回收时显示提示并保留原包。

原生 Explorer 任务变体：启动分流在任何主窗口创建之前完成。设置→执行→完成/失败/取消由同一无系统标题栏小窗口承载，默认手动关闭，提供打开文件夹与关闭；Escape 与底部关闭等效。配置窗口按表单内容调整高度，底部操作栏保持固定；内容超出工作区时内部滚动。可在设置中选择成功后自动关闭，任务完成时读取当前策略；失败、取消、设置读取异常时保留结果。执行中要求确认取消，等待回调停止后才允许退出；错误保留原因，重试快捷打包重新选择唯一输出名，配置任务返回原输入表单。批量解压按包串行，分配输出名时预留目录名避免同批重名，密码分别询问且不缓存到其他包。小窗口使用原生 ComboBox、PasswordBox、ContentDialog、InfoBar，与主程序保持主题与冲突默认值一致。

密码管理：主窗口与资源管理器任务都先尝试当前用户密码库中的对应路径密码；验证成功后更新该归档条目。失败密码从库中移除并重新询问。新建加密归档成功后也保存其输出路径与密码。设置→密码管理按文件名和路径列出条目，密码默认遮蔽，显示/隐藏单条密码，删除前确认；移动或重命名归档后按新路径重新输入。

2026-12-01 哈希菜单移除（当前用户要求）：Windows 11 顶层菜单不支持子命令再嵌套，三级哈希菜单显示为空框；「哈希值」命令与设置中的勾选项一并移除，哈希计算窗口不再有资源管理器入口。设置中的菜单总开关与命令勾选为表单草稿，通过「应用菜单设置」一起保存，菜单开启时至少勾选一项。总开关关闭时保留命令选择，重新开启可沿用；没有当前文件类型适用命令时隐藏空的 New7z 根菜单。原生 DLL 每次读取配置，不需重载 DLL；部分 Explorer 窗口缓存仍可能需要重新打开。当前用户设置保存在 `HKCU\Software\New7z\Explorer`。弹窗关闭方式与 Windows 11 24H2+「压缩到」菜单开关选择即保存，失败回退并说明原因。隐藏系统菜单时只屏蔽当前用户的 Windows 压缩命令 CLSID，备份并恢复其原有注册表值；重启 Explorer 后仍会生效。默认菜单开启、除哈希值外的全部命令、手动关闭，不隐藏 Windows 菜单。压缩包列表默认只显示名称；表头右键可打开大小、压缩后和修改时间，选择会保存，名称不能关闭。

本轮 addTask 每次触发创建一个内存任务，模拟 0–100% 明确标识。切换页面不清定时器，重复提交通过关闭弹窗与提交锁限制。暂停只暂停模拟计时；不表达真实引擎能力。错误示例可重试，取消需确认。实际引擎准备/运行/输入/结束协议见功能设计；无服务器、网络请求、会话过期或远程写入。

## Validation

输出名不能为空，拒绝 Windows 保留字符、保留设备名、尾部点/空格；目标目录非空。原生客户端密码库只保存成功验证的非空密码，不进入普通设置或历史，并由 DPAPI 当前用户范围保护；Web 原型不写持久存储。图标仅 PNG/ICO（≤10 MB），最大解码尺寸 4096；错误就地关联，当前有效图标不变。URL.createObjectURL 仅用于受控图片解码，不执行内容，替换后释放旧 URL。

## Permission and clipboard

原型不读写任意路径、不注册关联；目录输入只是示例文本。文件图标选择由用户显式选择；不会上传。不提供未实现的剪贴板或系统操作按钮。

## Verification

静态：node --check；designmd lint；premium audit strict。浏览器：主页→浏览→目录/搜索/选择→压缩校验→模拟任务→取消/重试；解压冲突；浅深主题；图标有效/无效导入与恢复；模态 Escape/Tab；窄视口；减少动态效果。实际证据写入 docs/验证记录.md，原生材质、引擎与 Windows 辅助功能需正式实现后验收。
