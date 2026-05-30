# Backend Development Guidelines

> Best practices for backend development in this project.

---

## Overview

This is a **.NET 8+ ASP.NET Core** console-hosted gateway application
(QqPiGateway). It bridges **QQ Bot API** (official WebSocket + REST) with
**pi coding agent** (RPC mode). The backend is entirely async-first,
network-resilient C#.

Tech stack:
- **Runtime**: .NET 8+ / C# 12
- **Hosting**: Microsoft.Extensions.Hosting (console)
- **Networking**: System.Net.WebSockets.Client, HttpClient
- **Logging**: Microsoft.Extensions.Logging (structured)
- **Serialization**: System.Text.Json (source generators for AOT readiness)

---

## Guidelines Index

| Guide | Description | Status |
|-------|-------------|--------|
| [Directory Structure](./directory-structure.md) | Module organization and file layout | ✅ Filled |
| [Database Guidelines](./database-guidelines.md) | ORM patterns, queries, migrations | ✅ Filled (noted: no DB in current scope) |
| [Error Handling](./error-handling.md) | Error types, handling strategies | ✅ Filled |
| [Quality Guidelines](./quality-guidelines.md) | Code standards, forbidden patterns | ✅ Filled |
| [Logging Guidelines](./logging-guidelines.md) | Structured logging, log levels | ✅ Filled |
| [Pi RPC Client](./pi-rpc-client.md) | Sub-process lifecycle, JSONL protocol, second-prompt hang fix | ✅ Filled |

---

## Pre-Development Checklist

Before writing code in the backend layer, ensure you've read:

- [ ] **[Directory Structure](./directory-structure.md)** — know where files go
- [ ] **[Error Handling](./error-handling.md)** — understand the exception hierarchy and recovery patterns
- [ ] **[Quality Guidelines](./quality-guidelines.md)** — review forbidden patterns

---

## Quality Check

Before submitting backend code, verify:

- [ ] All async methods propagate `CancellationToken`
- [ ] Structured logging used (no string interpolation)
- [ ] No secrets hardcoded
- [ ] `HttpClient` via `IHttpClientFactory`
- [ ] Specific exception types used
- [ ] `dotnet build` succeeds with `TreatWarningsAsErrors`
