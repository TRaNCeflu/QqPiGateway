# Hook Guidelines

> How hooks are used in this project.

---

## Overview

**This project currently has NO frontend.** Hook guidelines apply when
a frontend is added.

Expected patterns:
- Use **React Query / TanStack Query** for server-state fetching (gateway status, metrics).
- Use built-in `useState` / `useReducer` for local UI state.
- Custom hooks should be prefixed with `use` and suffixed with the resource name.

---

## Naming Conventions

| Hook Pattern | Example |
|-------------|---------|
| Data fetching | `useGatewayStatus()` |
| Subscription | `useWebSocket()` |
| Form state | `useAuthForm()` |
| Timers/intervals | `usePolling(interval)` |
