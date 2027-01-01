<template>
	<!--	Refresh Library Screen	-->
	<MediaOverviewRefresh
		v-if="libraryStore.getIsLibrarySyncing(libraryId)"
		:library-id="libraryId"
		mode="processing" />
	<MediaOverviewRefresh
		v-else-if="showQueuedPanel"
		:library-id="libraryId"
		mode="queued"
		variant="panel" />
	<MediaOverviewLayout v-else>
		<template #header>
			<div class="media-overview-bar">
				<!--	Overview bar	-->
				<MediaOverviewBar
					:detail-mode="false"
					:library-id="libraryId"
					:refresh-disabled="isRefreshDisabled"
					@action="onAction" />
			</div>
			<!-- Library Inaccessible Alert -->
			<q-banner
				v-if="isLibraryInaccessible"
				class="media-overview-inaccessible-banner bg-warning text-black"
				dense
				role="status"
				aria-live="polite"
				data-cy="media-overview-inaccessible-library-banner">
				<template #avatar>
					<q-icon
						name="mdi-alert"
						aria-hidden="true" />
				</template>
				<strong>{{ $t('components.media-overview.library-inaccessible-title') }}</strong>
				{{ $t('components.media-overview.library-inaccessible') }}
			</q-banner>
			<QBanner
				v-if="refreshSubmitting && !isQueued"
				class="media-overview-refresh-requesting"
				dense
				role="status"
				aria-live="polite"
				data-cy="media-overview-refresh-requesting">
				<template #avatar>
					<q-icon
						name="mdi-refresh"
						aria-hidden="true" />
				</template>
				{{ t('components.media-overview.requesting-refresh') }}
			</QBanner>
			<MediaOverviewRefresh
				v-if="isQueued"
				:library-id="libraryId"
				mode="queued"
				variant="banner" />
			<QAlert
				v-if="showSyncFailure"
				type="error"
				role="alert"
				cy="media-overview-library-sync-failed">
				<QRow
					align="center"
					gutter="md">
					<QCol>
						<strong>{{ t('components.media-overview.sync-failed') }}</strong>
						<div v-if="syncQueue?.errorMessage">
							{{ syncQueue.errorMessage }}
						</div>
					</QCol>
					<QCol cols="auto">
						<BaseButton
							cy="retry-library-sync-button"
							:label="t('components.media-overview.retry-media-load')"
							:disabled="isRefreshDisabled"
							@click="onAction('refresh-library')" />
					</QCol>
				</QRow>
			</QAlert>
		</template>
		<template #default>
			<template v-if="!mediaOverviewStore.loading">
				<QRow
					v-if="library && !library.isEnabled"
					class="q-mt-md"
					justify="center"
					gutter="md">
					<QCol cols="auto">
						<QAlert
							type="warning"
							cy="media-overview-disabled-library">
							<QRow
								align="center"
								gutter="md">
								<QCol>
									{{ t('components.media-overview.library-disabled', { library: libraryStore.getLibraryName(library.id) }) }}
								</QCol>
								<QCol cols="auto">
									<BaseButton
										color="positive"
										:label="t('components.media-overview.enable-library-button')"
										@click="openLibraryServerSettings" />
								</QCol>
							</QRow>
						</QAlert>
					</QCol>
				</QRow>
				<!-- Media Overview -->
				<template v-else-if="mediaOverviewStore.itemsLength && !mediaOverviewStore.hasNoSearchResults">
					<!--	Data table display	-->
					<QRow
						class="media-overview-results"
						align="start">
						<QCol>
							<template v-if="mediaOverviewStore.getMediaViewMode === ViewMode.Table">
								<MediaTable is-scrollable />
							</template>

							<!-- Poster display -->
							<template v-else>
								<PosterTable
									:library-id="libraryId"
									:media-type="mediaOverviewStore.getMediaType" />
							</template>
						</QCol>
						<!-- Alphabet Navigation -->
						<AlphabetNavigation />
					</QRow>
				</template>
				<!-- No Media Overview - Error Messages -->
				<template v-else-if="mediaOverviewStore.mediaLoadError">
					<QRow
						class="q-mt-md"
						justify="center">
						<QCol cols="auto">
							<QAlert type="error">
								<div>{{ t('components.media-overview.media-load-failed') }}</div>
								<BaseButton
									class="q-mt-sm"
									:label="t('components.media-overview.retry-media-load')"
									@click="retryMediaLoad" />
							</QAlert>
						</QCol>
					</QRow>
				</template>
				<template v-else-if="!showSyncFailure || mediaOverviewStore.hasNoSearchResults || mediaOverviewStore.hasNoFilterResults">
					<QRow
						class="q-mt-md"
						justify="center"
						gutter="md">
						<QCol cols="auto">
							<QAlert
								type="warning">
								<template v-if="mediaOverviewStore.hasNoSearchResults">
									{{ t('components.media-overview.no-search-results', { query: mediaOverviewStore.filterQuery }) }}
								</template>
								<template v-else-if="mediaOverviewStore.hasNoFilterResults">
									{{ t('components.media-overview.no-filter-results') }}
								</template>
								<template v-else-if="mediaOverviewStore.allMediaMode">
									{{ t('components.media-overview.no-media-items-available') }}
								</template>
								<template v-else-if="library && library.syncedAt == null">
									{{ t('components.media-overview.library-not-yet-synced') }}
								</template>
								<template
									v-else-if="!mediaOverviewStore.itemsLength && !mediaOverviewStore.filterQuery && !mediaOverviewStore.hasActiveFilter">
									{{ t('components.media-overview.no-data') }}
								</template>
								<template v-else>
									{{ t('components.media-overview.could-not-display') }}
								</template>
							</QAlert>
						</QCol>
					</QRow>
				</template>
			</template>

			<!-- Media Selection Dialog -->
			<MediaSelectionDialog />
			<!-- Media Comparison Details Dialog -->
			<MediaComparisonDetailsDialog v-if="mediaOverviewStore.getSupportsComparison" />
			<!-- Media Options Dialog -->
			<MediaOptionsDialog @closed="onOptionsClosed" />
			<!-- Loading overlay -->
			<QLoadingOverlay :loading="!libraryStore.getIsLibrarySyncing(libraryId) && mediaOverviewStore.loading" />
			<!-- Download confirmation dialog	-->
			<DownloadConfirmation @download="downloadStore.downloadMedia" />
			<!-- Library refresh mode dialog -->
			<RefreshModeDialog
				:library-name="libraryStore.getLibraryName(libraryId)"
				@select="refreshLibrary" />
		</template>
	</MediaOverviewLayout>
