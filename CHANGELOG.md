# Changelog

## 0.2.23

### 中文

- 恢复 Linux DEB/RPM 安装包的应用内更新、校验、安装和重启流程。

### English

- Restore verified in-app updates, installation and restart for Linux DEB/RPM packages.

## 0.2.22

### 中文

- 修复检查更新窗口在检查、已是最新版本、下载、解压和安装确认之间切换时的拉伸变形，保持固定尺寸；镜像编辑和新版本提示按需调整窗口。

### English

- Keep the update dialog size stable between checking, up-to-date, downloading, extracting and ready-to-install states. Resize only for release details and mirror editing.

## 0.2.21

### 中文

- 优化 Linux 字体显示：界面默认使用内置 `Inter` 并按 `Noto Sans CJK SC` 等顺序回退中文字体，等宽字体默认使用 `DejaVu Sans Mono, Noto Sans Mono CJK SC, monospace`，并切换样式为动态资源引用确保 Linux 生效。

---

### English

- Improved Linux font rendering: default UI font now uses bundled `Inter` with `Noto Sans CJK SC` CJK fallback chain, default monospace font uses `DejaVu Sans Mono, Noto Sans Mono CJK SC, monospace`, and styles use `DynamicResource` so Linux overrides take effect consistently.

## 0.2.20

### 中文

- 统一设置和检查更新界面中镜像地址输入框的样式，去除底部强调色横线，使用与应用主题一致的圆角边框及完整的聚焦反馈。
- 将更新流程统一为检查、版本说明、下载、解压和安装确认，新增可取消的独立更新窗口及自动下载、跳过版本选项。

### English

- Match the mirror address input in Settings and the update interface to the application theme, with rounded borders and a full focus outline instead of the Fluent bottom accent line.
- Align the updater with the check, release notes, download, extraction and explicit install/restart stages. Add a dedicated update window with cancellation, automatic downloads and version skipping.

## 0.2.19

### 中文

- 设置和检查更新界面新增下载源及自定义 HTTPS 镜像配置，留空恢复自动选择。
- 国内自动镜像顺序调整为 githubproxy.cc、gh-proxy.com、ghfast.top，再回退 GitHub。自定义镜像优先使用，失败直接回退 GitHub，继续执行官方 SHA-256 校验。

### English

- Add a persistent custom HTTPS mirror option in Settings and the update interface. Save a blank address to restore automatic selection.
- Try githubproxy.cc, gh-proxy.com, ghfast.top and GitHub in that order on mainland China. A custom mirror takes priority worldwide and falls back directly to GitHub. Official SHA-256 verification remains required for mirrored downloads.

## 0.2.18

### 中文

- 应用更新下载优化：仅对带官方 SHA-256 摘要的本仓库 GitHub Release 安装包，在下载前通过 `https://ipinfo.io/country`（2 秒超时，不保存 IP）检测出口地区；仅中国大陆（`CN`）依次尝试 `https://githubproxy.cc/`、`https://ghfast.top/` 与官方源，其他地区、检测失败或无有效摘要时直连官方。遇到超时、网络错误、长度或 SHA-256 不匹配自动回退，取消操作立即停止，校验通过后再替换安装并清理临时文件。

---

### English

- Update download optimization: for this repository's public GitHub Release packages with a valid official SHA-256 digest, probe egress country via `https://ipinfo.io/country` (2s timeout, no IP stored). Only mainland China (`CN`) tries `https://githubproxy.cc/`, `https://ghfast.top/`, and then the official URL; all other regions, failed probes, or missing digests go straight to GitHub. Automatically falls back on timeout, network error, length mismatch, or SHA-256 mismatch, stops immediately on cancellation, cleans up temporary files, and only hands verified downloads to the updater.

## 0.2.17

### 中文

- 对齐保存、发送、更多、HTTP 方法与环境选择器下拉菜单到对应按钮边缘，并增加垂直间距。
- 修复所有带行号代码块（`CodeInput` 及圆角容器内的 `CodeViewer`）左上与左下圆角被行号栏直角遮挡的问题。

---

### English

