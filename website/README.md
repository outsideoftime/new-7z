# New7z 官网

New7z（新 7z）的单页官网，纯静态 HTML / CSS / JavaScript，没有构建步骤，也没有外部依赖。
默认简体中文，可切换 English；深色 / 浅色主题跟随系统并可手动切换。

## 本地预览

直接双击 `index.html` 即可。也可以起一个静态服务器：

```bash
npx serve website
```

或：

```bash
python -m http.server 8080 --directory website
```

## 结构

```
website/
  index.html     页面结构与中文文案（English 文案写在 data-en 属性里）
  styles.css     设计 token、布局与明暗主题
  site.js        主题、语言、右侧章节导航、预览分栏、FAQ 手风琴
  assets/
    logo.png     品牌图标（来源：图标/logo.png）
    formats/     8 个归档格式图标（来源：src/New7z.App/Assets/Formats）
    filetypes/   42 个文件类型图标（来源：src/New7z.App/Assets/FileTypes）
    shots/       真实应用截图，按 语言/主题 分组（来源：artifacts/store-assets/screenshots）
```

## 文案与语言

- 中文是页面默认内容，直接写在 HTML 里，便于无 JS 时阅读和搜索引擎抓取。
- 英文写在对应元素的 `data-en` 属性上，`site.js` 在切换语言时替换文本；切回中文时从加载时缓存的原文恢复。
- 语言与主题分别保存在 `localStorage` 的 `new7z-lang` 与 `new7z-theme`。`?lang=en` 可直接以英文打开。
- 截图会随语言和主题切换：`assets/shots/<zh|en>/<dark|light>/<home|archive|settings>.png`。

## 内容口径

- 版本、体积、文件名与 README / `docs/安装包发布.md` 一致：1.0.5、23.63 MiB、安装后 77.80 MiB（243 个文件）。
- 页面上的截图、格式图标、文件类型图标都来自本仓库，没有绘制替代品。
- 资源管理器右键菜单是按产品菜单项绘制的示意图（DOM 实现），页面内已标注「示意图 · 实际菜单由 Windows 绘制」。
- 压缩包预览分栏同样是示意，示例内容取自本仓库（README 片段与 `MainWindow.Preview.cs` 代码）。

## 发布新版本时

在 `website/index.html` 里搜索并替换：

- `1.0.5`：导航按钮、下载区标题、规格、页脚版本号
- `23.63 MiB`、`77.80 MiB`、`243`：安装包与安装后体积
- 截图若有更新，覆盖 `assets/shots/` 下对应文件

## 部署

任意静态托管都可以，把 `website/` 目录作为站点根目录上传即可。

- **GitHub Pages**：仓库 Settings → Pages → Source 选择分支与 `/website` 目录（或把 `website/` 发布到 `gh-pages` 分支）。
- **Gitee Pages**：在 Gitee 仓库启用 Pages，部署目录指向 `website/`。
- 站点不使用 Cookies、分析脚本或第三方字体，只引用 GitHub / Gitee 的发布与文档链接。

## 检查

页面在 Chromium 下用 axe-core 做过 WCAG 2 A/AA 扫描（深色、浅色、移动端），无对比度与语义告警；桌面与 390 px 宽度均无横向滚动。
