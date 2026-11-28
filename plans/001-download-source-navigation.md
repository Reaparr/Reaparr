# Plan 001: Jump from Downloads to the exact source media

**Issue:** [Reaparr #690](https://github.com/Reaparr/Reaparr/issues/690) · **Baseline:** `f6d5ed77c` · **Status:** Ready for implementation

Download titles link directly to the existing source detail page. Season, episode, album, track, and file rows open their containing root media. Rows without a known source show plain text. No lookup on click, dialog, toast, child highlight, or detail-page error changes.

## 1. Carry durable source identity through Downloads

- The HTTP snapshot carries the source library ID and the root’s internal Reaparr media ID on each row. Resolve only root catalog IDs, scoped by media type, server, library, and rating key. Descendant rows inherit the resolved root within the same server and library.
- Populate the IDs only when building the HTTP snapshot. SignalR continues to serialize its existing progress-only payloads. Updates to progress leave the IDs on existing rows alone; unknown patch rows already trigger a fresh snapshot.

## 2. Render one title affordance on both layouts

- In `src/AppHost/ClientApp/src/components/Views/Downloads/DownloadsTable.vue`, both the desktop `#cell-title` slot and the mobile card title currently render `QText`. Reuse one title component or equivalent shared rendering. For known destinations use a native router link with text, a decorative link icon, visible focus styling, and a stable `data-cy` selector keyed by task ID. Preserve existing title selectors where tests use them. Stop propagation without preventing normal link activation; do not wrap the row, checkbox, expander, or action buttons.
- Render unavailable sources as plain text in Downloads.
- Push the detail route onto browser history. When the previous entry is Downloads, the media overview bar’s Back button must use browser history too, preserving the original Downloads URL. Keep normal library back behavior for other entry points.

## 3. Open existing detail routes

- Reuse `Convert.mediaTypeToDetailsPath` with the root type, library ID, and internal media ID. Use the normal detail URL without query parameters or a lookup on click.

## Verification gates

- **Backend:** Verify the HTTP snapshot retains the source show and library IDs for the root, season, episode, and episode file.
- **Cypress:** Verify direct source navigation, browser and overview-bar Back, plain text without a notification for unavailable sources, and mobile episode navigation to the containing show without a query string.
- **Scope:** leave library overviews, filter/sort preferences, `scrollIndex`, and overview caches unchanged. No Plex Web, integration attribution, source column, separate button, route structure change, cached title retention, or live Plex lookup. If historical tasks cannot prove a parent, report the data gap and fail safely instead of matching by display title.

### Photo source data gap

Photo download rows do not retain an originating album, so they remain plain text rather than linking to a guessed album.