- Aligned Save, Send, More, HTTP method, and Environment dropdown menus with their trigger button edges and added vertical spacing.
- Fixed clipped top-left and bottom-left corners on code blocks with line numbers (`CodeInput` and `CodeViewer` inside rounded containers).

## 0.2.16

### 中文

- 修复 .NET 11 下 CI 同时传入 `PublishSingleFile=true` 与 `PublishAot=true` 导致产物被替换为 `singlefilehost`、启动报 `PostDesk.dll` 不存在的问题。

---

### English

- Fixed a .NET 11 packaging bug where passing `PublishSingleFile=true` alongside `PublishAot=true` replaced the NativeAOT binary with `singlefilehost`, causing startup to fail looking for `PostDesk.dll`.

## 0.2.15

### 中文

- 升级运行时与目标框架至 .NET 11（与 CI 工具链对齐）。

---

### English

- Upgraded target frameworks and runtime configuration to .NET 11 (matching the CI toolchain).

## 0.2.14

### 中文

- **工具箱**　左侧边栏新增 14 项工具，涵盖 Base64、URL、JWT、Hash、HMAC、AES、JSON、XML、Hex、Unicode、JSON 转义、时间戳、UUID 和正则表达式。独立窗口支持实时调整参数，代码区复用语法高亮和行号。
- **文件输入与格式处理**　Base64、Hash 和 HMAC 的文件输入支持选择或拖入文件，HMAC 文件密钥也支持拖放。JSON 和 XML 支持格式化、树状查看、压缩、转义、反转义和保存。正则表达式支持匹配和替换。
- **UUID 和窗口布局**　支持 UUID v1、v4、v5、v6、v7 和 v8，v5 可配置命名空间和名称。工具箱和设置窗口的分隔线延伸至顶部，左侧导航高亮平滑移动。

---

### English

- **Toolbox** Added 14 developer tools for encoding, cryptography, formatting, timestamps, UUIDs, and regular expressions, with live settings, syntax highlighting, and line numbers.
- **File input and formatting** Choose or drop files into Base64, Hash, and HMAC, including HMAC key files. JSON and XML support formatting, tree view, minification, escaping, unescaping, and saving. Regular expressions support matching and replacement.
- **UUIDs and window layout** Generate UUID v1, v4, v5, v6, v7, and v8, with namespace and name options for v5. The Toolbox and Settings dividers extend to the top and their navigation highlights animate between selections.

## 0.2.13

### 中文

- **暗黑与浅色原生中性色板**　将暗黑模式的画布、面板、侧栏、顶栏、输入框、边框、次文字及弹窗遮罩全面调整为 macOS 原生纯中性炭灰（零冷蓝偏色），并同步收敛浅色模式的侧栏与面板灰阶；标题栏搜索框改用通透的中性底色。

---

### English

- **Native Neutral Dark & Light Palettes** Refined dark mode surfaces (canvas, panels, sidebar, title bar, inputs, borders, secondary text, and modal backdrops) to pure neutral charcoal matching native macOS dark appearance with zero cool-blue tint, and aligned light mode surfaces to neutral grays with a translucent neutral search pill.

## 0.2.12

### 中文

- **点击空白区域自动释放焦点**　在请求头、参数或任意输入框编辑时，鼠标点击窗口内的空白区域（面板、表格空白处、表头等）即可立即释放焦点并收起悬浮多行输入框与联想下拉，不再需要专门点击其他控件。

---

### English

- **Click-Outside Focus Dismissal** Clicking empty non-focusable space anywhere in the main window while editing Headers, Params, or any text input now clears focus immediately and closes expanded multiline value popups and autocomplete dropdowns.

## 0.2.11

### 中文

- **响应报文原始字符展示**　JSON 响应体在 Pretty 格式化（以及集合导出）时保留中文、Emoji 及 `+`、`&`、`<`、`>`、`'` 等原始字符，不再转义为 `\uXXXX`。
- **响应报文键盘选区控制**　只读响应代码视图新增可见光标与完整键盘选区导航：支持方向键、按词跳转（`Option/Ctrl + ←/→`）、行首/行尾（`Home`/`End` 或 macOS `⌘ + ←/→`）、文首/文尾与翻页，配合 `Shift` 精准扩缩选区并自动跟随滚动。

