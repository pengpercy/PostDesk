# PostDesk 技术方案与开发计划

> **项目定位**：一款完全本地化、无强制云端登录、零流氓行为的跨平台 API 调试与接口管理桌面客户端（Postman 替代品）。
> **技术基线**：与 [KeeDesk](../KeeDesk) 保持完全一致的 `.NET + Avalonia + NativeAOT` 技术栈、支持平台架构矩阵与 GitHub Actions 发布流水线。
> **设计基线**：交互与工作区布局对齐 Postman，视觉语言深度契合 **macOS 15 (Sequoia)** 原生设计风格（并在 Windows / Linux 上提供自适应原生窗口体验）。

---

## 1. 核心目标与需求边界

| 模块 | 核心需求 | 对标基准 |
| :--- | :--- | :--- |
| **多协议引擎** | HTTP/HTTPS (1.1 / 2 / 3)、GraphQL、gRPC、WebSocket、Socket.IO (v2/v3/v4)、SSE、MQTT (3.1.1/5.0)、SOAP/WSDL、**Kafka**、**MCP (Model Context Protocol)** | Postman 12.38.6 全协议矩阵（已实测本机安装版 `app.asar` 核对） |
| **代码生成** | 将任意 HTTP/GraphQL 请求生成 20+ 语言 / 35+ 库风格代码，支持缩进/重定向/超时等配置项 | `postman-code-generators` |
| **导入与导出** | cURL 命令解析（支持地址栏直接粘贴）、Postman Collection v2.0/v2.1、Environment、Globals、Postman 全量备份 Data Dump、OpenAPI 3.x / Swagger 2.0；支持无损导出 Postman v2.1 | `CMACGM_APIs.postman_collection.json` 等真实复杂集合 |
| **参数批量编辑** | Params / Headers / Form-Data / URL-Encoded / Variables 均支持 Key-Value 表格与 Bulk Edit 文本模式双向实时同步（`key:value`、`//` 禁用行） | Postman Bulk Edit 交互 |
| **脚本引擎** | 支持 Collection / Folder / Request 三层 `Before request (prerequest)` 与 `After response (test)` 脚本，完整兼容 `pm.*`、`pm.sendRequest`、`pm.test` / `pm.expect` (Chai)、`console.*`、`btoa/atob`、动态变量 `{{$...}}` | Postman Sandbox API |
| **界面与风格** | 四区域 Postman 经典工作台布局 + macOS 15 Sequoia 原生视觉（Vibrancy 侧边栏、磨砂弹窗、交通灯居中、原生菜单栏、SF Pro/SF Mono 字体栈、浅色/深色/跟随系统） | Postman 布局 × macOS 15 HIG |
| **工程与交付** | `.NET 11 SDK` / `net10.0`、`Avalonia 12.2`、`PublishAot=true`、`TrimMode=full`，7 端产物自动化 CI/CD | 与 KeeDesk 100% 一致 |

---

## 2. 技术栈与工程架构（对齐 KeeDesk）

### 2.1 运行时与核心框架

与 `KeeDesk` 保持严格一致：

- **构建 SDK**：`.NET 11 SDK`（`global.json` 指定 `11.0.100`，`rollForward: latestFeature`）
- **目标框架**：
  - macOS / Linux：`net10.0`
  - Windows：`net10.0-windows10.0.19041.0`（`win7-x64` 构建变体通过 `-p:Win7Compat=true` 引入 `YY-Thunks 1.2.3` + `VC-LTL 5.3.1`）
- **UI 框架**：`Avalonia 12.2.0` + `Avalonia.Desktop` + `Avalonia.Themes.Fluent2` + `Avalonia.Fonts.Inter` + `CommunityToolkit.Mvvm 8.4.2`
- **编译期优化与 NativeAOT**：
  - `Debug` 模式：`PublishAot=false`，保留 XAML 预览器与完整调试体验。
  - `Release` 模式（默认，支持 `-p:DisableAOT=true` 关闭）：
    - `PublishAot=true`、`TrimMode=full`、`IsAotCompatible=true`
    - `AvaloniaUseCompiledBindingsByDefault=true`、`AvaloniaEnableILVerify=true`
    - `JsonSerializerIsReflectionEnabledByDefault=false`（所有序列化强制使用 `System.Text.Json` Source Generator）
    - `IlcOptimizationPreference=Size`、`IlcFoldIdenticalMethodBodies=true`、`StripSymbols=true`、`AppleGenerateDSym=false`
    - 通过 `Roots.xml` 与 `TrimmerRootAssembly` 精确控制裁剪根程序集。

### 2.2 解决方案与模块划分

采用清晰的分层多项目结构，核心协议/脚本/解析逻辑完全脱离 UI，便于全覆盖单元测试与 AOT 裁剪分析：

