<div align="center">

<img src="src/PostDesk/Assets/Branding/app_icon_macos.png" alt="PostDesk Logo" width="128" height="128" />

# PostDesk

**本地优先、轻量快速的跨平台 API 调试与接口管理工具**

无需登录账号，不强制上传云端。在一个紧凑、原生的桌面工作台中调试所有主流协议，无缝兼容你现有的 Postman 集合与脚本。

<p>
  <a href="https://github.com/pengpercy/PostDesk/releases/latest"><img src="https://img.shields.io/github/v/release/pengpercy/PostDesk?style=flat-square&amp;color=E0342F" alt="最新发布版本" /></a>
  <img src="https://img.shields.io/badge/Protocols-HTTP%20%7C%20GraphQL%20%7C%20gRPC%20%7C%20WS%20%7C%20MQTT%20%7C%20SSE%20%7C%20Kafka%20%7C%20MCP-334155?style=flat-square" alt="Protocols" />
  <img src="https://img.shields.io/badge/Platform-macOS%20%7C%20Windows%20%7C%20Linux-475569?style=flat-square" alt="Platforms" />
  <a href="https://github.com/pengpercy/PostDesk/actions"><img src="https://img.shields.io/github/actions/workflow/status/pengpercy/PostDesk/ci.yml?style=flat-square&amp;label=CI" alt="CI Status" /></a>
</p>

<p>
  <a href="README.md">English</a> · <strong>简体中文</strong>
</p>

<p>
  <a href="https://github.com/pengpercy/PostDesk/releases/latest">下载安装</a> ·
  <a href="#界面预览">界面预览</a> ·
  <a href="#核心特性">核心特性</a> ·
  <a href="#支持的协议">支持协议</a> ·
  <a href="#快捷操作">快捷键</a>
</p>

</div>

---

## 产品简介

PostDesk 为日常高频调试接口的开发者打造：打开即用，所有集合、环境配置、密钥变量与调试历史全部保存在你的本地设备中，不绑定账号、不弹付费广告、不强迫同步到第三方云端。

界面布局延续你熟悉的 Postman 操作习惯，同时采用更紧凑的一体化顶栏与多栏设计，把更多屏幕空间留给请求参数与响应内容；在 macOS、Windows 与 Linux 上分别适配各自的原生窗口与交互习惯。

---

## 界面预览

### 主工作台（浅色 / 深色模式）

左侧集合导航、一体化多标签顶栏与可拖拽分栏编辑器；深色模式展示参数批量编辑（Bulk Edit）与底部展开的实时调试控制台。

| 浅色模式（Light） | 深色模式（Dark · 批量编辑 & 控制台） |
| :---: | :---: |
| ![PostDesk Light Workspace](docs/screenshots/workspace-light.png) | ![PostDesk Dark Workspace](docs/screenshots/workspace-dark.png) |

### 多语言代码生成与全协议调试

右侧一键展开代码生成抽屉，随时将当前请求转换为 30+ 种主流语言与客户端库代码；同一工作台无缝切换 gRPC、WebSocket、MQTT 等多协议调试视图。

| 代码生成抽屉（Code Snippet） | 多协议调试（gRPC / WebSocket / MQTT 等） |
| :---: | :---: |
| ![Code Snippet Drawer](docs/screenshots/code-snippet.png) | ![Multi-Protocol View](docs/screenshots/protocols.png) |

---

## 核心特性

### 熟悉的交互，更高的空间利用率
- **一体化紧凑顶栏**：窗口控制按钮、可拖拽排序的请求标签页、工作区切换与环境选择器整合于同一行（40 px），把更多垂直空间留给参数和响应正文。
- **灵活分栏**：支持上下分栏与左右分栏一键切换，支持拖拽调节侧边栏宽度与随时折叠底部调试控制台。
- **批量编辑参数（Bulk Edit）**：Query 参数、请求头、表单与环境变量均支持 Key-Value 表格与 `key:value` 文本批量编辑双向切换，支持 `//` 注释禁用单行并完整保留字段说明；URL 中的 `:pathParam` 自动识别联动。
- **原生 HTML 预览与虚拟化代码视图**：响应体 HTML 预览接入平台原生 WebView（macOS `WKWebView` / Windows `WebView2` / Linux `WebKitGTK`），零内置浏览器体积开销；大响应体采用虚拟化代码引擎流畅滚动与高亮。

