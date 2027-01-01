<template>
	<QPage>
		<template v-if="!loading && mediaItemDetail">
			<MediaDetailsLayout
				:library-id="libraryId"
				:media-item="mediaItemDetail"
				:summary-label="t('components.details-overview.summary')"
				@action="onAction">
				<template #availability>
					<div class="media-detail-availability__item">
						<strong>{{ t('components.music-details.duration') }}</strong>
						<QDuration :value="mediaItemDetail.duration" />
					</div>
				</template>
				<MusicMediaList :media-item="mediaItemDetail" />
			</MediaDetailsLayout>
		</template>

		<div
			v-else-if="errorMessage"
			class="q-pa-lg text-center"
			data-cy="music-details-error">
			<QAlert type="error">
				{{ errorMessage }}
			</QAlert>
			<q-btn
				v-if="validRoute"
				class="q-mt-md"
				:label="t('components.media-overview.retry-media-load')"
				@click="telemetry.mediaDetailRetryRequested(PlexMediaType.MusicArtist); loadArtist()" />
			<q-btn
				flat
				class="q-mt-md"
				:label="t('general.commands.back')"
				@click="backToArtists" />
		</div>

		<DownloadConfirmation @download="downloadStore.downloadMedia" />
		<QLoadingOverlay :loading="loading" />
	</QPage>
</template>

<script setup lang="ts">
import Log from 'consola';
import { get, set } from '@vueuse/core';
import { Subject, of, switchMap, catchError, take } from 'rxjs';
import { useSubscription } from '@vueuse/rxjs';
import type { PlexMediaDTO } from '@dto';
import { PlexMediaType } from '@dto';
import type { IMediaOverviewBarActions } from '@interfaces';
import { useDialogStore, useDownloadStore, useMediaOverviewStore, useMediaStore, useSettingsStore } from '@store';
import { listenMediaOverviewDownloadCommand } from '@composables/event-bus';

definePageMeta({ scrollToTop: false });

const requests = new Subject<void>();

const loading = ref(true);
const errorMessage = ref('');
const mediaItemDetail = ref<PlexMediaDTO | null>(null);

const route = useRoute();
const router = useRouter();
const { t } = useI18n();
const mediaStore = useMediaStore();
const mediaOverviewStore = useMediaOverviewStore();
const dialogStore = useDialogStore();
const telemetry = useTelemetry();
const downloadStore = useDownloadStore();
const settingsStore = useSettingsStore();
useSubscription(requests.pipe(
	switchMap(() => get(validRoute)
		? mediaStore.getMediaDataDetailById(get(artistId), PlexMediaType.MusicArtist).pipe(take(1), catchError(() => of(null)))
		: of(null)),
).subscribe((mediaDetail) => {
	const validItem = mediaDetail?.type === PlexMediaType.MusicArtist
		&& mediaDetail.id === get(artistId)
		&& mediaDetail.plexLibraryId === get(libraryId);
	set(mediaItemDetail, validItem ? mediaDetail : null);
	if (validItem)
		mediaOverviewStore.lastMediaItemViewed = mediaDetail;
	else if (get(validRoute))
		set(errorMessage, t('components.music-details.load-error'));
	set(loading, false);
}));

const libraryId = computed(() => +(route.params.id as string));
const artistId = computed(() => +(route.params.artistId as string));
const validRoute = computed(() => [get(libraryId), get(artistId)].every((id) => Number.isSafeInteger(id) && id > 0));

watch([libraryId, artistId], loadArtist, { immediate: true, flush: 'sync' });

listenMediaOverviewDownloadCommand((command) => {
	const first = command[0];
	const current = get(mediaItemDetail);
	if (!current || get(loading) || command.some((item) => item.plexLibraryId !== current.plexLibraryId
		|| item.plexServerId !== current.plexServerId
		|| ![PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack].includes(item.type)))
		return;
	if (!first) return;
	if (command.some((item) => settingsStore.isConfirmationEnabled(item.type))) {
		dialogStore.openMediaConfirmationDownloadDialog(command, 'details');
	} else {
		downloadStore.downloadMedia({
			downloadMedias: command,
			customDestinationFolderPath: '',
			destinationFolderPathId: null,
		}, 'details');
	}
});

function backToArtists(): void {
	const id = get(libraryId);
	const overview = Number.isSafeInteger(id) && id > 0 ? `/music/${id}` : '/music';
	const previous = router.options.history.state.back;
	const previousPath = typeof previous === 'string' ? router.resolve(previous).path : null;
	if (previousPath === '/downloads' || previousPath === overview || previousPath === '/music' || previousPath === '/') {
		router.back();
		return;
	}
	router.push(overview).catch((error) => Log.error('Failed to return to music artists', error));
}
function onAction(event: IMediaOverviewBarActions): void {
	if (event === 'back')
		backToArtists();
}
function loadArtist(): void {
	set(loading, get(validRoute));
	set(errorMessage, get(validRoute) ? '' : t('components.music-details.invalid-route'));
	set(mediaItemDetail, null);
	mediaOverviewStore.$patch({
		libraryId: get(libraryId),
		downloadButtonVisible: false,
		isDetailView: true,
		selection: { keys: [], allSelected: false, indexKey: get(libraryId) },
	});
	requests.next();
}

onBeforeUnmount(() => {
	requests.complete();
	set(mediaItemDetail, null);
	mediaOverviewStore.$patch({ downloadButtonVisible: false, isDetailView: false });
});
</script>