---

### English

- **Unescaped Response Characters** JSON Pretty formatting (and collection export) now preserves UTF-8 text and special characters (`+`, `&`, `<`, `>`, `'`) verbatim instead of escaping them to `\uXXXX`.
- **Keyboard Selection in Response Viewer** Added a visible read-only caret and full keyboard navigation/selection to the response code viewer: arrow keys, word jumps (`Option/Ctrl + Left/Right`), line/document boundaries (`Home`/`End`, macOS `Cmd + Arrows`), and `PageUp`/`PageDown` with `Shift` range selection and automatic scroll-into-view.

## 0.2.10

### 中文

- **下拉框**　修复鼠标移入、移出时的闪烁。浅色和深色模式下，背景平滑过渡，边框保持稳定。
- **请求和响应页签**　切换页签时，下划线滑到新选中项，内容淡入。响应体在 Pretty、Raw 和 Preview 之间切换时也有淡入过渡。
- **标题栏搜索**　去掉搜索结果选中行左侧的强调色竖条。用方向键切换结果时，圆角高亮背景平滑移动到新选中行。

---

### English

- **Dropdowns** Fixed flickering when the pointer enters or leaves a dropdown. The background transitions smoothly and the border stays steady in both light and dark themes.
- **Request and response tabs** The underline slides to the newly selected tab and its contents fade in. Response body views also fade in when switching between Pretty, Raw, and Preview.
- **Title bar search** Removed the accent bar at the left of the selected result. The rounded highlight slides between results when navigating with the arrow keys.

## 0.2.9

### 中文

- **请求代码编辑器**　获得焦点时去掉高亮描边，保留原边框。
- **标题栏搜索**　支持用 `↑` / `↓` 选择结果、`Enter` 打开请求。结果列表会自动滚动到选中项。`Tab` 在弹框内切换焦点，`Esc` 关闭弹框并将焦点移回标题栏。
- **右侧边栏**　展开和收起时增加滑动动画。切换代码片段、文档和信息时，选中背景滑向对应图标，面板内容轻微滑入淡显。

---

### English

- **Request code editors** Removed the highlighted focus outline and kept the standard border.
- **Title bar search** Use `↑` / `↓` to select a result and `Enter` to open it. The list scrolls to the selected result. `Tab` moves focus within the dialog, and `Esc` closes it and returns focus to the title bar.
- **Right sidebar** The sidebar slides open and closed. When switching between Code, Docs, and Info, the selection highlight slides to the active icon and the panel content slides in and fades into view.

## 0.2.8

### 中文

- **右侧边栏**　拖动面板左边缘可调整宽度。切换面板或重启后会恢复上次宽度，双击手柄可恢复自动宽度。
- **偏好设置**　语言、主题、布局、编辑器和网络等偏好保存在本地，重启后会恢复。代码片段也会记住所选语言和各语言的生成选项。升级后请重新选择一次旧版未保存的偏好。
- **代码区布局**　代码片段、响应和请求体的代码区左右外边距从 14 DIP 调整为 7 DIP。
- **默认 JSON 请求头**　Raw JSON 请求的 Headers 会默认显示 `Content-Type: application/json`。手动配置的 `Content-Type` 优先，切换请求体格式时会清理自动生成的 JSON 请求头。

---

### English

- **Right sidebar** Drag the panel's left edge to resize it. PostDesk remembers the width across panel switches and restarts. Double-click the handle to restore automatic sizing.
- **Preferences** Language, theme, layout, editor, and network preferences are stored locally and restored at launch. Code snippets remember the selected language and its generator options. Select preferences again after upgrading if the previous version only kept them in memory.
- **Code editor spacing** Reduced the horizontal margins around snippet, response, and request body code areas from 14 DIP to 7 DIP.
- **Default JSON header** Raw JSON requests show `Content-Type: application/json` in Headers by default. Explicit headers take precedence. Switching body formats removes the generated JSON header.

## 0.2.7

### 中文

