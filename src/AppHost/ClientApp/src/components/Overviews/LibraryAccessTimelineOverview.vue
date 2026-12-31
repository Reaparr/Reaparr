<template>
	<QSection
		:header="t('components.library-access-timeline.chart.title')"
		class="library-access-timeline-page-scroll"
		data-cy="library-access-timeline-overview">
		<div class="library-access-timeline-layout">
			<div class="library-access-timeline-filters">
				<q-card class="q-pa-md">
					<QRow
						align="center"
						class="q-col-gutter-md">
						<QCol
							cols="12"
							md="4">
							<q-select
								v-model="selectedServerId"
								:data-cy="'library-access-timeline-server-filter'"
								emit-value
								map-options
								clearable
								dense
								filled
								:label="t('components.library-access-timeline.filters.server')"
								:options="serverOptions"
								@virtual-scroll="positionFilterMenu" />
						</QCol>
						<QCol
							cols="12"
							md="4">
							<q-select
								v-model="selectedLibraryId"
								:data-cy="'library-access-timeline-library-filter'"
								emit-value
								map-options
								clearable
								dense
								filled
								:disable="!hasSelectedServer"
								:label="t('components.library-access-timeline.filters.library')"
								:options="libraryOptions"
								@virtual-scroll="positionFilterMenu" />
						</QCol>
						<QCol
							cols="12"
							md="4">
							<QRow class="q-gutter-sm">
								<q-btn-toggle
									v-model="selectedZoomPreset"
									:data-cy="'library-access-timeline-zoom-filter'"
									dense
									spread
									unelevated
									:options="zoomOptions" />
							</QRow>
						</QCol>
					</QRow>
				</q-card>
			</div>

			<div class="library-access-timeline-scroll-region">
				<div class="q-pa-md library-access-timeline-scroll-card">
					<div
						class="library-access-timeline"
						data-cy="library-access-timeline-chart">
						<LibraryAccessGanttChart
							v-if="timelineStore.timelineIntervals.length > 0"
							cy="library-access-timeline-gantt"
							:intervals="timelineStore.timelineIntervals"
							:selected-row-id="timelineStore.selectedRowId"
							:zoom-preset="timelineStore.zoomPreset"
							@select-row="selectRow" />
						<QText
							v-else
							align="center"
							class="q-pa-xl"
							:value="t('components.library-access-timeline.chart.empty')" />
					</div>
				</div>
			</div>

			<!-- Current-state table removed per UX request (duplicate information). -->
		</div>
	</QSection>
</template>

<script setup lang="ts">
import { get } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { orderBy } from 'lodash-es';
import type { QSelectProps } from 'quasar';
import { useLibraryAccessTimelineStore, useLibraryStore, useServerStore, useSettingsStore } from '@store';
import type { LibraryAccessTimelineZoomPreset, NameCategory } from '@store';
import { SortDirection } from '@dto';
import { getSortOrder } from '@composables';

const zoomOptions: { label: string; value: LibraryAccessTimelineZoomPreset }[] = [
	{ label: '7d', value: '7d' },
	{ label: '30d', value: '30d' },
	{ label: '90d', value: '90d' },
	{ label: 'All', value: 'All' },
];

const { t } = useI18n();
const serverStore = useServerStore();
const libraryStore = useLibraryStore();
const timelineStore = useLibraryAccessTimelineStore();
const settingsStore = useSettingsStore();
const telemetry = useTelemetry();