```text
PostDesk/
├── global.json                         # .NET 11.0.100 SDK 锁定
├── NuGet.Config                        # 继承用户级镜像源配置（同 KeeDesk）
├── VERSION                             # 单一版本号事实源
├── CHANGELOG.md                        # Release Notes 自动提取源
├── PostDesk.sln
├── .github/workflows/                  # ci.yml / build.yml / macos.yml / release.yml
├── build/
│   ├── resources/                      # App.plist, *.lproj, deb/rpm/appimage 模板
│   └── scripts/                        # package.osx-app.sh / package.linux.sh / package.win.ps1
├── docs/
│   └── technical-plan.md
├── src/
│   ├── PostDesk.Core/                  # 纯 .NET 10 (IsAotCompatible=true, 无 UI 依赖)
│   │   ├── Models/                     # Workspace, Collection, Request, Response, Environment, Auth, Cookie
│   │   ├── Storage/                    # 本地 SQLite/JSON 混合存储 + 文件监听 + 备份导出
│   │   ├── Variables/                  # 作用域解析器 (Global < Collection < Env < Data < Local) + 动态变量
│   │   ├── Auth/                       # 13 种鉴权计算器 (Basic/Bearer/OAuth2/AWSv4/Digest/Hawk/JWT...)
│   │   ├── Importers/                  # cURL 词法语法解析器、Postman v2.0/v2.1/Dump、OpenAPI/Swagger
│   │   ├── Exporters/                  # Postman v2.1 / Environment / cURL 导出器
│   │   └── CodeGen/                    # 20+ 语言代码生成器引擎与语言模板
│   ├── PostDesk.Protocols/             # 多协议传输层 (IsAotCompatible=true)
│   │   ├── Http/                       # HttpClient / SocketsHttpHandler (H1/H2/H3, Timing Waterfall, SSL, Proxy)
│   │   ├── GraphQL/                    # GraphQL 执行 + Introspection Schema 拉取
│   │   ├── Grpc/                       # .proto 解析器 + Server Reflection + 动态 WireFormat 编解码 (零反射)
│   │   ├── WebSocket/                  # ClientWebSocket + Socket.IO (Engine.IO v3/v4) 协议栈
│   │   ├── Sse/                        # text/event-stream 流式解析器
│   │   ├── Mqtt/                       # MQTTnet v3.1.1 / v5.0 客户端封装
│   │   ├── Soap/                       # WSDL 解析器 + SOAP 1.1/1.2 Envelope 构造
│   │   ├── Kafka/                      # Kafka Producer/Consumer 客户端 (SASL/TLS, JSON/Protobuf/Avro)
│   │   └── Mcp/                        # Model Context Protocol 客户端 (STDIO / Streamable HTTP / SSE)
│   ├── PostDesk.Scripting/             # Postman 兼容 JS 脚本沙箱 (IsAotCompatible=true)
│   │   ├── Engine/                     # Jint 4.x 执行宿主 + 事件循环 + 超时/取消保护
│   │   ├── Sandbox/                    # pm.* 对象树 (零反射显式绑定)
│   │   ├── Assertions/                 # Chai BDD 断言库 (pm.expect)
│   │   └── Polyfills/                  # btoa/atob, crypto-js, uuid, dayjs 等内置模块
│   ├── PostDesk.Generators/            # Roslyn Source Generator (BuildInfoGenerator，同 KeeDesk)
│   └── PostDesk/                       # Avalonia 12.2 桌面端 UI
│       ├── Styles/                     # MacSequoiaTheme, Fluent2 覆写, 密度与色彩系统
│       ├── Helpers/                    # 复用并增强 KeeDesk 的 MacTitleBarInsets, Glass, DesktopWindowChrome
│       ├── Controls/                   # CodeEditor, KeyValueBulkGrid, MethodBadge, TimingPopover, VariableTextBox
│       ├── ViewModels/                 # CommunityToolkit.Mvvm (源生成 ObservableProperty/RelayCommand)
│       ├── Views/                      # MainWindow, RequestWorkspace, ProtocolViews, Console, Importer, CodeGenDrawer
│       └── Services/                   # 剪贴板、系统代理检测、原生通知、更新检查、本地化
└── tests/
    └── PostDesk.Tests/                 # xUnit 单元测试 + 集成测试（含真实 CMACGM 集合回归用例）
```

### 2.3 关键第三方依赖与 NativeAOT 兼容性评估

在 `PublishAot=true` + `TrimMode=full` 约束下，每个依赖都必须经过严格的 AOT 兼容性筛选：

| 领域 | 推荐选型 | AOT 兼容性与选型理由 |
| :--- | :--- | :--- |
| **JSON 序列化** | `System.Text.Json` (Source Gen) | .NET 内置，`[JsonSerializable]` 零反射，性能与体积最优 |
| **本地持久化** | `Microsoft.Data.Sqlite` + `SQLitePCLRaw.bundle_e_sqlite3` | 官方支持 NativeAOT；集合元数据、历史记录、Cookie 存 SQLite，同时支持目录级 JSON 快照方便 Git 版本管理 |
| **JS 脚本引擎** | **Jint 4.x** | 纯 C# 实现，无跨平台原生 `.so/.dylib/.dll` 打包负担；4.x 支持 ES2023+；通过 `JsObject` / `ClrFunction` 显式暴露 `pm.*` API，**不依赖 CLR 反射**，完全适配 `TrimMode=full` |
| **代码编辑器** | `AvaloniaEdit` (适配 Avalonia 12) + 自建轻量高亮/变量装饰器 | 成熟支持行号、代码折叠、语法高亮、查找替换；AOT 下需在 `Roots.xml` 保留必要样式/资源，并验证编译期绑定；如遇 Avalonia 12 兼容滞后，准备基于 `TextMateSharp` 或轻量 `SelectableTextBlock`/自研编辑器过渡方案 |
| **HTTP / SSE** | `System.Net.Http.SocketsHttpHandler` | .NET 10 原生支持 HTTP/1.1、HTTP/2、HTTP/3 (QUIC)、自定义 DNS/TLS/mTLS、ConnectCallback 精确采集 DNS/TCP/TLS/TTFB 耗时瀑布图 |
| **gRPC & Protobuf** | `Grpc.Net.Client` + 自研无反射 `DynamicProtoCodec` + `.proto` Parser | 标准 `Grpc.Net.Client` 依赖生成的 C# 类型，无法直接动态调用任意 `.proto`；因此自研基于 Protobuf WireFormat 的无反射 JSON ↔ Binary 编解码器与 `.proto` / `FileDescriptorProto` 解析器，既零反射适配 AOT，又支持 Server Reflection |
| **WebSocket / Socket.IO** | `System.Net.WebSockets.ClientWebSocket` + 自研 Engine.IO/Socket.IO 帧编解码 | 零外部反射依赖，完整掌控握手头、子协议、Ping/Pong 与 Binary Attachment |
| **MQTT** | `MQTTnet` (v4/v5) | 纯托管、支持 MQTT 3.1.1 / 5.0、WebSocket 传输与 TLS，AOT 友好 |
| **YAML (OpenAPI)** | 轻量 AOT 友好 YAML Parser（或 `YamlDotNet` StaticContext） | 用于导入 OpenAPI 3.0/3.1 YAML 定义 |
| **Markdown 渲染** | 轻量自研或 `Markdig` + Avalonia 渲染器 | 用于渲染集合与接口文档（如 CMA CGM 集合中的 Markdown 表格与链接） |

