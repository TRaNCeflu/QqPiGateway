# Type Safety

> Type safety patterns in this project.

---

## Overview

**This project currently has NO frontend.** When a frontend is added,
it will use **TypeScript** in strict mode.

---

## Expected Conventions

- `strict: true` in `tsconfig.json`
- No `any` — use `unknown` + type narrowing when type is truly unknown.
- Prefer `interface` over `type` for object shapes that may be extended.
- Shared types between backend and frontend should live in a `shared/types/` directory.
- API response types should be defined once and reused, not repeated per component.

---

## Forbidden Patterns

| Pattern | Alternative |
|---------|-------------|
| `as any` | Proper type narrowing or `zod` runtime validation |
| `// @ts-ignore` | Fix the type or use `// @ts-expect-error` with a comment |
| `as` type assertions on API responses | Runtime validation with `zod` |