- **请求标签页菜单**　右键可新建请求、复制标签页、关闭当前或其他标签页，也可关闭全部标签页。支持强制关闭当前或全部标签页。
- **请求体编辑**　Raw 编辑器新增格式化按钮，支持 JSON 和 XML，以及符合 XML 语法的 HTML。`POST`、`PUT`、`PATCH` 在未配置请求体时默认打开 **Body → Raw → JSON**，已配置的格式会保留。
- **长请求头值**　长值在聚焦或输入超出列宽时，从原输入框顶部向下展开成可滚动的悬浮编辑器，并自动换行显示。
- **发送请求反馈**　发送期间显示响应区进度动画和实时计时，并可从发送按钮或响应区取消请求。取消「发送并下载」时不会下载上一次响应。

---

### English

- **Request tab menu** Right-click a request tab to create or duplicate a tab, close the current tab, close other tabs, or close all tabs. Force-close actions are available for the current tab and all tabs.
- **Request body editing** Added Beautify for JSON, XML, and XML-compatible HTML. Bodyless `POST`, `PUT`, and `PATCH` requests default to **Body → Raw → JSON**. Configured body formats are preserved.
- **Long header values** Values that exceed the column width expand into a scrollable, wrapped editor anchored to the original field's top edge.
- **Sending feedback** The response pane shows animated progress and elapsed time. Cancel from the Send button or response pane. Cancelling Send and Download skips the download.

## 0.2.6

### 中文

- **工作区与环境持久化修复**：删除工作区或环境后重启应用不再恢复。同名环境分别保存、分别删除；导入包含相同环境 ID 的文件时更新原环境而不是重复添加。工作区名称、描述与当前活动工作区持久化到 SQLite，旧数据库中的集合自动迁移到 Logistics 工作区。
- **请求标签页与集合恢复**：重启后按所属集合恢复已打开的请求，集合已删除的标签不再复活；删除集合或工作区时同步关闭其请求标签页并清理保存的会话，避免残留无效引用。
- **按方法选择默认页签**：从集合打开请求时，`POST`、`PUT`、`PATCH` 定位到 **Body**，`GET`、`HEAD`、`OPTIONS`、`TRACE`、`CONNECT` 定位到 **Params**；`DELETE` 与自定义方法按是否有请求体选择 Body 或 Params。已打开的请求保留用户手动选中的页签。

---

### English

- **Workspace & Environment Persistence Fixes**: Deleted workspaces and environments no longer reappear after restarting the app. Environments with the same name are saved and deleted independently, and re-importing a file with an existing environment ID updates that environment instead of adding a duplicate. Workspace names, descriptions, and the active workspace are persisted to SQLite, and collections in older databases migrate automatically to the Logistics workspace.
- **Request Tab & Collection Restoration**: Open requests are restored under their owning collection after restart, and tabs whose collection was deleted no longer come back. Deleting a collection or workspace closes its request tabs and prunes the saved session, so no invalid references remain.
- **Method-Aware Default Tab**: Opening a request from a collection now lands on **Body** for `POST`, `PUT`, and `PATCH`, and on **Params** for `GET`, `HEAD`, `OPTIONS`, `TRACE`, and `CONNECT`. `DELETE` and custom methods choose Body or Params depending on whether a request body is present. Already-open requests keep the tab the user selected manually.

## 0.2.5

### 中文

- **代码选区**：浅色模式下使用更清晰的蓝色选区背景，选中文字时保留原有的语法高亮和文字颜色。
- **弹出菜单**：另存为、发送并下载及复用同一主题的菜单和子菜单改用更细、更淡的描边。
- **macOS 标题栏**：双击标签栏旁或工具栏上方的留白可切换最大化和还原，恢复窗口原来的大小和位置。

---

### English

- **Code selection**: Improved selection visibility in the light theme and preserved syntax highlighting and text colors in selected code.
- **Popup menus**: Thinned and softened the outlines on Save As, Send and Download, and other menus and submenus that share the theme.
- **macOS title bar**: Double-clicking empty space next to the tabs or above the toolbar now toggles maximization and restores the original window size and position.

## 0.2.4

### 中文