---

## 3. 核心功能详细设计

### 3.1 多协议引擎架构

所有协议统一抽象为 `IProtocolSession` / `IRequestExecutor`，共享左侧集合树、变量解析、环境变量、代理/证书设置和底部 Console 日志：

1. **HTTP / HTTPS**
   - 方法支持：`GET`、`POST`、`PUT`、`PATCH`、`DELETE`、`HEAD`、`OPTIONS` 以及自定义 Method（如 `PROPFIND`、`MKCOL`）。
   - 请求体（Body）：`none`、`form-data`（支持 Text 与多文件上传 + Content-Type 覆写）、`x-www-form-urlencoded`、`raw`（Text / JavaScript / JSON / HTML / XML，自动联动 Content-Type）、`binary`、`GraphQL`。
   - 响应分析：状态码、耗时瀑布图（DNS / TCP / TLS / TTFB / Download）、响应头与响应体大小拆分、Cookie 提取与自动回写 Cookie Jar、Pretty（自动格式化 + 折叠 + JSONPath 搜索）/ Raw / Preview（HTML/图片/PDF/音视频）/ Visualize。
   - 证书与代理：支持系统代理、自定义 HTTP/SOCKS5 代理、按域名配置客户端证书（PFX/PEM+Key）及单请求/全局关闭 SSL 校验。

2. **GraphQL**
   - 独立 Request Type（兼容 HTTP Body 中的 GraphQL 模式）。
   - 支持 Introspection Query 自动拉取服务端 Schema，缓存本地 Schema 树，在 Query 编辑器中提供字段/参数自动补全与文档悬停提示。
   - 支持 `Query`、`Mutation` 与 `Subscription`（通过 `graphql-transport-ws` / `graphql-ws`）。

3. **gRPC**
   - 支持从本地导入 `.proto` 文件（含 `-I` import 路径）或直接通过 gRPC Server Reflection 拉取服务与方法列表。
   - 完整支持 4 种调用模式：Unary、Server Streaming、Client Streaming、Bidirectional Streaming。
   - 支持一键生成示例 JSON Payload、自定义 Metadata、Deadline、TLS/Insecure/mTLS。
   - 底层使用 `HttpClient` (HTTP/2) + `application/grpc` 帧封装 + 无反射 `DynamicProtoCodec`，彻底规避 AOT 下的反射与动态类型生成限制。

4. **WebSocket & Socket.IO**
   - **Raw WebSocket**：支持 `ws://` / `wss://`、自定义握手 Headers、Query Params、Subprotocols、自动重连。消息面板展示双向时间线（发送/接收方向标记、时间戳、字节大小、Text/JSON/Binary Hex 切换、关键词与方向过滤），支持保存常用发送消息模板。
   - **Socket.IO**：支持 v2 / v3 / v4 协议切换、Namespace、Path、Handshake Auth/Query、动态添加/开关监听 Event 列表、Emit 带多参数与 Acknowledgement 回调。

5. **SSE (Server-Sent Events)**
   - 发送带 `Accept: text/event-stream` 的请求或直接创建 SSE 请求。
   - 实时流式解析 `event:`、`id:`、`data:`、`retry:` 字段，支持流式事件列表与拼接视图、一键断开/重连。

6. **MQTT**
   - 支持 MQTT 3.1.1 与 5.0（TCP / TLS / WebSocket）。
   - 配置 ClientId、KeepAlive、Clean Session、Username/Password、Last Will & Testament。
   - 支持多 Topic 订阅（通配符 `+` / `#`、QoS 0/1/2）与发布（Retain、User Properties），实时消息流与按 Topic 过滤。

7. **SOAP / WSDL**
   - 支持导入 WSDL URL/文件自动解析 Service/Port/Operation 并生成 SOAP 1.1 / 1.2 XML 请求模板与 `SOAPAction` 头。

8. **Kafka**（对齐 Postman 12.x）
   - 支持连接 Broker（Plaintext / SSL / SASL PLAIN / SCRAM-SHA-256/512）、Topic 浏览与订阅消费（Consumer Group / Offset 策略）、单条与批量 Produce（Key/Value/Headers/Partition），支持 Text / JSON / Base64 载荷查看。

