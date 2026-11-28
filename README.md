<div align="center">

<img src="src/PostDesk/Assets/Branding/app_icon_macos.png" alt="PostDesk Logo" width="128" height="128" />

# PostDesk

**Local-first, fast, lightweight cross-platform API client & workspace**

No account required, no forced cloud sync. Debug all major protocols in a compact native desktop workbench with seamless compatibility for your existing Postman collections and scripts.

<p>
  <a href="https://github.com/pengpercy/PostDesk/releases/latest"><img src="https://img.shields.io/github/v/release/pengpercy/PostDesk?style=flat-square&amp;color=E0342F" alt="Latest Release" /></a>
  <img src="https://img.shields.io/badge/Protocols-HTTP%20%7C%20GraphQL%20%7C%20gRPC%20%7C%20WS%20%7C%20MQTT%20%7C%20SSE%20%7C%20Kafka%20%7C%20MCP-334155?style=flat-square" alt="Protocols" />
  <img src="https://img.shields.io/badge/Platform-macOS%20%7C%20Windows%20%7C%20Linux-475569?style=flat-square" alt="Platforms" />
  <a href="https://github.com/pengpercy/PostDesk/actions"><img src="https://img.shields.io/github/actions/workflow/status/pengpercy/PostDesk/ci.yml?style=flat-square&amp;label=CI" alt="CI Status" /></a>
</p>

<p>
  <strong>English</strong> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p>
  <a href="https://github.com/pengpercy/PostDesk/releases/latest">Download</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#key-features">Features</a> ·
  <a href="#supported-protocols">Protocols</a> ·
  <a href="#keyboard-shortcuts">Shortcuts</a>
</p>

</div>

---

## Overview

PostDesk is built for developers who debug APIs every day: launch instantly with zero sign-in walls. All collections, environments, secret variables, and request history stay strictly on your local machine—no mandatory accounts, no upsell banners, and no forced third-party cloud uploads.

It preserves familiar Postman workflows while adopting a more compact, unified titlebar and multi-pane layout that dedicates more screen space to request parameters and response payloads, tailored natively for macOS, Windows, and Linux.

---

## Screenshots

### Main Workspace (Light & Dark Mode)

Left collection tree, unified multi-tab titlebar, and resizable split panes; dark mode highlights Bulk Edit for parameters and the expandable live debug console at the bottom.

| Light Mode | Dark Mode (Bulk Edit & Console) |
| :---: | :---: |
| ![PostDesk Light Workspace](docs/screenshots/workspace-light.png) | ![PostDesk Dark Workspace](docs/screenshots/workspace-dark.png) |

### Multi-Language Code Generation & Multi-Protocol Workbench

Toggle the right-side Code Snippet drawer to generate code in 30+ languages and HTTP libraries in real time, or switch seamlessly between HTTP, gRPC, WebSocket, MQTT, and other protocols within the same workspace.

| Code Snippet Drawer | Multi-Protocol View (gRPC / WebSocket / MQTT) |
| :---: | :---: |
| ![Code Snippet Drawer](docs/screenshots/code-snippet.png) | ![Multi-Protocol View](docs/screenshots/protocols.png) |

---

## Key Features

### Familiar Workflow, Higher Information Density
- **Unified Compact Titlebar**: Window controls, drag-to-reorder request tabs, workspace switcher, and environment picker live in a single 40 px bar—leaving maximum vertical room for requests and responses.
- **Flexible Panes**: One-click switch between stacked and side-by-side layouts, plus a drag-resizable sidebar and collapsible debug console.
- **Bulk Edit Parameters**: Seamless two-way sync between Key-Value tables and `key:value` bulk text for query params, headers, form fields, and environments—supporting `//` line disabling while preserving descriptions, plus automatic `:pathParam` detection.
- **Native HTML Preview & Virtualized Code View**: Renders HTML responses via native OS WebViews (macOS `WKWebView`, Windows `WebView2`, Linux `WebKitGTK`) with zero bundled browser bloat, and uses a virtualized code surface for smooth large-payload inspection.