- **代码片段设置**：通过代码片段工具栏的齿轮打开主窗口居中的设置弹窗。切换语言或客户端库时会恢复本次会话中该目标的设置，也可随时重置为默认值。
- **cURL 生成选项**：可设置单行或多行、长短选项、续行符、引号、超时、重定向、静默模式和变量占位符。双引号模式会转义 macOS、Linux 和 PowerShell 中的特殊字符，避免 shell 改写请求内容。
- **本地化修复**：恢复 cURL 设置里「保留原始 HTTP 方法重定向」的标题与说明，新增中英文 XAML 资源完整性测试。

---

### English

- **Code Snippet Settings**: Open settings from the gear in the snippet toolbar. The dialog is centered in the main window, remembers each target's settings for the current session, and offers a reset to defaults.
- **cURL Generation Options**: Configure single-line or multiline output, long or short flags, line continuation, quotes, timeouts, redirects, silent mode, and variable placeholders. Double-quoted output escapes shell metacharacters on macOS, Linux, and PowerShell to preserve request data.
- **Localization Fix**: Restored the label and description for *Follow original HTTP method* in cURL settings and added a test for missing and duplicate English and Chinese XAML resource keys.

## 0.2.3

### 中文

- **响应状态栏三大交互式悬浮面板**：鼠标悬停在响应时间、响应大小与网络图标上，可分别查看 8 阶段耗时瀑布图（Prepare / Socket / DNS / TCP / SSL / TTFB / Download / Process）、响应与请求体积明细（含压缩前后体积对比）以及网络连接与 TLS 证书详情（HTTP 版本、本地/远端地址、TLS 协议、加密套件、证书 CN/颁发者/有效期）；所有数值支持自由框选复制且不会误消失，三大徽章间可顺滑切换。
- **URL 地址栏与请求头智能联想升级**：
  - URL 栏聚焦即展示最近发送历史与工作区集合记录（历史优先、自动去重与过滤当前 URL、支持去协议前缀匹配排序），输入 `{{` 自动联想当前环境变量与内置动态变量（带值预览），支持 `↑`/`↓`、`Tab`、`Enter` 与鼠标联动。
  - 请求头表格新增 Key 与 Value 智能联想（内置常见 HTTP 请求头词库 + 工作区历史记录），支持方向键、`Enter`、`Tab` 自动补全并跳转到 Value 列。
- **发送并下载 & 二进制/图片响应处理**：`Send ▼` 菜单新增「发送并下载（Send and Download）」，自动根据 `Content-Disposition` / URL / `Content-Type` 推断文件名保存；图片响应在 Preview 中直接渲染，二进制/附件响应展示文件信息卡片与保存按钮，响应工具栏常驻「保存响应」按钮。
- **大响应与 HTML 预览优化**：原生 HTML 预览改为传递完整未截断 HTML 并自动补全缺失协议的 `BaseUrl`；全局网络设置新增最大响应体积限制（默认 `50 MB`，`0` 表示不限制）、请求超时（`0` 表示永不超时）、自动发送 `Cache-Control: no-cache`、自动跟随重定向与最大重定向次数配置，文本预览阈值提升至 `25 MB`。
- **行内编辑、分屏切换与历史记录持久化修复**：点击地址栏上方的请求标题可直接原地重命名并同步至标签页与侧边栏集合；Headers / Params / 环境变量等 Key-Value 表格新增行删除按钮；修复侧边栏历史记录未持久化与显示异常的问题，每次发送请求均保存不可变快照至本地 SQLite（支持重启恢复、保留期自动清理、展示实际 URL、点击重放、单条删除与清空历史）；修复右下角分屏（Split）反复切换后请求区被遮挡导致右侧空白的问题；统一侧边栏导航项左边距并修复若干 XAML 静态检查告警与重复资源键。

---

### English