9. **MCP (Model Context Protocol)**（对齐 Postman 12.x）
   - 支持 STDIO 本地进程与 Streamable HTTP / SSE 远程 Server 连接，自动握手发现 `Tools`、`Resources`、`Prompts`，提供可视化参数表单调用 Tool 并查看 JSON-RPC 往返报文。

---

### 3.2 脚本引擎（向 Postman 看齐）

以 `/Users/percy/Downloads/CMACGM_APIs.postman_collection.json` 中的真实复杂脚本为标杆（例如：在 `prerequest` 中读取 `pm.collectionVariables`、使用 `btoa` 构造 Basic Auth、调用异步 `pm.sendRequest` 获取并缓存 OAuth Token，在 `test` 中解析 `pm.response.json()`、执行 `pm.test` + `pm.expect` 断言并写入变量）：

#### 执行生命周期

```mermaid
flowchart LR
    A[开始发送请求] --> B[变量快照初始化]
    B --> C[Collection Pre-request]
    C --> D[Folder Pre-request 层级展开]
    D --> E[Request Pre-request]
    E --> F{存在挂起的 pm.sendRequest?}
    F -- 是 --> G[异步执行子请求并回调]
    G --> F
    F -- 否 --> H[最终变量插值 & Auth 计算]
    H --> I[发送主网络请求]
    I --> J[Collection After-response]
    J --> K[Folder After-response]
    K --> L[Request After-response]
    L --> M[汇总 Test Results & Console & 持久化变量]
```

#### Postman Sandbox API 兼容清单

- **变量系统**：
  - `pm.globals` / `pm.collectionVariables` / `pm.environment` / `pm.variables`（`get`, `set`, `unset`, `has`, `clear`, `toObject`, `replaceIn`）
  - 严格遵循 Postman 作用域优先级：`Local (pm.variables) > Data > Environment > Collection > Global`
- **请求与响应对象**：
  - `pm.request`：`url`（支持 `toString()`、`getQueryString()`、`query`、`host`、`path`）、`method`、`headers`（`get/add/upsert/remove/each`）、`body`（`mode`, `raw`, `urlencoded` 数组支持 `.find/.map/.forEach`, `formdata`）
  - `pm.response`：`code`, `status`, `headers`, `responseTime`, `responseSize`, `text()`, `json()`, `to.have.status()`, `to.have.header()`, `to.be.ok/json/error`
- **异步网络与定时器**：
  - `pm.sendRequest(urlOrRequestObject, callback)`：支持字符串 URL 与完整 Postman Request Object（含 `method`、`header`、`body.mode = raw/urlencoded/formdata`），回调签名 `(err, res)`，其中 `res` 同样具备 `code/status/headers/text()/json()`；所有子请求自动记录到 Console 面板，方便排错。
  - `setTimeout` / `clearTimeout`（受脚本总超时时间约束，默认 30s 可配置）。
- **测试断言与日志**：
  - `pm.test(name, fn)`（含 `pm.test.skip`）、`pm.expect(actual)`（内嵌精简版 Chai BDD 断言链，支持 `to.be.a`, `to.equal/eql`, `to.include`, `to.have.property/keys/lengthOf`, `to.match`, `not`, `deep`, `and` 等）
  - `console.log / info / warn / error / clear`
- **内置全局函数与常用模块**：
  - `btoa` / `atob`、`JSON`、`URL` / `URLSearchParams`
  - `require(...)` 支持预置沙箱模块：`crypto-js`、`uuid`、`lodash`（常用子集或完整纯 JS 包）、`moment` / `dayjs`、`xml2js`、`atob`、`btoa`、`url`、`querystring`、`postman-collection` 兼容垫片。
- **动态变量**：支持 `{{$guid}}`、`{{$randomUUID}}`、`{{$timestamp}}`、`{{$isoTimestamp}}`、`{{$randomInt}}`、`{{$randomBoolean}}`、`{{$randomEmail}}`、`{{$randomFullName}}`、`{{$randomIP}}` 等常用 Faker 变量。

---

### 3.3 代码生成引擎（对齐 Postman）

架构上采用 **统一中间请求模型 (`ResolvedHttpRequest`) → 语言生成器 (`ICodeGenerator`)** 模式，支持实时预览与一键复制：

- **覆盖语言与库（对齐 Postman `postman-code-generators`）**：
  - **Shell**：cURL, HTTPie, Wget
  - **C**：libcurl
  - **C#**：HttpClient, RestSharp
  - **Clojure**：clj-http
  - **Dart**：http, dio
  - **Go**：Native (`net/http`)
  - **HTTP**：HTTP/1.1 原始报文
  - **Java**：OkHttp, Unirest, `java.net.http.HttpClient`
  - **JavaScript**：Fetch, jQuery, XHR
  - **NodeJs**：Axios, Native, Request, Unirest
  - **Kotlin**：OkHttp
  - **Objective-C**：NSURLSession
  - **OCaml**：Cohttp
  - **PHP**：cURL, Guzzle, HTTP_Request2, pecl_http
  - **PowerShell**：RestMethod (`Invoke-RestMethod`)
  - **Python**：`http.client`, Requests
  - **R**：httr, RCurl
  - **Ruby**：`Net::HTTP`
  - **Rust**：Reqwest
  - **Swift**：URLSession
- **与 Postman 同步的生成选项**：
  - 缩进类型（Space / Tab）与缩进数量（2 / 4）
  - `Follow redirects`、`Trim request body fields`、`Include boilerplate`、`Request timeout`、`Use long/short flags`（cURL 专属）、`Multiline` 折行开关。
