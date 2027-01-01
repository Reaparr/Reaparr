<template>
	<MediaOverviewBar
		:media-type="props.mediaItem.type"
		:library-id="props.libraryId"
		:media-detail-item="props.mediaItem"
		detail-mode
		@action="onAction" />
	<QScroll class="page-content-minus-media-overview-bar">
		<MediaDetailsSummary :media-item="props.mediaItem" :summary-label="props.summaryLabel">
			<template #poster>
				<MediaPosterImage
					:thumb-width="posterWidth"
					:thumb-height="posterWidth * 1.5"
					:actions="false"
					:media-item="props.mediaItem" />
			</template>
			<slot name="availability" />
		</MediaDetailsSummary>
		<MediaDetailsAvailability :key="props.mediaItem.id" :media-item="props.mediaItem" />
		<QRow no-gutters>
			<QCol>
				<slot />
			</QCol>
		</QRow>
	</QScroll>
	<MediaComparisonDetailsDialog v-if="[PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.MusicArtist].includes(mediaItem.type)" />
</template>

<script setup lang="ts">
import { useQuasar } from 'quasar';
import { type PlexMediaDTO, PlexMediaType } from '@dto';
import type { IMediaOverviewBarActions } from '@interfaces';
import { useMediaStore } from '@store';

const props = defineProps<{
	libraryId: number;
	mediaItem: PlexMediaDTO;
	summaryLabel: string;
}>();

const { screen } = useQuasar();
const posterWidth = computed(() => screen.xs ? 100 : screen.sm ? 150 : 200);
const mediaStore = useMediaStore();
const telemetry = useTelemetry();
onMounted(() => telemetry.featureExposed('media_details'));

watch(() => props.mediaItem, (item, _, onCleanup) => {
	const stop = mediaStore.preloadMediaFileInfo(item);
	if (stop) onCleanup(stop);
}, { immediate: true });

function onAction(event: IMediaOverviewBarActions): void {
	emit('action', event);
}

const emit = defineEmits<{
	(e: 'action', event: IMediaOverviewBarActions): void;
}>();
</script>

<style lang="scss">
@use '@/assets/scss/_mixins.scss';

.media-detail-panel {
	min-width: 0;
	margin: 0 1rem 1rem;
	padding: 1rem;

	@media (max-width: $breakpoint-xs-max) {
		margin: 0 0.5rem 0.5rem;
		padding: 0.75rem;
	}
}

.media-detail-header {
	display: grid;
	grid-template-columns: auto minmax(0, 1fr);
	gap: 1rem;
	align-items: start;
	padding: 1rem;

	.media-info-container {
		margin: 0;
		min-height: 0;
	}

	.q-table {
		table-layout: fixed;
	}

	.media-title {
		overflow-wrap: anywhere;
	}

	.media-detail-summary-cell {
		white-space: normal;
		padding: 0;
	}
}

@media (max-width: $breakpoint-xs-max) {
	.media-detail-header {
		position: relative;
		display: block;
		padding: 0.5rem;

		.media-detail-poster {
			position: absolute;
			inset: 1rem auto auto 1rem;
			z-index: 1;
		}

		.media-info-container {
			width: 100% !important;
			max-width: 100% !important;
		}

		.q-card__section {
			padding: 0;
		}

		.media-title.media-info-column {
			padding-left: calc(100px + 1.5rem);
		}
	}

	.page-content-minus-media-overview-bar,
	.page-content-minus-media-overview-bar .q-scrollarea__content {
		width: 100% !important;
		min-width: 0 !important;
		max-width: 100% !important;
	}
}
</style>