- **Interactive Response Metrics Hover Panels**: Hovering over Response Time, Response Size, and the Network icon displays an 8-stage timing waterfall (Prepare, Socket, DNS, TCP, SSL, TTFB, Download, Process), Response/Request size breakdown (including uncompressed size), and Network & TLS certificate details (HTTP version, local/remote address, TLS protocol, cipher suite, certificate CN/issuer/expiry). All values are selectable and copyable without premature dismissal, with smooth hover switching across badges.
- **Upgraded URL Bar & Header Autocomplete**:
  - Focusing the URL bar immediately surfaces recent history and workspace collection URLs (history-first, deduplicated, exact-match filtered, scheme-agnostic prefix ranking), and typing `{{` suggests active environment and built-in dynamic variables with value previews, supporting `↑`/`↓`, `Tab`, `Enter`, and mouse hover sync.
  - Added HTTP Header Key & Value autocomplete backed by a built-in header catalog and workspace history, with `Tab` / `Enter` completion and automatic focus advance from Key to Value.
- **Send and Download & Binary/Image Response Handling**: Added *Send and Download* to the `Send ▼` split menu with automatic filename resolution from `Content-Disposition`, URL, and `Content-Type`. Image responses render directly in Preview, binary/attachment responses display a file summary card with *Save to File*, and a persistent *Save Response* button is now available in the response toolbar.
- **Large Response & HTML Preview Improvements**: Native HTML Preview now renders the full untruncated HTML with automatic scheme normalization for `BaseUrl`. Added global Network settings for Max Response Size (default `50 MB`, `0` = unlimited), Request Timeout (`0` = infinity), automatic `Cache-Control: no-cache`, Follow Redirects, and Max Redirects, and raised the text preview cap to `25 MB`.
- **Inline Editing, Split-View, History Persistence & Quality Fixes**: Clicking the request title above the URL bar now renames the request inline and syncs with the tab bar and sidebar collection; added a delete-row button to all Key-Value tables (Headers, Params, Form Data, Path Variables, and Environment Variables); persisted every sent request snapshot to local SQLite History (survives restarts, honors retention period, displays actual URLs, supports one-click replay, single-item delete, and clear history); fixed toggling the Split layout button back to stacked mode causing the response pane to cover the request pane; unified sidebar `navRow` left padding and resolved XAML static inspection warnings and duplicate resource keys.

## 0.2.2

### 中文

- **会话标签页自动保存与未保存关闭提醒**：退出应用时静默保存所有已打开标签页（含未保存的临时请求与草稿修改）、标签顺序、当前激活标签及选中环境，下次启动原样恢复；主动关闭未保存的标签页时弹出确认框（保存更改 / 不保存 / 取消），确认不保存并关闭后下次启动不再出现。
- **环境变量完整编辑器**：新增主工作区环境变量编辑面板，支持 Key / Value / 描述表格编辑、启用勾选与批量编辑（Bulk Edit），修改实时保存至本地数据库；支持从侧边栏环境列表、右键菜单及顶部环境预览弹层快速进入编辑。
- **修复集合清空后重启恢复与空标签布局错乱**：补齐本地 SQLite 删除与初始化标记，确保清空集合、删除请求或环境后重启不会复活；修复关闭全部标签页时右侧面板重叠错乱的问题。
- **界面细节修复**：修复更新提示按钮中出现重复向上箭头的问题并统一底栏图标；优化全局搜索与历史记录列表项的左侧内边距，解决 HTTP Method 文字贴边问题。

---

### English

- **Session Tab Persistence & Unsaved Close Prompt**: Automatically saves all open tabs (including unsaved scratch tabs and uncommitted edits), tab order, active tab, and selected environment on exit, restoring them on next launch. Closing a dirty tab manually now prompts to *Save changes*, *Don't Save*, or *Cancel*; discarded tabs are permanently removed from the session.
- **Environment Variable Editor**: Added a dedicated workspace editor for environment variables supporting Key / Value / Description editing, enable toggles, and Bulk Edit with instant local persistence, accessible from the Environments sidebar, context menu, and quick-preview popup.
- **Fixed Collection Deletion Persistence & Empty-Tab Layout**: Fixed an issue where deleted collections or environments reappeared after restarting (demo data now seeds only on first launch), and fixed overlapping right-pane panels when all tabs are closed.
- **UI Polish**: Removed the duplicate upward arrow in the titlebar update pill and unified the status bar update icon; added comfortable left padding to global search and history list rows so HTTP method badges no longer touch the highlight edge.