- **变量处理**：默认在生成前解析当前激活环境的 `{{variable}}` 与已配置的 Auth 头（如 Basic/Bearer 自动展开为 `Authorization` Header），并允许切换“保留原始变量占位符”模式。

---

### 3.4 导入 / 导出与批量参数编辑

#### 导入器矩阵

1. **cURL 导入器**：
   - 自研 POSIX Shell 风格词法分析器（支持单引号、双引号、`$''` 转义、反斜杠续行、多行粘贴）。
   - 完整识别：`-X/--request`、`-H/--header`、`-d/--data/--data-raw/--data-binary/--data-urlencode`、`-F/--form`、`-u/--user`、`-b/--cookie`、`-G/--get`、`-L/--location`、`-k/--insecure`、`-A/--user-agent`、`--compressed`、`--url`、`--json`、`-I/--head`。
   - **快捷体验**：在主地址栏直接粘贴 `curl ...` 命令时，自动识别并一键填充 Method、URL、Params、Headers、Auth 与 Body（与 Postman 体验完全一致）。
2. **Postman 文件与备份导入器**：
   - **Collection v2.1 / v2.0**（如 `CMACGM_APIs.postman_collection.json`）：完整保留嵌套 Folder、Request、Path Variables (`:serviceCode`)、Query Params（含 `disabled` 与 `description`）、Headers、Auth（含继承）、Body（含 `options.raw.language`）、`event`（`prerequest` / `test`）、`variable`（Collection Variables）、Markdown `description` 以及 Saved `response` Examples。
   - **Environment / Globals JSON**：导入 `values`（含 `key`、`value`、`type: secret/default`、`enabled`）。
   - **Postman Data Dump（完整备份文件）**：自动识别包含 `collections`、`environments`、`globals`、`headerPresets` 的全量导出 JSON 或 ZIP 备份，提供导入预览勾选清单与冲突策略（覆盖 / 重命名保留副本 / 跳过）。
3. **OpenAPI 3.0/3.1 & Swagger 2.0**：支持 JSON/YAML 导入自动生成 Collection 目录树与参数占位。

#### 批量添加与修改参数（Bulk Edit）

- 适用范围：Query Params、Headers、Form-Data、URL-Encoded、Variables（Global / Environment / Collection）。
- 交互与 Postman 保持一致：
  - 右上角提供 **`Bulk Edit`** / **`Key-Value Edit`** 切换按钮。
  - Bulk Edit 格式：每行一条 `key:value`（首个 `:` 分割，支持 value 中包含冒号）；以 `//` 开头的行解析为 `Enabled = false`（禁用状态，不会丢失）；空行忽略。
  - 双向实时同步：切换回 Key-Value 表格时完整保留每行的 `Description`（按 key 关联匹配，避免丢描述）；Query Params 表格与顶部 URL 输入框双向实时联动，编辑 URL 中的 `:pathParam` 自动在 Params 页签下方动态生成 **Path Variables** 区域。

---

## 4. UI 布局与 macOS 15 原生设计体系（已定稿：`design/PostDesk.figcraft`）

> 全部 8 组高保真画板与可复用品牌组件已定稿并保存在 [`design/PostDesk.figcraft`](../design/PostDesk.figcraft)（哑光红渐变 + 暖白火箭轮廓 + 左上/右下柔和白色边缘高光）。

### 4.1 布局架构（对齐 Postman × 紧凑 40px 一体化顶栏）

```text
┌──────────────────────────────────────────────────────────────────────────────┐
│ ● ● ● [78px] [Workspace ▾] │ [GET /services ×] [POST /quote ● ×] [+] │ [🔍][Env ▾][⚙] │ ← 40px 一体化顶栏 (Win/Linux右: 右侧预留 138px)
├────┬──────────────────┬──────────────────────────────────────────────────┬───┤
│    │ [+ 新建] [筛选]  │ [POST ▾] [{{baseUrl}}/instantquote/v1/quotes] [Send] │ 📎│ ← Request Bar
│ 🗂 │ ▾ CMA CGM APIs   ├──────────────────────────────────────────────────┤ 代│
│ 集 │   ▸ OAuth Token  │ Params(3) | Auth | Headers(3) | Body ● | Scripts │ 码│
│ 合 │   ▾ Commercial   │ ┌──────────────────────────────────────────────┐ │ 📄│
│    │     GET /serv... │ │ Key-Value / Bulk Edit / CodeEditor           │ │ 文│ ← Right Utility Rail
│ 🌍 │     POST /quo... │ └──────────────────────────────────────────────┘ │ 档│   (可折叠抽屉:
│ 环 │                  ╞═════════════════════ 拖拽分隔 ═══════════════════╡ │   │    Code / Docs / Info)
│ 境 │                  │ Body | Cookies | Headers(8) | Test Results (2/2) │ ℹ │
│    │                  │ [Pretty ▾][JSON ▾][🔍]  200 OK · 184 ms · 4.2 KB │   │ ← Response Pane
│ 🕘 │                  │ { "access_token": "..." }                        │   │   (支持上下/左右分栏)
│ 历 │                  │ [展开 Console: 请求日志 & console.log 输出]       │   │
├────┴──────────────────┴──────────────────────────────────────────────────┴───┤
│ [>_ Console (2)]  [🍪 Cookies]  [Proxy: Off]           [Split: ⬓]  [v0.1.0] │ ← Status Bar (24-26px)
└──────────────────────────────────────────────────────────────────────────────┘
```

