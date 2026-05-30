# State Management

> How state is managed in this project.

---

## Overview

**This project currently has NO frontend.** State management patterns should
be decided when a frontend is added.

Recommended approach:
- **Server state**: TanStack Query (React Query) — caching, refetch, optimistic updates.
- **Global client state**: Zustand or React Context — only for truly global state (auth, theme).
- **Local state**: `useState` / `useReducer` — keep state close to where it's used.

---

## Decision Record

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Server state library | TanStack Query | Best-in-class caching, refetch, retry |
| Global state | Zustand (lightweight) | Simpler than Redux, no boilerplate |
| Form state | React Hook Form | Performant, minimal re-renders |