</template>

<script setup lang="ts">
import Log from 'consola';
import { useSubscription } from '@vueuse/rxjs';
import { get, set } from '@vueuse/core';
import { filter, finalize, switchMap, take } from 'rxjs';
import { DialogType } from '@enums';
import { LibrarySyncJobStatus, type DownloadMediaDTO, PlexMediaType, ViewMode } from '@dto';
import { toDownloadSelectionKind } from '@composables/conversion';
import type { IMediaOverviewBarActions } from '@interfaces';
import { useBackgroundJobsStore, useGlobalStore } from '@store';
import {
	listenMediaOverviewDownloadCommand,
	sendMediaOverviewDownloadCommand,
	useAccountStore,
	useDialogStore,
	useDownloadStore,
	useI18n,
	useLibraryStore,
	useMediaOverviewBarDownloadCommandBus,
	useMediaOverviewStore,
	useSettingsStore,
} from '#imports';

const props = defineProps<{
	libraryId: number;
}>();

const refreshSubmitting = ref(false);
const refreshAttemptActive = ref(false);
let pendingSettingsRefresh = false;

const { t } = useI18n();
const settingsStore = useSettingsStore();
const mediaOverviewStore = useMediaOverviewStore();
const downloadStore = useDownloadStore();
const libraryStore = useLibraryStore();
const dialogStore = useDialogStore();
const accountStore = useAccountStore();
const globalStore = useGlobalStore();

const library = computed(() => libraryStore.getLibrary(props.libraryId));
const isLibraryInaccessible = computed(() => {
	if (props.libraryId <= 0) {
		return false;
	}

	const current = get(library);
	return !current || !accountStore.getHasAccountLibraryAccess(current.id, current.plexServerId);
});
const syncQueue = computed(() => libraryStore.getLibrarySyncQueue(props.libraryId));
const syncQueueKey = computed(() => {
	const queue = libraryStore.getLibrarySyncQueue(props.libraryId);
	return queue ? `${queue.status}|${queue.createdAt}|${queue.completedAt ?? ''}` : '';
});
const isQueued = computed(() => get(syncQueue)?.status === LibrarySyncJobStatus.Queued);
const showSyncFailure = computed(() => get(syncQueue)?.status === LibrarySyncJobStatus.Failed
	&& get(library)?.isEnabled && !get(isLibraryInaccessible));