const selectedServerId = computed({
	get: () => timelineStore.filters.plexServerId ?? null,
	set: (value: number | null) => {
		timelineStore.setServer(value);
		telemetry.timelineServerChanged(value);
		timelineStore.setLibrary(null);
	},
});
const selectedLibraryId = computed({
	get: () => timelineStore.filters.plexLibraryId ?? null,
	set: (value: number | null) => {
		timelineStore.setLibrary(value);
		telemetry.timelineLibraryChanged(value);
	},
});
const selectedZoomPreset = computed({
	get: () => timelineStore.zoomPreset,
	set: (value: LibraryAccessTimelineZoomPreset) => {
		timelineStore.setZoomPreset(value);
		telemetry.timelineZoomChanged(value);
		applyZoomPreset(value);
	},
});
const hasSelectedServer = computed(() => timelineStore.filters.plexServerId !== null);
function sortedOptions(names: Map<number, string>, category: NameCategory) {
	return orderBy(Array.from(names, ([value, label]) => ({ value, label })),
		[(option) => option.label.toLocaleLowerCase(), (option) => option.value],
		[getSortOrder(SortDirection.Asc), getSortOrder(SortDirection.Asc)])
		.map(({ value, label }) => ({ value, label: settingsStore.displayName(category, value, label) }));
}
const serverOptions = computed(() => {
	const names = new Map<number, string>();
	for (const event of timelineStore.timeline.events) {
		if (event.plexServerId != null && event.plexServerName) {
			names.set(event.plexServerId, event.plexServerName);
		}
	}
	for (const server of get(serverStore.getVisibleServers)) {
		names.set(server.id, settingsStore.getServerSettings(server.machineIdentifier)?.plexServerName || server.name);
	}
	return sortedOptions(names, 'server');
});
const libraryOptions = computed(() => {
	if (!timelineStore.filters.plexServerId) {
		return [];
	}

	const serverId = timelineStore.filters.plexServerId;
	const names = new Map<number, string>();
	const inWindow = new Set(timelineStore.filteredLibraryIdsForSelectedServer);
	for (const event of timelineStore.timeline.events) {
		if (event.plexServerId === serverId && event.plexLibraryId != null && event.plexLibraryName
			&& (inWindow.has(event.plexLibraryId) || event.plexLibraryId === selectedLibraryId.value)) {
			names.set(event.plexLibraryId, event.plexLibraryName);
		}
	}
	for (const library of libraryStore.getLibrariesByServerId(serverId)) {
		if (!inWindow.size || inWindow.has(library.id) || library.id === selectedLibraryId.value)
			names.set(library.id, library.title);
	}
	return sortedOptions(names, 'library');
});

const positionFilterMenu: QSelectProps['onVirtualScroll'] = ({ index, ref: select }) => {
	if (index === 0) {
		select.updateMenuPosition();
	}
};

function selectRow(rowId: string): void {
	telemetry.timelineRowSelected(rowId);
	timelineStore.selectRow(rowId);
}
function applyZoomPreset(zoomPreset: LibraryAccessTimelineZoomPreset) {
	if (zoomPreset === 'All') {
		timelineStore.setDateRange(null, null);
		return;
	}

	const days = Number.parseInt(zoomPreset.replace('d', ''), 10);
	const toUtc = new Date();
	toUtc.setHours(23, 59, 59, 999);
	const fromUtc = new Date(toUtc);
	fromUtc.setDate(toUtc.getDate() - (days - 1));
	fromUtc.setHours(0, 0, 0, 0);
	timelineStore.setDateRange(fromUtc.toISOString(), toUtc.toISOString());
}

onMounted(() => {
	applyZoomPreset(timelineStore.zoomPreset);
	useSubscription(timelineStore.refreshTimeline().subscribe());
});
</script>

<style lang="scss">
@use '@/assets/scss/variables.scss' as *;

.library-access-timeline-page-scroll {
  height: calc(100vh - 6.5rem);
  overflow: hidden;
  align-items: stretch !important;

  > [class*='col-'] {
    height: 100%;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }

  > [class*='col-'] > .q-mx-md {
    flex: 0 0 auto;
  }

  > [class*='col-'] > .q-pa-md {
    min-height: 0;
    flex: 1 1 auto;
    display: flex;
  }
}

.library-access-timeline-layout {
  min-height: 0;
  flex: 1 1 auto;
  display: grid;
  grid-template-rows: auto minmax(0, 1fr);
  gap: 1rem;
  min-width: 0;
  width: 100%;
}

.library-access-timeline-filters {
  position: sticky;
  top: 0;
  z-index: 1;
  background: $dark-lg-background-color;
  backdrop-filter: blur(6px);
  min-width: 0;
  width: 100%;
}

.library-access-timeline-scroll-region {
  min-height: 0;
  overflow: hidden auto;
  padding-right: 0.25rem;
  min-width: 0;
  max-width: 100%;
}

.library-access-timeline-scroll-card {
  min-height: 18rem;
}
@media (max-width: $breakpoint-sm-max) {
  .library-access-timeline-page-scroll {
    height: auto;
    min-height: 100%;
    overflow: visible;
  }

  .library-access-timeline-layout {
    display: flex;
    flex-direction: column;
  }

  .library-access-timeline-scroll-region {
    min-height: 18rem;
    overflow: auto;
  }

  .library-access-timeline-filters .q-btn {
    min-width: 44px;
    min-height: 44px;
  }
}
</style>