### 4.2 macOS 15 (Sequoia) 原生设计规范落地

直接复用并演进 `KeeDesk` 已验证的原生能力，重点打磨 macOS 15 观感与高空间利用率：

1. **40 px 一体化跨平台标题栏**：
   - 将窗口控制按钮、请求标签页（Tab Bar）、Workspace 与核心操作整合进单行 **40 px** 顶栏（较传统双行顶栏多留出约 40 px 垂直编辑空间），并保留清晰拖拽区。
   - **macOS & Linux（窗口按钮在左）**：复用 `MacTitleBarInsets.AttachTrafficLightsCentering(window, titleBarHeight: 40)` 将红黄绿交通灯垂直居中，左侧预留 **78 px** 安全区。
   - **Windows & Linux（窗口按钮在右）**：复用 `DesktopWindowChrome` 自动判断按钮方向；左侧展示 20 px 哑光红火箭图标 + Workspace 入口，右侧预留 **138 px** 窗口控制按钮安全区。
   - 接入 `NativeMenu`（macOS 系统顶部菜单栏：PostDesk / File / Edit / View / Request / Collection / Window / Help），响应标准系统快捷键（`⌘N`, `⌘W`, `⌘S`, `⌘⏎` 发送, `⌘K` 搜索, `⌘I` 导入, `⌘,` 设置）。
2. **材质与层次（Vibrancy & Depth）**：
   - 左侧导航栏（Activity Rail + Collection Sidebar）在 macOS 上启用 `NSVisualEffectView`（`NSVisualEffectMaterialSidebar`），呈现原生半透明桌面透色效果；主编辑区采用实色高对比度画布（Light `#FFFFFF` / Dark `#1E1E1E`），与侧边栏形成自然的 1px hairline 分隔。
   - 右键菜单、环境选择器、Method 下拉与 CodeGen 浮层复用 `Glass`（`NSVisualEffectMaterialMenu` + 原生圆角与阴影）。
3. **macOS 15 控件细节**：
   - **Segmented Control** 风格用于切换 Body 类型、Pretty/Raw/Preview、Before request / After response。
   - **语义色与方法徽章**：遵循 macOS System Colors（`GET` 翠绿、`POST` 琥珀橙、`PUT` 蔚蓝、`PATCH` 紫罗兰、`DELETE` 珊瑚红、`WS/gRPC/MQTT/SSE` 专属柔和胶囊色），支持跟随系统 Accent Color 与浅色/深色自动切换。
   - **字体栈**：UI 采用 `.AppleSystemUIFont` / `SF Pro Text` / `PingFang SC`；URL 栏与代码区采用 `SF Mono` / `JetBrains Mono` / `Menlo`，URL 中的 `{{variable}}` 与 `:pathVar` 提供高亮着色与悬停弹窗查看/原地修改变量值。
4. **跨平台自适应**：
   - Windows 11：沿用 KeeDesk 的 `WindowsWindowDecorations` + Mica/Acrylic + 系统圆角（`DWMWA_WINDOW_CORNER_PREFERENCE`）。
   - Linux：沿用 `DesktopWindowChrome` 自动检测 GNOME/KDE/XFCE 窗口按钮方向与 CSD 圆角。

---

## 5. 平台支持矩阵与 GitHub Actions 发布配置（对齐 KeeDesk）

完全复刻 `KeeDesk` 的 `.github/workflows/` 与 `build/scripts/` 体系：

### 5.1 支持平台与产物矩阵

| 平台 | Runtime Identifier | Runner / 构建基线 | 打包产物 | 特殊配置 |
| :--- | :--- | :--- | :--- | :--- |
| **macOS Apple Silicon** | `osx-arm64` | `macos-latest` | `.dmg` (ULMO LZMA) + `.zip` (ditto) | `lipo -thin` 瘦身原生 dylib、由内向外 `codesign`、`notarytool` 公证 + `stapler` |
| **macOS Intel** | `osx-x64` | `macos-latest` (同机交叉发布) | `.dmg` (ULMO LZMA) + `.zip` (ditto) | 同上 |
| **Windows x64** | `win-x64` | `windows-2022` | `PostDesk_<ver>.win-x64.zip` | NativeAOT + SingleFile |
| **Windows 7 兼容** | `win7-x64` | `windows-2022` | `PostDesk_<ver>.win7-x64.zip` | `-p:Win7Compat=true` (`YY-Thunks` + `VC-LTL`) |
| **Windows ARM64** | `win-arm64` | `windows-2022` | `PostDesk_<ver>.win-arm64.zip` | NativeAOT + SingleFile |
| **Linux x64** | `linux-x64` | `ubuntu-latest` (`container: ubuntu:20.04`) | `.AppImage` / `.deb` (xz) / `.rpm` | glibc 2.31 基线 |
| **Linux ARM64** | `linux-arm64` | `ubuntu-24.04-arm` (`container: ubuntu:20.04`) | `.AppImage` / `.deb` (xz) / `.rpm` | glibc 2.31 基线 |

### 5.2 GitHub Actions 工作流文件规划

