# Component Guidelines

> How components are built in this project.

---

## Overview

**This project currently has NO frontend.** Component guidelines apply when
a frontend is added (expected: React + TypeScript + Tailwind CSS).

---

## General Principles (Future)

- **Single responsibility**: One component, one concern. Split when a component
  has multiple unrelated features.
- **Props interface**: Define and export `ComponentNameProps` interface for every component.
- **Composition over configuration**: Prefer `children` and render props over boolean flags.
- **No inline styles**: Use Tailwind utility classes or CSS modules.

---

## Common Mistakes

- Adding frontend code before the backend gateway is stable.
- Over-abstracting UI components before patterns emerge (3+ repetitions).
