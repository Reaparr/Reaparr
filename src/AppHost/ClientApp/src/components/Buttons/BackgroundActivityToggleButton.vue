<template>
	<q-btn-dropdown
		class="activity-button"
		color="default"
		flat
		fab-mini
		rounded
		data-cy="background-activity-button"
		:aria-label="syncFailed ? t('components.background-activity-toggle-button.sync-failed') : t('components.background-activity-toggle-button.title')"
		:menu-offset="[0, 6]">
		<template #label>
			<QGlowBadge
				v-if="activeCount > 0"
				:value="activeCount"
				data-cy="background-activity-button-badge" />
			<div class="activity-icon-container">
				<QSpinnerOval
					v-if="loading && !warning"
					class="spinner"
					color="primary"
					data-cy="background-activity-button-loading"
					:size="`${size + 2}px`" />

				<q-icon
					v-if="warning"
					class="activity-icon"
					name="mdi-alert-circle-outline"
					color="warning"
					data-cy="background-activity-sync-warning" />
				<svg
					v-else
					class="activity-icon"
					fill="currentColor"
					:viewBox="`0 0 48 48`"
					xmlns="http://www.w3.org/2000/svg">
					<path
						clip-rule="evenodd"
						d="M30.223 7.50024C30.8383 7.48916 31.3979 7.85502 31.6346 8.42308L37.5 22.5H44V25.5H36.5C35.8944 25.5 35.3483 25.1359 35.1154 24.5769L30.3234 13.0762L20.4045 39.5267C20.195 40.0853 19.6744 40.4667 19.0786 40.4979C18.4828 40.5292 17.9252 40.2044 17.6584 39.6708L10.5729 25.5H4V22.5H11.5C12.0682 22.5 12.5876 22.821 12.8416 23.3292L18.8033 35.2525L28.8455 8.47332C29.0616 7.8971 29.6077 7.51133 30.223 7.50024Z"
						fill="currentColor"
						fill-rule="evenodd" />
				</svg>
			</div>
		</template>
		<template #default>
			<q-list>
				<q-item
					v-if="syncFailed"
					v-close-popup
					clickable
					data-cy="background-activity-retry"
					@click="retrySync">
					<q-item-section>
						{{ t('components.background-activity-toggle-button.sync-failed') }}
						<strong>{{ t('components.background-activity-toggle-button.retry') }}</strong>
					</q-item-section>
				</q-item>
				<q-item
					v-for="entry in failedDeletions"
					:key="entry.plexServerId"
					:data-cy="`server-deletion-failed-${entry.plexServerId}`">
					<q-item-section>
						<strong>{{ t('components.background-activity-toggle-button.failed', { server: displayName(entry) }) }}</strong>
						<BaseButton
							class="q-mt-xs"
							:cy="`retry-server-deletion-${entry.plexServerId}`"
							:disabled="requests.has(entry.plexServerId)"
							:label="t('components.background-activity-toggle-button.retry-delete')"
							@click="retryDeletion(entry.plexServerId)" />
					</q-item-section>
				</q-item>
				<q-item
					v-for="job in deletions"
					:key="job.id"
					:data-cy="`DeletePlexServerJobactivity-button-${job.data.plexServerId}`">
					<q-item-section>
						<strong>{{ t('components.background-activity-toggle-button.deleting-server', { server: displayName(job.data) }) }}</strong>
						<q-linear-progress
							class="q-my-sm"
							size="8px"
							:indeterminate="!job.data.totalCount || job.data.category === PlexServerDeletionCategory.Finalizing"
							:value="job.data.totalCount ? job.data.deletedCount / job.data.totalCount : 0" />
						<span v-if="job.data.totalCount">
							{{ t('components.background-activity-toggle-button.progress', {
								deleted: job.data.deletedCount,
								total: job.data.totalCount,
								percent: Math.floor(100 * job.data.deletedCount / job.data.totalCount),
							}) }}
						</span>
						<span v-if="job.data.category && job.data.category !== PlexServerDeletionCategory.None">{{ deletionStage(job.data.category) }}</span>
						<span>{{ t('components.background-activity-toggle-button.elapsed', { seconds: elapsed(job.jobStartTime) }) }}</span>
					</q-item-section>
				</q-item>
				<q-item
					v-for="(item, index) in menuItems"
					:key="index"
					v-close-popup
					:data-cy="item.cy"
					clickable>
					<q-item-section @click="item.action">
						{{ item.label }}
					</q-item-section>
				</q-item>
			</q-list>
		</template>
	</q-btn-dropdown>