1. **`.github/workflows/ci.yml`**：`push` / `pull_request` 触发（忽略 `**.md` 与 `docs/**`），支持 `concurrency` 自动取消旧运行，读取 `VERSION` 并调用 `build.yml` + `macos.yml` 验证全平台 AOT 构建与单元测试。
2. **`.github/workflows/build.yml`**：可复用工作流，负责 Windows (`win-x64`, `win7-x64`, `win-arm64`) 与 Linux (`linux-x64`, `linux-arm64`) 的 AOT 发布、符号归档（`symbols.*`）与打包上传。
3. **`.github/workflows/macos.yml`**：可复用工作流，单台 Apple Silicon 构建 `osx-arm64` + `osx-x64`，支持无证书跳过签名/公证的渐进式 Secret 配置（`MACOS_CERT_P12_BASE64`, `APPLE_ID` 等）。
4. **`.github/workflows/release.yml`**：监听 `v*` tag，自动等待 `build` 与 `macos` 完成，从 `CHANGELOG.md` 提取对应版本说明，汇总全部 `package.*` 产物自动创建/更新 GitHub Release。

---

## 6. 双轨并行开发计划（Adjusted Roadmap）

为最大化研发效率并避免文件冲突，采用 **“统一底座 → 双轨并行（Codex 专攻静态 UI / 主线专攻核心引擎）→ 分批合龙联调”** 的协作模式：

### 目录与职责隔离边界

| 轨道 | 负责角色 | 独占修改目录 | 产出与验收标准 |
| :--- | :--- | :--- | :--- |
| **共享底座 & 合龙** | 主代理 | 根目录配置、`.github/`、`build/`、`PostDesk.sln`、`PostDesk.Generators`、合龙阶段的 ViewModel 注入 | 全解决方案零警告编译、全平台 NativeAOT 发布绿灯 |
| **A 轨（静态 UI）** | **Codex 子代理** | `src/PostDesk/`（`Assets/Branding/`、`Styles/`、`Controls/`、`Views/`、静态示例 `ViewModels/`） | 100% 对齐 `design/PostDesk.figcraft` 8 组画板、支持静态运行预览、全量编译期绑定 (`x:DataType`) 零反射 |
| **B 轨（核心功能）** | **主代理** | `src/PostDesk.Core/`、`src/PostDesk.Protocols/`、`src/PostDesk.Scripting/`、`tests/PostDesk.Tests/` | 完整协议、脚本、导入导出与代码生成引擎，通过 `CMACGM_APIs.postman_collection.json` 等自动化测试套件 |

---

### M1：统一工程底座与全平台 AOT CI 基线（主代理先行，✅ 已完成）
- [x] 初始化 `PostDesk.sln`、`global.json`、`NuGet.Config`、`VERSION`、`CHANGELOG.md` 与全部 5 个项目 + 测试项目骨架。
- [x] 移植 KeeDesk 的 `MacTitleBarInsets`（适配 40 px 顶栏）、`Glass`、`DesktopWindowChrome`、`BuildInfoGenerator` 与 `Roots.xml`。
- [x] 在 `PostDesk.Core` 中定义共享枚举与基础契约模型（协议类型、HTTP Method、Auth 类型、KeyValueItem、脚本事件类型等），确保 A/B 两轨无缝对接。
- [x] 配置全套 `.github/workflows/{ci,build,macos,release}.yml` 与 `build/scripts/*`，验证基础工程 `dotnet build`（0 警告 0 错误）与本地 Release NativeAOT 发布通过。

### M2：双轨并行冲刺（A 轨 UI × B 轨核心引擎同步推进）

#### Track A — 全量高保真静态 UI（Codex 子代理，✅ 已完成）
- [x] 从 `design/PostDesk.figcraft` 导出哑光红火箭图标资产（`app_icon_macos.png` 1024×1024 含 macOS 透明边距、`app_icon.png` / `app_ico.ico` Win/Linux 铺满版、`brand_mark_20.svg` / `brand_mark_20.png`）。
- [x] 实现 macOS 15 Sequoia 主题资源字典（`Palette.axaml`、`Compact.axaml`、`Icons.axaml`、`WindowChrome.axaml`）与中英文本地化词典（`Strings.zh.axaml` / `Strings.en.axaml`）。
- [x] 实现 **40 px 一体化跨平台主窗口**（macOS/Linux-Left 预留 78 px、Windows/Linux-Right 预留 138 px）及完整四区布局：Activity Rail + Collection 侧边栏、多标签 Request/Response 分栏、Bulk Edit / Scripts / Auth 面板、展开式 Console、底部状态栏。
- [x] 实现辅助界面静态视图：Code Snippet 右侧抽屉、cURL / Postman 导入弹窗、多协议调试视图骨架（gRPC / WebSocket / MQTT）以及设置窗口（含简体中文 / English 切换）。
- [x] 配合静态示例数据确保 `dotnet build PostDesk.sln` 0 警告 0 错误通过。

#### Track B — 核心功能引擎（主代理同步开发，✅ 已完成）
- [x] **存储与变量**：SQLite 本地持久化（Collections / Environments / Globals）、作用域变量解析器（`{{var}}` 与动态变量 `{{$...}}`）、Bulk Edit 双向解析器与 `:pathVar` 提取。
- [x] **HTTP 引擎与鉴权**：HTTP/1.1/2/3 执行器、Timing 耗时采集、Cookie 提取、SSL 控制、核心 Auth 鉴权计算器（Basic/Bearer/API Key/OAuth2/AWS SigV4/JWT）及三层请求流水线。
- [x] **脚本引擎（Jint 4.x 零反射沙箱）**：完整 `pm.*` API、异步 `pm.sendRequest` 队列、`pm.test` / `pm.expect` (Chai)、Collection → Folder → Request 三层继承执行链、`btoa/atob` 与 `console.*`。
- [x] **导入导出与代码生成**：cURL 词法解析器、Postman Collection v2.0/v2.1 / Environment / Globals / Data Dump 导入器、Postman v2.1 无损导出，以及对齐 Postman 的 31 种语言/库 CodeGen 引擎。
- [x] **自动化验收测试**：在 `PostDesk.Tests` 中直接导入并跑通 `/Users/percy/Downloads/CMACGM_APIs.postman_collection.json` 的解析、往返导出、OAuth `prerequest` 自动取 Token 缓存与 `test` 断言全流程（6/6 全部通过）。

