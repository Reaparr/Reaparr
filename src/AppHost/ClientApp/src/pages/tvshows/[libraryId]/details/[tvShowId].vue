<template>
	<QPage>
		<template v-if="!loading && mediaItemDetail">
			<MediaDetailsLayout
				:library-id="libraryId"
				:media-item="mediaItemDetail"
				:summary-label="t('components.details-overview.summary')"
				@action="onAction">
				<MediaList
					use-q-table
					:media-item="mediaItemDetail"
					disable-intersection
					disable-highlight />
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
import {
	definePageMeta, listenMediaOverviewDownloadCommand, useDialogStore, useDownloadStore,
	useI18n,
	useMediaOverviewStore,
	useMediaStore, useSettingsStore,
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
const mediaId = computed(() => +(route.params.tvShowId as string));

listenMediaOverviewDownloadCommand((command) => {
	if (command.length === 0) {
		return;
	}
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

async function onAction(event: IMediaOverviewBarActions) {
	if (event !== 'back') return;
	if (router.options.history.state.back) router.back();
	else await router.replace(`/tvshows/${get(libraryId)}`);
}

onMounted(() => {
	const type = PlexMediaType.TvShow;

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
					// Media detail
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
	});
});
</script>