</template>

<script setup lang="ts">
import { get, useNow } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { Notify } from 'quasar';
import { finalize } from 'rxjs/operators';
import type { JobStatusUpdateDTO } from '@api';
import { JobStatus, JobTypes, LibrarySyncJobStatus, PlexServerDeletionCategory, type CheckAllConnectionStatusUpdateDTO, type DeletePlexServerJobUpdateDTO, type PlexServerDeletionDTO } from '@dto';
import { useBackgroundJobsStore, useDialogStore, useLibraryStore, useServerStore, useSettingsStore } from '@store';
import { useI18n } from '#imports';

const size = 32;

const { t } = useI18n();
const backgroundJobStore = useBackgroundJobsStore();
const dialogStore = useDialogStore();
const libraryStore = useLibraryStore();
const settingsStore = useSettingsStore();
const serverStore = useServerStore();
const syncFailed = computed(() => backgroundJobStore.synchronized === false || serverStore.deletionSyncFailed);
const requests = reactive(new Set<number>());

function retrySync() {
	if (backgroundJobStore.synchronized === false) useSubscription(backgroundJobStore.setup().subscribe());
	if (serverStore.deletionSyncFailed) useSubscription(serverStore.refreshDeletions().subscribe());
}

function displayName(data: PlexServerDeletionDTO) {
	return settingsStore.displayName('server', data.plexServerId, data.serverName || `#${data.plexServerId}`);
}

function deletionStage(category: PlexServerDeletionCategory): string {
	switch (category) {
		case PlexServerDeletionCategory.Episodes: return t('components.background-activity-toggle-button.stage.episodes');
		case PlexServerDeletionCategory.Seasons: return t('components.background-activity-toggle-button.stage.seasons');
		case PlexServerDeletionCategory.Shows: return t('components.background-activity-toggle-button.stage.shows');
		case PlexServerDeletionCategory.Movies: return t('components.background-activity-toggle-button.stage.movies');
		case PlexServerDeletionCategory.Tracks: return t('components.background-activity-toggle-button.stage.tracks');
		case PlexServerDeletionCategory.Albums: return t('components.background-activity-toggle-button.stage.albums');
		case PlexServerDeletionCategory.Artists: return t('components.background-activity-toggle-button.stage.artists');
		case PlexServerDeletionCategory.Videos: return t('components.background-activity-toggle-button.stage.videos');
		case PlexServerDeletionCategory.Photos: return t('components.background-activity-toggle-button.stage.photos');
		case PlexServerDeletionCategory.PhotoAlbums: return t('components.background-activity-toggle-button.stage.photo-albums');
		case PlexServerDeletionCategory.Folders: return t('components.background-activity-toggle-button.stage.folders');
		case PlexServerDeletionCategory.Finalizing: return t('components.background-activity-toggle-button.stage.finalizing');
		default: return '';
	}
}

function retryDeletion(id: number) {
	if (requests.has(id)) return;
	requests.add(id);
	useSubscription(serverStore.deleteServer(id).pipe(finalize(() => requests.delete(id))).subscribe((result) => {
		if (!result.isSuccess) {
			Notify.create({ type: 'negative', message: result.errors?.[0]?.message || t('components.background-activity-toggle-button.request-failed') });
			useSubscription(serverStore.refreshDeletions().subscribe());
		}
	}));
}