### 无缝迁移现有接口资产
- **直接导入 Postman 备份**：支持导入 Postman Collection v2.0 / v2.1、Environment、Globals 以及完整数据备份文件（JSON / ZIP），并支持无损导出回标准 Postman Collection v2.1 格式。
- **粘贴即用 cURL**：既可在导入弹窗中粘贴多行 cURL 命令，也可以直接把 `curl ...` 粘贴到地址栏，自动识别并填入方法、地址、请求头、鉴权与请求体。

### 完整兼容 Postman 脚本与自动化测试
- **前后置脚本（Before request / After response）**：支持集合、文件夹、请求三层脚本继承执行，兼容 `pm.variables`、`pm.collectionVariables`、`pm.environment`、`pm.globals`、`pm.request`、`pm.response`、`pm.test`、`pm.expect` 与 `console.log`。
- **异步子请求与自动鉴权**：支持在 `Before request` 中使用 `pm.sendRequest` 自动换取并缓存 OAuth Token，无需手动刷新凭据。
- **集合批量运行（Collection Runner）**：支持按集合或文件夹顺序批量执行接口，支持多轮迭代与 CSV / JSON 数据驱动测试，并导出测试报告。

### 30+ 种语言与库的代码生成
- 支持将当前请求实时生成 **cURL、HTTPie、Wget、C# (HttpClient / RestSharp)、Python (Requests / http.client)、Go、JavaScript (Fetch / XHR / jQuery)、Node.js (Axios / Native)、Java (OkHttp / HttpClient / Unirest)、Kotlin、Swift、Objective-C、PHP (cURL / Guzzle)、Rust (Reqwest)、Ruby、Dart (http / dio)、C (libcurl)、PowerShell、R、Clojure、OCaml、Raw HTTP** 等代码片段。
- 支持自定义缩进、重定向跟随、长/短参数风格，以及自动隐藏敏感请求头或保留变量占位符。

### 完整鉴权、单请求高级设置与跨平台原生体验
- 内置常用鉴权方式：继承父级、Bearer Token、Basic Auth、API Key、OAuth 2.0、OAuth 1.0、Digest、AWS Signature v4、JWT Bearer、Hawk、NTLM、Akamai EdgeGrid。
- 支持 13 项单请求 HTTP 高级设置（HTTP 版本、SSL 校验、重定向策略、Referer、Cookie、URL 编码、响应体上限与超时），内置 GitHub Releases 自动更新。
- 支持浅色、深色与跟随系统外观，支持简体中文、English 与跟随系统界面语言，自动适配 macOS、Windows 与 Linux（左右窗口按钮自动兼容）与快捷键习惯。

---

## 支持的协议

| 类别 | 支持协议 |
| :--- | :--- |
| **HTTP 与 Web API** | HTTP/1.1、HTTP/2、HTTP/3、GraphQL（含 Schema Introspection）、SOAP / WSDL |
| **实时通信与流式接口** | WebSocket、Socket.IO（v2 / v3 / v4）、SSE（Server-Sent Events） |
| **微服务与消息队列** | gRPC（支持 `.proto` 解析与流式调用）、MQTT（3.1.1 / 5.0）、Kafka |
| **AI 工具协议** | MCP（Model Context Protocol，支持本地 STDIO 与远程 HTTP） |

---

## 快捷操作

| 快捷键（macOS / Windows & Linux） | 功能 |
| :--- | :--- |
| `⌘⏎` / `Ctrl+Enter` | 发送当前请求 |
| `⌘N` / `Ctrl+N` | 新建请求标签页 |
| `⌘W` / `Ctrl+W` | 关闭当前标签页 |
| `⌘S` / `Ctrl+S` | 保存当前请求 |
| `⌘K` / `Ctrl+K` | 打开全局快速搜索 |
| `⌘I` / `Ctrl+I` | 打开导入弹窗（cURL / Postman 文件） |
| `⌘,` / `Ctrl+,` | 打开偏好设置 |

---

## 本地运行

```bash
dotnet test PostDesk.sln
dotnet run --project src/PostDesk/PostDesk.csproj
```
