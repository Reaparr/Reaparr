<template>
	<QPage data-cy="other-video-details">
		<template v-if="mediaItem && !loading && !error">
			<MediaDetailsLayout
				:library-id="libraryId"
				:media-item="mediaItem"
				:summary-label="t('components.details-overview.summary')"
				@action="onAction">
				<template #availability>
					<div class="media-detail-availability__item">
						<strong>{{ t('components.other-video-details.file-count') }}</strong>
						<span>{{ mediaItem.mediaData.length }}</span>
					</div>
				</template>
				<OtherVideoMediaList
					:key="`${libraryId}-${mediaItem.id}`"
					:media-item="mediaItem" />
			</MediaDetailsLayout>
		</template>
		<p
			v-else-if="loading"
			role="status"
			class="q-pa-md"
			data-cy="other-video-details-loading">
			{{ t('components.other-video-details.loading') }}
		</p>
		<div
			v-else
			class="q-pa-md">
			<p
				role="alert"
				data-cy="other-video-details-error">
				{{ validRoute ? t('components.other-video-details.load-error') : t('components.other-video-details.invalid-route') }}
			</p>
			<q-btn
				v-if="validRoute"
				class="other-video-details__control"
				:label="t('components.media-overview.retry-media-load')"
				@click="telemetry.mediaDetailRetryRequested(PlexMediaType.OtherVideos); requestDetail()" />
			<q-btn
				flat
				class="other-video-details__control"
				:label="t('general.commands.back')"
				@click="backToVideos" />
		</div>
		<DownloadConfirmation @download="downloadStore.downloadMedia" />
	</QPage>
</template>

<script setup lang="ts">
import Log from 'consola';
import { Subject, of, switchMap, catchError, take } from 'rxjs';
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { PlexMediaType, type PlexMediaDTO } from '@dto';
import type { IMediaOverviewBarActions } from '@interfaces';
import { useDialogStore, useDownloadStore, useMediaOverviewStore, useMediaStore, useSettingsStore } from '@store';
import { listenMediaOverviewDownloadCommand } from '@composables/event-bus';

definePageMeta({ scrollToTop: false });

const requests = new Subject<void>();

const mediaItem = ref<PlexMediaDTO | null>(null);
const loading = ref(false);
const error = ref(false);

const route = useRoute();
const router = useRouter();
const { t } = useI18n();
const mediaStore = useMediaStore();
const mediaOverviewStore = useMediaOverviewStore();
const settingsStore = useSettingsStore();
const dialogStore = useDialogStore();
const telemetry = useTelemetry();
const downloadStore = useDownloadStore();
useSubscription(requests.pipe(
	switchMap(() => get(validRoute)
		? mediaStore.getMediaDataDetailById(get(videoId), PlexMediaType.OtherVideos).pipe(take(1), catchError(() => of(null)))
		: of(null)),
).subscribe((item) => {
	const validItem = item?.type === PlexMediaType.OtherVideos && item.id === get(videoId) && item.plexLibraryId === get(libraryId);
	set(mediaItem, validItem ? item : null);
	set(error, !validItem);
	set(loading, false);
	if (validItem)
		mediaOverviewStore.lastMediaItemViewed = item;
}));

const libraryId = computed(() => Number(route.params.libraryId));
const videoId = computed(() => Number(route.params.videoId));
const validRoute = computed(() => [get(libraryId), get(videoId)].every((id) => Number.isSafeInteger(id) && id > 0));

watch([libraryId, videoId], requestDetail, { immediate: true, flush: 'sync' });

listenMediaOverviewDownloadCommand((command) => {
	const current = get(mediaItem);
	if (!current || get(loading) || !command.length || command.some((item) => item.type !== PlexMediaType.OtherVideos
		|| item.plexLibraryId !== current.plexLibraryId || item.plexServerId !== current.plexServerId))
		return;
	if (settingsStore.isConfirmationEnabled(PlexMediaType.OtherVideos))
		dialogStore.openMediaConfirmationDownloadDialog(command, 'details');
	else
		downloadStore.downloadMedia({ downloadMedias: command, customDestinationFolderPath: '', destinationFolderPathId: null }, 'details');
});

function backToVideos(): void {
	const overview = get(libraryId) > 0 ? `/other-videos/${get(libraryId)}` : '/other-videos';
	const previous = router.options.history.state.back;
	const previousPath = typeof previous === 'string' ? router.resolve(previous).path : null;
	if (previousPath === '/downloads' || previousPath === overview || previousPath === '/other-videos' || previousPath === '/') {
		router.back();
		return;
	}
	router.push(overview).catch((error) => Log.error('Failed to return to other videos', error));
}
function onAction(action: IMediaOverviewBarActions): void {
	if (action === 'back')
		backToVideos();
}
function requestDetail(): void {
	set(mediaItem, null);
	set(error, false);
	set(loading, get(validRoute));
	mediaOverviewStore.$patch({
		libraryId: get(libraryId), isDetailView: true, downloadButtonVisible: false,
		selection: { keys: [], allSelected: false, indexKey: get(libraryId) },
	});
	requests.next();
}

onBeforeUnmount(() => {
	requests.complete();
	mediaOverviewStore.$patch({ isDetailView: false, downloadButtonVisible: false });
});
</script>

<style scoped lang="scss">
.other-video-details__control {
	min-width: 44px;
	min-height: 44px;
}
</style>
