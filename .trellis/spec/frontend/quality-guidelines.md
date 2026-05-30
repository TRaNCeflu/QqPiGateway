# Quality Guidelines

> Code quality standards for frontend development.

---

## Overview

**This project currently has NO frontend.** Quality guidelines below apply
when a frontend is added.

---

## Required Tooling

| Tool | Purpose |
|------|---------|
| TypeScript (`strict`) | Type safety |
| ESLint | Code quality rules |
| Prettier | Consistent formatting |
| Vitest | Unit testing |
| Playwright | E2E testing (optional) |

---

## Forbidden Patterns

- `any` type — prefer `unknown` or proper interfaces
- `// @ts-ignore` — use `// @ts-expect-error` with documented reason
- Inline styles (exception: dynamic values like CSS custom properties)
- Direct DOM manipulation in React components

---

## Testing Requirements

- Every hook should have a unit test (Vitest + @testing-library/react-hooks)
- Page-level components should have smoke tests (renders without crash)
- API integration logic should be tested with mocked fetch/axios

---

## Code Review Checklist

- [ ] TypeScript strict mode violations? (no `any`, no `@ts-ignore`)
- [ ] Components split at right granularity?
- [ ] Hooks follow `use` naming convention?
- [ ] No unnecessary re-renders (memo, useMemo, useCallback used where needed)?
- [ ] ESLint passes with 0 warnings?
- [ ] Responsive design considered?