### M3：首次合龙联调（HTTP + 脚本 + 导入导出 + 代码生成闭环，✅ 已完成）
- [x] 将 Track B 的核心服务（`RequestExecutionPipeline`、`PostDeskStore` SQLite、`CurlImporter`、`PostmanImporter`/`PostmanExporter`、`CodeGeneratorRegistry`、`BulkEditParser`）注入 Track A 交付的 Avalonia ViewModel。
- [x] 联调核心用户链路：导入 `CMACGM_APIs.postman_collection.json` / 地址栏粘贴 cURL 自动识别 → 切换环境与变量解析 → Bulk Edit 批量修改参数 → 发送真实请求并触发三层 Before/After 脚本与变量回写 → 查看 Pretty JSON 响应/Test Results/Console → 右侧抽屉一键生成 31 种语言/库代码。
- [x] 执行首次完整功能的 Release **NativeAOT** 编译与测试验证：`dotnet test PostDesk.sln` 6/6 全通过，NativeAOT 产单文件二进制 `PostDesk`（31 MB，业务代码零裁剪警告）。

### M4：全协议后端实现与 UI 接入（✅ 已完成）
- [x] **WebSocket & Socket.IO**：纯托管 `WebSocketSession` 与 `SocketIOClient`（Engine.IO v4 握手、Ping/Pong、Event Emit/监听）实装并接入 `ProtocolViewModel`。
- [x] **SSE & GraphQL**：`SseClient`（`text/event-stream` 流式解析）与 `GraphQLClient`（Query/Mutation/Introspection Schema 解析）实装并接入 UI。
- [x] **gRPC**：零反射 `.proto` 解析器、`DynamicProtoCodec`（JSON ↔ Protobuf WireFormat）与 HTTP/2 `GrpcDynamicClient` 实装并接入 UI。
- [x] **MQTT / SOAP / Kafka / MCP**：纯托管零反射 `MqttClientSession` (3.1.1/5.0)、`SoapWsdlClient` (WSDL 1.1 / SOAP 1.1 & 1.2)、`KafkaWireClient`（Metadata 发现）与 `McpClient`（STDIO / Streamable HTTP JSON-RPC 2.0）全部实装、接入左侧全量 10 协议入口并通过单元测试与 NativeAOT 校验。

### M5：集合运行器、细节打磨与 v1.0.0 正式发布（✅ 已完成）
- [x] **Collection Runner**：实现 `CollectionRunner`（按集合/文件夹顺序执行、多迭代、CSV/JSON 数据驱动、`IProgress` 实时汇报与 JSON 测试报告导出）并接入 `MainWindowViewModel`。
- [x] **体验与性能打磨**：大响应体（> 512 KB）UI 截断预览保护防止主线程卡顿、macOS 15 动效/快捷键/中英文本地化全部收尾。
- [x] **全平台打包验证**：通过 15/15 单元测试、Release NativeAOT 编译与本地 macOS `.app` / `App.icns` / `codesign --verify` / `.zip` / ULMO `.dmg` 端到端打包实测。

---

## 7. 关键技术风险与应对策略

| 风险点 | 潜在影响 | 应对方案 |
| :--- | :--- | :--- |
| **NativeAOT + `TrimMode=full` 裁剪破坏第三方库** | 运行时 `MissingMethodException` 或序列化失败 | M1 阶段即建立全平台 Release AOT CI；所有 JSON 使用 Source Generator；Jint 与 gRPC 均采用零反射设计；每次新增 NuGet 包必测 `dotnet publish -c Release` |
| **gRPC 动态 `.proto` 调用在 AOT 下无法使用反射/Emit** | 无法像传统工具一样动态编译 C# Stub | 自研基于 `CodedInputStream`/`CodedOutputStream` 的无反射 `DynamicProtoCodec`，直接按 `FileDescriptorProto` 在 JSON 与 Protobuf WireFormat 间转换 |
| **复杂 Postman 脚本（`pm.sendRequest` + 第三方模块）兼容度** | 存量集合脚本报错 | 以 `CMACGM_APIs.postman_collection.json` 及开源 Postman 测试集作为核心回归测试套件，内置事件循环等待所有异步回调与 `crypto-js`/`uuid`/`lodash` 垫片 |
| **AvaloniaEdit 与 Avalonia 12 + AOT 的兼容性** | 编辑器样式或文本渲染异常 | M2 首日即做 Avalonia 12 + NativeAOT PoC 验证；若存在兼容阻塞，立即在 `Roots.xml` 补齐裁剪规则或切换到轻量化原生高亮方案 |
| **超大响应体（如 20MB JSON）导致 UI 卡顿** | 编辑器冻结、内存飙升 | 响应体超过阈值（如 2MB）自动提示/切换为截断预览或只读虚拟化视图，格式化与搜索全部在后台线程异步执行 |
