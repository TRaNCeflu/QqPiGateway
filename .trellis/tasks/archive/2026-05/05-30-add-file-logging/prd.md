# 添加文件日志

## Goal
为项目添加持久化文件日志功能，当前只有控制台输出，程序关闭后日志丢失。

## Current State
- 使用 `Host.CreateDefaultBuilder` 默认日志
- 只有 Console Provider
- 无文件日志、无日志轮转、无持久化

## Options

**方案 A: Serilog**
- `.NET` 生态最流行的结构化日志库
- 支持按天/按大小滚动，日志级别过滤
- NuGet: `Serilog`, `Serilog.Extensions.Hosting`, `Serilog.Sinks.File`
- 与现有 `ILogger<T>` 无缝集成

**方案 B: .NET 内置文件日志**
- `Microsoft.Extensions.Logging.Configuration` + 自定义 FileLogger
- 更轻量，无第三方依赖
- 但缺少滚动、格式化等能力

## Acceptance Criteria
- [ ] 日志写入文件，不丢失
- [ ] 日志文件自动按天滚动
- [ ] 不影响现有控制台输出
- [ ] `dotnet build` 通过