### Effortless Migration of Existing API Assets
- **Direct Postman Import & Export**: Import Postman Collection v2.0 / v2.1, Environments, Globals, and full data dumps (JSON / ZIP), and export cleanly back to standard Postman Collection v2.1.
- **Paste-to-Import cURL**: Paste multi-line cURL commands in the Import dialog—or paste `curl ...` directly into the URL bar to auto-populate method, URL, headers, auth, and body.

### Full Postman Scripting & Automated Runs
- **Pre-request & Post-response Scripts**: Supports three-level script inheritance (Collection / Folder / Request) with `pm.variables`, `pm.collectionVariables`, `pm.environment`, `pm.globals`, `pm.request`, `pm.response`, `pm.test`, `pm.expect`, and `console.log`.
- **Async Sub-Requests & Auto Auth**: Use `pm.sendRequest` in `Before request` scripts to fetch and cache OAuth tokens automatically.
- **Collection Runner**: Run collections or folders sequentially with multiple iterations, CSV / JSON data-driven testing, and exportable test reports.

### Code Generation for 30+ Languages & Libraries
- Real-time snippet generation for **cURL, HTTPie, Wget, C# (HttpClient / RestSharp), Python (Requests / http.client), Go, JavaScript (Fetch / XHR / jQuery), Node.js (Axios / Native), Java (OkHttp / HttpClient / Unirest), Kotlin, Swift, Objective-C, PHP (cURL / Guzzle), Rust (Reqwest), Ruby, Dart (http / dio), C (libcurl), PowerShell, R, Clojure, OCaml, Raw HTTP**, and more.
- Configurable indentation, redirect behavior, short/long CLI flags, sensitive header redaction, and variable placeholder retention.

### Rich Authentication, Per-Request Controls & Native Experience
- Built-in authentication: Inherit from parent, Bearer Token, Basic Auth, API Key, OAuth 2.0, OAuth 1.0, Digest, AWS Signature v4, JWT Bearer, Hawk, NTLM, and Akamai EdgeGrid.
- 13 per-request HTTP settings (HTTP version, SSL verification, redirect policies, Referer, cookies, URL encoding, response size limits, timeouts) and built-in GitHub Releases auto-update.
- Light, Dark, and Match System themes; English, Simplified Chinese, and Match System language; native window decorations, caption-button placement (left/right on Linux), and platform shortcuts across macOS, Windows, and Linux.

---

## Supported Protocols

| Category | Protocols |
| :--- | :--- |
| **HTTP & Web APIs** | HTTP/1.1, HTTP/2, HTTP/3, GraphQL (with Schema Introspection), SOAP / WSDL |
| **Real-time & Streaming** | WebSocket, Socket.IO (v2 / v3 / v4), SSE (Server-Sent Events) |
| **Microservices & Messaging** | gRPC (`.proto` parsing & streaming), MQTT (3.1.1 / 5.0), Kafka |
| **AI Tooling** | MCP (Model Context Protocol, local STDIO & remote HTTP) |

---

## Keyboard Shortcuts

| Shortcut (macOS / Windows & Linux) | Action |
| :--- | :--- |
| `⌘⏎` / `Ctrl+Enter` | Send active request |
| `⌘N` / `Ctrl+N` | New request tab |
| `⌘W` / `Ctrl+W` | Close active tab |
| `⌘S` / `Ctrl+S` | Save active request |
| `⌘K` / `Ctrl+K` | Open global quick search |
| `⌘I` / `Ctrl+I` | Open import dialog (cURL / Postman files) |
| `⌘,` / `Ctrl+,` | Open settings |

---

## Building from Source

```bash
dotnet test PostDesk.sln
dotnet run --project src/PostDesk/PostDesk.csproj
```