## 0.2.1

### 中文

- **跨平台单实例启动**：防止重复启动多个 PostDesk 窗口，二次启动时自动还原并置顶唤醒已有主窗口；针对 Linux 桌面环境改用内核级独占文件锁（`flock`）与按用户隔离的 `NamedPipe`，彻底规避命名 `Mutex` 互斥失效问题。
- **跨平台应用图标分离**：macOS 保留 Apple HIG 四周 10% 透明安全边距；Windows（7 尺寸 `app_ico.ico`）与 Linux（`512×512` `app_icon.png`）升级为满铺无透明留白图标，在任务栏与 Dock 中尺寸更协调。
- **工作区下拉框去透明**：左上角工作区切换弹层改为完全不透明背景，提升可读性。
- **中英双语文档**：README 升级为默认英文并支持与简体中文文档双向切换。

---

### English

- **Cross-Platform Single-Instance Startup**: Prevents duplicate PostDesk instances and automatically restores/focuses the existing window on relaunch; uses kernel-level exclusive file locking (`flock`) and per-user `NamedPipe` isolation on Linux/macOS to avoid the Linux named-`Mutex` pitfall.
- **Platform-Specific App Icons**: Preserves the 10% Apple HIG transparent safe margin for macOS (`app_icon_macos.png`), while regenerating full-bleed (no outer transparent padding) icons for Windows (7-size `app_ico.ico`) and Linux (`512×512` `app_icon.png`) so they match native taskbar and dock icon sizing.
- **Opaque Workspace Dropdown**: Switched the top-left workspace switcher flyout to a fully opaque surface for sharper readability.
- **Bilingual Documentation**: Updated the README to English by default with a Simplified Chinese companion (`README.zh-CN.md`).

## 0.2.0

### 中文

#### 新增功能
- **应用内自动更新**：支持从 GitHub Releases 自动检测新版本、流式下载与校验安装，顶部标题栏常驻更新提示胶囊，并可在「设置 → 关于 PostDesk」手动检查更新与查看发布说明。
- **单请求高级设置（13 项）**：HTTP 请求新增完整「设置」标签页，支持 HTTP 版本选择、SSL 证书验证、重定向控制（自动跟随/保留原方法/携带 Authorization 头/最大次数）、Referer 策略、Cookie 禁用、URL 自动编码、响应最大体积与请求超时等细粒度配置。
- **原生 HTML 响应预览**：接入各平台原生 WebView（macOS `WKWebView` / Windows `WebView2` / Linux `WebKitGTK`）实现响应体 HTML 预览，零内置浏览器体积开销。
- **虚拟化代码视图**：新增大响应体虚拟化代码渲染引擎（`VirtualizedCodeSurface`），显著提升大 JSON/文本响应的滚动与高亮流畅度。
- **保存请求与工作区管理弹窗**：新增「另存为」拆分保存菜单、保存请求目标集合选择弹窗，以及完整的工作区管理弹窗（创建、切换、重命名与删除）。
- **集合与环境管理增强**：支持悬停快捷操作、右键上下文菜单、行内重命名、环境复制/删除，以及可拖拽调节宽度的侧边栏（`SlidingSidebar`）。
- **地址栏智能增强**：支持直接粘贴 cURL 命令自动解析填充请求，新增 URL 与变量自动补全。
- **界面语言跟随系统**：语言设置新增「跟随系统（Match System）」选项，自动适配系统区域语言，并补全 macOS 原生菜单栏及「强调色」等中文翻译。

#### 界面与跨平台优化
- **顶栏选项卡体验升级**：支持拖拽重排标签页、宽度自适应收缩（`172px → 76px`）、右边缘渐隐遮罩、悬停显示关闭按钮及平滑滑动选中动画。
- **统一原生控件风格**：重构复选框（`PdCheckBoxTheme`）、开关（`PdToggleSwitchTheme`）、弹层菜单（`pdFlyout`）及一键复制对勾反馈动效。
- **Windows 优化**：对齐 Windows 11 原生最大化/还原按钮（常规态圆角单框与最大化态双叠圆角方框，垂直居中于标题栏）；修复标签页 HTTP Method 与请求名称基线不齐的问题；修复设置页开关右对齐。
- **Linux 优化**：适配窗口按钮在左侧的桌面布局（修正主窗口左侧按钮占位宽度避免与侧边栏图标重叠）；设置窗口禁用最大化并优化标题间距，合成器环境下支持全局圆角与外描边。

