---
name: reaparr-frontend-components
description: Use after reaparr-frontend for Reaparr Vue components, pages, composables, responsive layouts, list performance, Quasar and PrimeVue controls, props, emits, subscriptions and styling.
---

# Reaparr Frontend Component Standards

Load `reaparr-frontend` first for runtime, imports, logging and verification. Load `reaparr-pinia-store` when changing shared state or requests.

## Before adding a component

- Check neighboring views and `src/components/Common` and `src/components/Buttons` for an existing control with the right interaction, loading and disabled behavior. Extend it only when the behavior is genuinely shared. Keep view-specific details local.
- Follow the configured SFC order (template, TypeScript setup, optional SCSS). `BaseButton.vue` is a legacy render function, not a template for new code.
- Use registered Nuxt imports such as `ref`, `computed`, `useRoute` and `useI18n`; check `nuxt.config.ts` and generated declarations rather than assuming every nested helper is registered. Import `get`/`set` explicitly from `@vueuse/core`, `useSubscription` from `@vueuse/rxjs`, and the RxJS operators, types and utilities you actually use. Do not confuse a DTO's `result.value` with a Vue ref.

## Props and Emits

### Props with defaults

```ts
withDefaults(defineProps<{
  label: string
  disabled?: boolean
  cy?: string
}>(), {
  disabled: false,
  cy: undefined,
})
```

### Emits — call-signature style

```ts
const emit = defineEmits<{
  (e: 'confirm'): void
  (e: 'cancel'): void
  (e: 'update:modelValue', value: string): void
}>()
```

### TypeScript types

- **Inline** for single-use component props.
- **Shared** types go in `src/types/props/` (`@props` alias) or `src/types/interfaces/` (`@interfaces` alias).

## State and subscriptions

- Keep temporary input, open/closed state and view formatting in the component. Prefer props and typed emits within a component tree; use existing store actions across views. Don't copy legacy event buses or fetch again on mount when setup already owns the data.
- Keep a store reference and read its properties directly. If destructuring reactive state or getters, use [Pinia's `storeToRefs`](https://pinia.vuejs.org/core-concepts/#Destructuring-from-a-Store); actions can be destructured directly. Verify a later replacement or reset reaches the view. A `computed` should derive something, not just rename a field.
- Register component-owned subscriptions through `useSubscription`. Check unmount, duplicate submissions and stale responses; bind loading and error state to the right attempt. Do not dispose of store-owned listeners when one view closes.

## Styling

- Prefer Quasar utility classes (`q-pa-md`, `text-primary`, `row`, `col`, etc.) for layout and spacing.
- Use `<style lang="scss">` for custom styles.
- Quasar CSS variables (`$primary`, `$secondary`, etc.) are globally injected.
- Project SCSS variables **must be explicitly imported** in each `<style>` block:

```vue
<style lang="scss">
@use '@/assets/scss/variables.scss' as *;

.my-component {
  color: $custom-color;
}
</style>
```

---

## UI Library Priority

1. **Quasar first** — buttons, forms, dialogs, layout, lists.
2. **PrimeVue** for specific gaps — `DataTable`, `TreeSelect`, charts, etc.

Do not mix both for the same UI pattern.

---

## Form Validation

Use Quasar's built-in approach — `QForm` with `:rules` on inputs:

```vue
<QForm @submit="onSubmit">
  <QInput
    v-model="email"
    :rules="[val => !!val || t('validation.required')]"
  />
</QForm>
```

---

## Browser test selectors

Expose an optional `cy` prop on reusable controls that need targeting and bind `:data-cy="cy"` to the intended root or interactive element. Use stable static `data-cy` for a single target. Keep selectors distinct across repeated rows and responsive layouts.

## Splitting components

Extract a cohesive section with independent interactions, repeated markup or a clear input/output contract. Several unrelated sections are a cue to inspect responsibilities, not a quota. Avoid splitting a short, readable interaction into forwarding layers. Share reusable reactive behavior in `src/composables/`, not a second store.

## File Naming

- PascalCase `.vue` files: `ConfirmationDialog.vue`, `MediaOverview.vue`.
- Organized by domain under `src/components/` subdirectories.

---

## Responsive & Narrow Rows

Use Quasar breakpoints (`$q.screen`) when the interaction needs a different layout. Keep the same essential actions and status visible on small screens. Account for long translations, truncated names, keyboard access and scrolling; don't duplicate subscriptions or requests for hidden variants.

See `src/components/Views/Downloads/DownloadsTable.vue` — the desktop `QTreeTable` renders only when `!$q.screen.lt.md`, while `$q.screen.lt.md` renders a `QVirtualScroll` of `download-card` rows (`:virtual-scroll-item-size` for stable row height). Keep the mobile rows compact (small icons, short metrics, one action row) rather than scaling the desktop columns.

---

## Stable Node Identity & Memoization

For list/tree components driven by live-updating state:

- **Key nodes by their stable DTO `id`**, never by a derived, positional, or tick-derived value. In `DownloadsTable.vue`, `mapToTreeNode` sets `key: node.id` from `DownloadProgressDTO`.
- Preserve unchanged node references across progress ticks. `DownloadsTable.vue` uses `treeNodeCache` and `treeNodeListCache` for hot mappings. Check exactly what invalidates an entry, including children and replacement arrays, before extending these caches. Don't add memoization to an ordinary list without evidence.
- Keep selection, expansion and context actions tied to the correct item after filter, refresh, reorder or deletion. A confirmed selection must not silently grow while a dialog is open.