const isRefreshDisabled = computed(() => {
	const status = get(syncQueue)?.status;
	return get(refreshSubmitting)
		|| status === LibrarySyncJobStatus.Queued
		|| status === LibrarySyncJobStatus.Processing;
});
const showQueuedPanel = computed(() => {
	const currentLibrary = get(library);
	return get(isQueued)
		&& currentLibrary?.isEnabled === true
		&& currentLibrary.syncedAt == null
		&& !get(isLibraryInaccessible);
});

let overviewReady = false;
if (props.libraryId === 0) {
	// The library refresh notification can arrive before the toggle response.
	watch(() => new Map(libraryStore.libraries.map((item) => [item.id, item.isEnabled])), (current, previous) => {
		if (!overviewReady || !mediaOverviewStore.allMediaMode) return;
		const removed: number[] = [];
		for (const [id, enabled] of current) {
			if (!enabled && previous.get(id) && libraryStore.getLibrary(id)?.type === mediaOverviewStore.getMediaType) {
				removed.push(id);
			}
		}
		if (removed.length) {
			useSubscription(mediaOverviewStore.refreshAfterLibrariesDisabled(removed).subscribe());
		}
	});
}

// Refresh library metadata and media only when the current queue row reports completion.
watch(
	syncQueueKey,
	(currentKey, previousKey) => {
		const currentQueue = get(syncQueue);
		if (!currentQueue) {
			set(refreshAttemptActive, false);
			return;
		}

		if (currentQueue.status === LibrarySyncJobStatus.Queued
			|| currentQueue.status === LibrarySyncJobStatus.Processing) {
			set(refreshAttemptActive, true);
			return;
		}

		if (currentQueue.status === LibrarySyncJobStatus.Completed) {
			const isCompletedReplacement = previousKey?.startsWith(`${LibrarySyncJobStatus.Completed}|`)
				&& currentKey !== previousKey;
			if (get(refreshAttemptActive) || isCompletedReplacement) {
				set(refreshAttemptActive, false);
				pendingSettingsRefresh = false;
				refreshCompletedLibrary();
			}
			return;
		}

		set(refreshAttemptActive, false);
	},
	{ immediate: true },
);

// region Eventbus

/**
 * Listen for process download command
 */
listenMediaOverviewDownloadCommand((command) => {
	Log.info('MediaOverview => Received download command', command);
	// Only show if there is more than 1 selection
	if (command.length > 0 && command.some((x) => x.mediaIds.length > 0)) {
		const origin = mediaOverviewStore.filterQuery.trim() ? 'search' : mediaOverviewStore.getMediaType === PlexMediaType.MusicArtist ? 'music' : 'overview';
		if (settingsStore.isConfirmationEnabled(mediaOverviewStore.getMediaType)) {
			dialogStore.openMediaConfirmationDownloadDialog(command, origin);
		} else {
			downloadStore.downloadMedia({
				customDestinationFolderPath: '',
				destinationFolderPathId: null,
				downloadMedias: command,
			}, origin);
		}
	}
});
useMediaOverviewBarDownloadCommandBus().on(() => {
	const groups = new Map<number, DownloadMediaDTO>();
	for (const id of mediaOverviewStore.selection.keys) {
		const row = mediaOverviewStore.getSelectedSource(id);
		if (!row) return;
		let group = groups.get(row.plexLibraryId);
		if (!group) {
			group = {
				plexServerId: row.plexServerId, plexLibraryId: row.plexLibraryId, type: row.type,
				mediaIds: [], qualities: [], selectionKind: toDownloadSelectionKind(row.type),
				keepCompletedInDownloadFolder: settingsStore.downloadManagerSettings.keepCompletedInDownloadFolder,
			};
			groups.set(row.plexLibraryId, group);
		}
		group.mediaIds.push(id);
	}
	if (groups.size > 0) sendMediaOverviewDownloadCommand([...groups.values()]);
});