---

### English

#### New Features
- **In-App Auto-Update**: Automatic version checks against GitHub Releases with streaming download and installation, a persistent titlebar upgrade pill, and manual update checks & release notes under *Settings → About PostDesk*.
- **Per-Request Settings (13 Options)**: Added a dedicated *Settings* tab for HTTP requests covering HTTP version, SSL verification, redirect behavior (follow redirects, preserve original HTTP method, keep Authorization header, max redirects), Referer handling, cookie disabling, URL auto-encoding, max response size, and timeout.
- **Native HTML Response Preview**: Embedded native OS WebViews (macOS `WKWebView`, Windows `WebView2`, Linux `WebKitGTK`) for rendering HTML responses without bundling Chromium.
- **Virtualized Code Surface**: Added `VirtualizedCodeSurface` for smooth scrolling and syntax highlighting on large JSON/text responses.
- **Save Request & Workspace Manager Dialogs**: Added a split Save/Save As button, a Save Request target-collection modal, and a Workspace Manager modal for creating, switching, renaming, and deleting workspaces.
- **Enhanced Collections & Environments Management**: Added hover quick actions, right-click context menus, inline rename, environment duplicate/delete, and drag-resizable `SlidingSidebar`.
- **Smart URL Bar**: Added automatic cURL paste detection/import and URL/variable autocompletion.
- **Match System Language**: Added a *Match System* option for UI language detection along with localized macOS native menus and *Accent Color* options.

#### UI & Cross-Platform Improvements
- **Titlebar Tabs Upgrade**: Added drag-to-reorder tabs, adaptive tab width (`172px → 76px`), right-edge fade mask, hover-only close buttons, and smooth sliding selection highlight.
- **Refined Native Controls**: Unified `PdCheckBoxTheme`, `PdToggleSwitchTheme`, `pdFlyout` styling, and animated copy-checkmark feedback.
- **Windows Polish**: Matched native Windows 11 maximize/restore caption icons (rounded square in normal state and double-overlapping rounded square when maximized, vertically centered in the titlebar); fixed vertical alignment between HTTP method badges and request names in titlebar tabs; fixed right-alignment of toggle switches in Settings.
- **Linux Polish**: Fixed left-side caption button inset on Linux desktops so buttons no longer overlap the sidebar toggle; disabled maximize on the Settings window with balanced header spacing, and verified rounded corners with compositor support.

## 0.1.0

首个公开发布版本，提供本地优先、无账号绑定的跨平台 API 调试体验：

- **紧凑原生工作台**：40 px 一体化跨平台顶栏，支持浅色 / 深色 / 跟随系统主题、简体中文与 English 界面，适配 macOS、Windows 及 Linux（左右窗口按钮自动兼容）。
- **多协议支持**：覆盖 HTTP (1.1/2/3)、GraphQL、gRPC、WebSocket、Socket.IO、SSE、MQTT (3.1.1/5.0)、SOAP/WSDL、Kafka 与 MCP。
- **Postman 兼容迁移**：支持导入 Postman Collection v2.0/v2.1、Environment、Globals、全量备份文件及 cURL（支持地址栏粘贴自动识别），支持无损导出 Postman v2.1。
- **参数批量编辑与变量系统**：支持 Key-Value 表格与 Bulk Edit 双向同步、`:pathVar` 自动识别、多级变量作用域与动态变量。
- **脚本与批量运行**：支持 Collection / Folder / Request 三层 Before request 与 After response 脚本（兼容 `pm.*`、`pm.sendRequest`、`pm.test`、`pm.expect`）及 Collection Runner（支持 CSV/JSON 数据驱动）。
- **代码生成**：支持 30+ 种主流编程语言与客户端库代码实时生成与一键复制。
