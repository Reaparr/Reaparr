---
name: reaparr-pinia-store
description: Use when creating or updating Pinia stores in the Reaparr frontend (Nuxt/Vue/Pinia/RxJS stores). Overrides generic Pinia skills. Use for store setup, state, actions, getters, RxJS Observable flows, generated API endpoints, SignalR subscriptions, and HMR. All stores must follow the project's strict internal order, boilerplate, and naming conventions.
---

# Reaparr Pinia Store

Load `reaparr-frontend` first. This skill owns setup, action contracts, subscriptions, reset and reconciliation. Paths are relative to ClientApp. Use `src/store/downloadStore.ts` for live state, `src/store/integrationStore.ts` for request-backed refresh, and `src/store/globalStore.ts` for session ownership. Follow maintained code rather than copying a full store into a new feature.

## Strict Internal Order

Every store **must** declare its internals in this exact order — no exceptions:

1. `defaultState` constant
2. `state = reactive<IState>(cloneDeep(defaultState))`
3. Inter-store dependencies (`use*Store()` calls)
4. `const actions = { setup(), ..., $reset() }`
5. Private helper functions (plain `function` declarations, not inside `actions`)
6. `const getters = { ... }`
7. `return { ...toRefs(state), ...actions, ...getters }`
8. HMR block (`acceptHMRUpdate`)

Keep in-flight snapshot buffers, indexes and subscription handles scoped to the store instance, outside its public reactive state. Reset session-bound work explicitly (see `pendingSnapshot`). `$reset()` must also restore fresh state with `Object.assign(state, cloneDeep(defaultState))`. Check `globalStore.resetSessionState` for teardown and `setupDependencies` for startup; not every store needs a blocking initial fetch.

## API and stream ownership

- Use the configured `@api` singletons, generated `@dto` types and `@api-urls` route helpers. Check the actual response contract. A successful command may have no payload, and a failed result may arrive as a normal emission. Do not replace a failure with empty data or success.
- For request actions return the RxJS observable to the caller. Update state in `tap` on success and use `map` only for a required transformation. Avoid copying a collection back through the stream. Never both subscribe internally and return the same cold request for another subscription.
- Store-owned work such as SignalR refresh listeners needs an explicit lifetime. Follow the owning store's setup and teardown; check repeated setup, unsubscribe, logout and login. Keep component subscriptions with the component. Don't convert established observable flows to promises or copy the async session-reset exception into ordinary actions.
- Choose concurrency from the contract: `switchMap` for superseded reads, `concatMap` for ordered work; do not let a later click silently cancel a required write. Account for error and cancellation in busy-state cleanup, and ensure an obsolete response can't overwrite newer data. Keep refresh failures distinct from mutation failures.

## Refresh, Patch & Command Correctness

- **Downloads:** follow `reaparr-download-lifecycle` for the wire contract. `applyDownloadPatch` updates changing values on indexed nodes, preserving stable metadata. Keep its array-keyed index consistent with subtree deletion. `finishSnapshot` ignores superseded responses and replays buffered patches newer than the response watermark per server. Unknown nodes can require a new snapshot; don't loop on failed or cancelled reads. Reset sequence state on reconnect.
- **Actions:** start, stop, pause and restart rely on patches. Clear and delete request a snapshot only after success. Respect `deleteSelectedDownloads`' intersection with the IDs originally confirmed; never expand the target after a refresh. In `serverStore`, distinguish accepted server deletion from physical cleanup; test the later failure/recovery path, not just the immediate response.
- **Mutation:** use `splice` for a single replacement, `push` to append, and replace the array for a new authoritative list. Preserve unchanged objects when processing frequent patches. Use a plain function for a parameterized lookup, `computed` for reactive derived values, not a mirror of existing state.

## Naming & Registration

- Store export: `use<Name>Store` (e.g., `useServerStore`)
- Store ID: entry in `StoreNames` enum from `@interfaces` (e.g., `StoreNames.ServerStore`)
- File name: `<name>Store.ts` in `src/store/`
- Barrel export: add `export * from './<name>Store';` to `src/store/index.ts`

Check aliases in `nuxt.config.ts`. For test design follow `reaparr-frontend-unit-tests`: count actual requests, delay a response past a newer event and check state after reset where relevant.
