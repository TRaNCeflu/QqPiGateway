# Frontend Development Guidelines

> Best practices for frontend development in this project.

---

## Overview

**This project currently has NO frontend.**

QqPiGateway is a console-hosted .NET backend gateway. Frontend guidelines
are pre-populated as scaffolding for when a web dashboard or management UI
is added in the future.

When a frontend is added, expected tech stack:
- **Framework**: React 18+ with TypeScript (strict mode)
- **Build tool**: Vite
- **Styling**: Tailwind CSS
- **State**: TanStack Query (server) + Zustand (global)
- **Testing**: Vitest + @testing-library/react

---

## Guidelines Index

| Guide | Description | Status |
|-------|-------------|--------|
| [Directory Structure](./directory-structure.md) | Module organization and file layout | ✅ Filled (scaffold) |
| [Component Guidelines](./component-guidelines.md) | Component patterns, props, composition | ✅ Filled (scaffold) |
| [Hook Guidelines](./hook-guidelines.md) | Custom hooks, data fetching patterns | ✅ Filled (scaffold) |
| [State Management](./state-management.md) | Local state, global state, server state | ✅ Filled (scaffold) |
| [Quality Guidelines](./quality-guidelines.md) | Code standards, forbidden patterns | ✅ Filled (scaffold) |
| [Type Safety](./type-safety.md) | Type patterns, validation | ✅ Filled (scaffold) |