function resetProgress() {
	libraryStore.updateLibraryProgress({
		plexLibraryId: mediaOverviewStore.libraryId,
		percentage: 0,
		received: 0,
		total: 0,
		isComplete: false,
		timeStamp: '',
		timeRemaining: '',
		items: [],
		errors: [],
	});
}
function refreshLibrary(forceMediaRefresh: boolean): void {
	if (get(isRefreshDisabled)) {
		return;
	}

	set(refreshSubmitting, true);
	set(refreshAttemptActive, true);
	resetProgress();
	useSubscription(
		libraryStore.reSyncLibrary(props.libraryId, forceMediaRefresh).pipe(
			finalize(() => {
				set(refreshSubmitting, false);
			}),
		).subscribe({
			next: (queue) => {
				if (!queue) {
					set(refreshAttemptActive, false);
				}
			},
			error: () => {
				set(refreshAttemptActive, false);
			},
		}),
	);
}
function openLibraryServerSettings(): void {
	useSubscription(
		libraryStore.setLibraryEnabled(props.libraryId, true).subscribe(),
	);
}
function onAction(event: IMediaOverviewBarActions) {
	switch (event) {
		case 'back':
			break;
		case 'selection-dialog':
			dialogStore.openDialog(DialogType.MediaSelectionDialog);

			break;
		case 'refresh-library':
			if (get(isRefreshDisabled)) {
				break;
			}
			dialogStore.openDialog(DialogType.RefreshMediaDialog);
			break;
		case 'media-options-dialog':
			dialogStore.openDialog(DialogType.MediaOptionsDialog);
			break;
		default:
			Log.error('Unknown action event', event);
			break;
	}
}
function retryMediaLoad() {
	useSubscription(mediaOverviewStore.retryMediaLoad().subscribe());
}
function onOptionsClosed(hasChanged: boolean, visibilityChanged: boolean) {
	if (!hasChanged) {
		return;
	}

	if (visibilityChanged && mediaOverviewStore.allMediaMode) {
		useSubscription(mediaOverviewStore.refreshMediaDataWithMetadata().subscribe());
		return;
	}

	useSubscription(mediaOverviewStore.refreshMediaData().subscribe());
}
function refreshCompletedLibrary(): void {
	useSubscription(
		libraryStore.refreshLibrary(props.libraryId).pipe(
			switchMap(() => mediaOverviewStore.refreshMediaDataWithMetadata()),
		).subscribe(),
	);
}

const canReadMedia = computed(() => mediaOverviewStore.libraryId === props.libraryId && !get(isLibraryInaccessible)
	&& !get(isRefreshDisabled) && get(library)?.isEnabled !== false);

watch(canReadMedia, (eligible) => {
	if (!eligible || !pendingSettingsRefresh) return;
	pendingSettingsRefresh = false;
	useSubscription(mediaOverviewStore.refreshMediaDataWithMetadata().subscribe());
});

onMounted(() => {
	resetProgress();
	useSubscription(
		useBackgroundJobsStore().getReconnect().pipe(
			filter(() => get(canReadMedia) && !mediaOverviewStore.loading),
			switchMap(() => mediaOverviewStore.refreshLoadedPages()),
		).subscribe(),
	);
	useSubscription(
		settingsStore.getMediaQuerySettingsChanged().pipe(
			filter(({ visibility }) => {
				if (mediaOverviewStore.libraryId !== props.libraryId || (!visibility && !mediaOverviewStore.allMediaMode)) return false;
				pendingSettingsRefresh = !get(canReadMedia);
				return !pendingSettingsRefresh;
			}),
			switchMap(({ mediaType }) => mediaType && mediaOverviewStore.allMediaMode
				? mediaOverviewStore.initializeLibrary(0)
				: mediaOverviewStore.refreshMediaDataWithMetadata()),
		).subscribe(),
	);

	// The loading overlay does not prevent mounting before settings are loaded.
	useSubscription(
		globalStore.getPageSetupReady.pipe(
			filter(Boolean),
			take(1),
			switchMap(() => {
				overviewReady = true;
				return mediaOverviewStore.initializeLibrary(props.libraryId);
			}),
		).subscribe(),
	);
});
</script>

<style lang="scss">
@use '@/assets/scss/variables.scss' as *;

.media-overview-results {
  height: 100%;
  min-height: 0;

  > .col,
  > [class*='col-'] {
    display: flex;
    height: 100%;
    min-height: 0;
  }
}

@media (max-width: $breakpoint-xs-max) {
  .media-overview-results {
    padding-inline-end: 44px;
  }
}

#media-container,
.media-table-container,
.detail-view-container {
  width: 100%;
  overflow: hidden;
}

.progress-table {
  margin: 0 auto;
  border-collapse: collapse;

  td {
    vertical-align: middle;
    white-space: nowrap;
  }

  .progress-bar-cell {
    width: 250px;
  }
}
</style>
