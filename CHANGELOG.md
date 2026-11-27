# Changelog

## 0.1.0

首个公开发布版本，提供本地优先、无账号绑定的跨平台 API 调试体验：

- **紧凑原生工作台**：40 px 一体化跨平台顶栏，支持浅色 / 深色 / 跟随系统主题、简体中文与 English 界面，适配 macOS、Windows 及 Linux（左右窗口按钮自动兼容）。
- **多协议支持**：覆盖 HTTP (1.1/2/3)、GraphQL、gRPC、WebSocket、Socket.IO、SSE、MQTT (3.1.1/5.0)、SOAP/WSDL、Kafka 与 MCP。
- **Postman 兼容迁移**：支持导入 Postman Collection v2.0/v2.1、Environment、Globals、全量备份文件及 cURL（支持地址栏粘贴自动识别），支持无损导出 Postman v2.1。
- **参数批量编辑与变量系统**：支持 Key-Value 表格与 Bulk Edit 双向同步、`:pathVar` 自动识别、多级变量作用域与动态变量。
- **脚本与批量运行**：支持 Collection / Folder / Request 三层 Before request 与 After response 脚本（兼容 `pm.*`、`pm.sendRequest`、`pm.test`、`pm.expect`）及 Collection Runner（支持 CSV/JSON 数据驱动）。
- **代码生成**：支持 30+ 种主流编程语言与客户端库代码实时生成与一键复制。
