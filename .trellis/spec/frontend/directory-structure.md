# Directory Structure

> How frontend code is organized in this project.

---

## Overview

**This project currently has NO frontend.**

QqPiGateway is a console-hosted .NET backend gateway with no web UI.
If a frontend is added in the future (e.g., a web dashboard for monitoring
gateway status), organize it under:

```
QqPiGateway/frontend/
├── src/
│   ├── components/       # Reusable UI components
│   ├── pages/            # Route-level page components
│   ├── hooks/            # Custom React hooks
│   ├── services/         # API client layer
│   ├── types/            # TypeScript type definitions
│   └── utils/            # Shared utilities
├── public/
├── package.json
└── tsconfig.json
```

---

## Module Organization

Future frontend code should follow standard **React + TypeScript** conventions
with feature-based grouping under `src/features/`.

---

## Naming Conventions

| Item | Convention | Example |
|------|-----------|---------|
| Components | PascalCase | `GatewayStatusCard.tsx` |
| Hooks | camelCase, `use` prefix | `useGatewayStatus.ts` |
| Services | camelCase | `qqApiService.ts` |
| Types | PascalCase | `GatewayMetrics.ts` |
| Utilities | camelCase | `formatDuration.ts` |

---

## Examples

(No examples yet — add when frontend code exists.)
