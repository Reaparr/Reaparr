<template>
	<QPage>
		<template v-if="!loading && mediaItemDetail">
			<MediaDetailsLayout
				:library-id="libraryId"
				:media-item="mediaItemDetail"
				:summary-label="t('components.details-overview.summary')"
				@action="onAction">
				<template #availability>
					<div v-if="movieFileCount > 1" class="media-detail-availability__item">
						<strong>{{ t('components.details-overview.available-files') }}</strong>
						<span>{{ movieFileCount }}</span>
					</div>
				</template>
				<MovieMediaList :media-item="mediaItemDetail" />
			</MediaDetailsLayout>
		</template>

		<!-- Download confirmation dialog	-->
		<DownloadConfirmation @download="downloadStore.downloadMedia" />

		<QLoadingOverlay :loading="loading" />
	</QPage>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { forkJoin } from 'rxjs';
import { take } from 'rxjs/operators';
import { type PlexMediaDTO, PlexMediaType } from '@dto';
import { useRouter } from 'vue-router';
import type { IMediaOverviewBarActions } from '@interfaces';
import { useDialogStore, useDownloadStore, useMediaOverviewStore, useMediaStore, useSettingsStore } from '@store';
import {
	definePageMeta, listenMediaOverviewDownloadCommand,
	useI18n,
	useSubscription,
} from '#imports';

definePageMeta({
	scrollToTop: false,
});

const loading = ref(true);
const mediaItemDetail = ref<PlexMediaDTO | null>(null);
const defaultImage = ref(false);

const route = useRoute();
const mediaStore = useMediaStore();
const dialogStore = useDialogStore();
const mediaOverviewStore = useMediaOverviewStore();
const downloadStore = useDownloadStore();
const settingsStore = useSettingsStore();
const router = useRouter();
const { t } = useI18n();

const libraryId = computed(() => +(route.params.libraryId as string));
const mediaId = computed(() => +(route.params.movieId as string));
const movieFileCount = computed(() => new Set(get(mediaItemDetail)?.mediaData.map((file) => file.plexApiMediaId)).size);

listenMediaOverviewDownloadCommand((command) => {
	const [first] = command;
	if (!first) {
		return;
	}
	const type: PlexMediaType = first.type;
	if (settingsStore.isConfirmationEnabled(type)) {
		dialogStore.openMediaConfirmationDownloadDialog(command, 'details');
	} else {
		downloadStore.downloadMedia({
			downloadMedias: command,
			customDestinationFolderPath: '',
			destinationFolderPathId: null,
		}, 'details');
	}
});

async function onAction(event: IMediaOverviewBarActions) {
	if (event !== 'back') return;
	if (router.options.history.state.back) router.back();
	else await router.replace(`/movies/${get(libraryId)}`);
}

onMounted(() => {
	const type = PlexMediaType.Movie;

	mediaOverviewStore.$patch({
		downloadButtonVisible: false,
		isDetailView: true,
	});

	useSubscription(
		forkJoin({
			mediaDetail: mediaStore.getMediaDataDetailById(get(mediaId), type),
		})
			.pipe(take(1))
			.subscribe({
				next: ({ mediaDetail }) => {
					set(mediaItemDetail, mediaDetail);
					mediaOverviewStore.lastMediaItemViewed = mediaDetail;
				},
				error: () => {
					set(defaultImage, true);
				},
				complete: () => {
					set(loading, false);
				},
			}),
	);
});
onBeforeUnmount(() => {
	set(mediaItemDetail, null);
	set(loading, true);
	mediaOverviewStore.$patch({
		downloadButtonVisible: false,
		isDetailView: false,
	});
});
</script>