useSubscription(backgroundJobStore.getJobStatusUpdate(JobTypes.DeletePlexServerJob, JobStatus.Completed).subscribe(({ data }) => {
	if (!data?.plexServerId) return;
	Notify.create({ type: 'positive', message: t('components.background-activity-toggle-button.deleted', { server: displayName(data) }) });
}));

const connectionChecks = computed(() => [...backgroundJobStore.running.values()]
	.filter((job) => job.jobType === JobTypes.CheckAllConnectionsStatusByPlexServerJob));
const isCheckingPlexServerConnections = computed(() => get(connectionChecks).length > 0);
function openConnectionChecks() {
	const servers: Record<string, number[]> = {};
	const pendingJobIds: string[] = [];
	for (const job of get(connectionChecks)) {
		const data: CheckAllConnectionStatusUpdateDTO | null = job.data;
		const ids = data?.plexServersWithConnectionIds;
		if (ids && Object.keys(ids).length) Object.assign(servers, ids);
		else pendingJobIds.push(job.id);
	}
	dialogStore.openCheckServerConnectionsDialog({ plexServersWithConnectionIds: servers, pendingJobIds });
}

const hasActiveLibrarySync = computed(() => libraryStore.syncQueues.some((queue) =>
	queue.status === LibrarySyncJobStatus.Queued || queue.status === LibrarySyncJobStatus.Processing));
const deletions = computed(() => [...backgroundJobStore.running.values()]
	.filter((job): job is JobStatusUpdateDTO<DeletePlexServerJobUpdateDTO> => job.jobType === JobTypes.DeletePlexServerJob && !!job.data?.plexServerId));
const failedDeletions = computed(() => serverStore.deletions.filter((entry) =>
	!get(deletions).some((job) => job.data.plexServerId === entry.plexServerId)));
const warning = computed(() => get(syncFailed) || get(failedDeletions).length > 0);
const activeCount = computed(() => Number(get(isCheckingPlexServerConnections)) + Number(get(hasActiveLibrarySync)) + get(deletions).length + get(failedDeletions).length);
const loading = computed(() => get(activeCount) > 0);
const { now, pause, resume } = useNow({ interval: 1000, controls: true });
watch(() => get(deletions).length > 0, (active) => active ? resume() : pause(), { immediate: true });
function elapsed(start: string) {
	return Math.max(0, Math.floor((get(now).getTime() - Date.parse(start)) / 1000));
}
const menuItems = computed(() => {
	const items: {
		label: string;
		icon: string;
		cy: string;
		action?: () => void;
	}[] = [];

	if (get(isCheckingPlexServerConnections)) {
		items.push({
			label: t('components.background-activity-toggle-button.checking-plex-server-connections'),
			icon: 'mdi-server-network',
			cy: JobTypes.CheckAllConnectionsStatusByPlexServerJob + 'activity-button',
			action: openConnectionChecks,
		});
	}

	if (get(hasActiveLibrarySync)) {
		items.push({
			label: t('components.background-activity-toggle-button.syncing-media'),
			icon: 'mdi-server-network',
			cy: JobTypes.LibrarySyncJob + 'activity-button',
			action: () => dialogStore.openSyncServerMediaDialog(),
		});
	}

	if (!get(loading) && !get(syncFailed)) {
		items.push({
			label: t('components.background-activity-toggle-button.no-active-background-activity'),
			icon: 'mdi-server-network',
			cy: 'no-background-activity-button',
		});
	}

	return items;
});
</script>

<style lang="scss">
.activity-button {
  .q-btn-dropdown__arrow {
    display: none;
  }

  .activity-icon-container {
    position: absolute;
    top: 0;
    left: 0;

    .spinner {
      position: absolute;
      top: 0.25rem;
      left: 0.25rem;
      padding: 0 2px 2px 0;
    }

    .activity-icon {
      position: absolute;
      width: 1.5rem;
      height: 1.5rem;
      top: 0.5rem;
      left: 0.5rem;
    }
  }
}
</style>
