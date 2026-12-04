<template>
	<q-list v-if="mediaRows.length > 0">
		<q-item>
			<QRow align="center">
				<QCol class="q-ml-md">
					<QSubHeader bold>
						{{ mediaItem?.title ?? t('general.error.unknown') }}
					</QSubHeader>
				</QCol>
				<QCol
					v-if="selectedCount"
					cols="auto">
					<span
						class="text-weight-bold"
						data-cy="movie-media-list-root-total-selected-count">
						{{ t('components.media-list.selected-count', { selectedCount }) }}
					</span>
				</QCol>
			</QRow>
		</q-item>
		<MediaQTable
			:rows="mediaRows"
			single-selection
			:selection="selection"
			:download-media-factory="toMoviePartDownloadMedia"
			@selection="onSelection" />
	</q-list>
	<q-list v-else>
		<q-item>
			<q-item-section>
				<QText
					size="h4"
					align="center">
					{{ $t('components.media-list.no-media-found') }}
				</QText>
			</q-item-section>
		</q-item>
	</q-list>
</template>

<script setup lang="ts">
import { groupBy, sumBy } from 'lodash-es';
import { get, set } from '@vueuse/core';
import type { DownloadMediaDTO, PlexMediaDTO, PlexMediaQualityDTO, PlexMediaSlimDTO } from '@dto';
import { AudioQuality, PlexMediaType } from '@dto';
import type { ISelection } from '@interfaces';
import { toDownloadMedia } from '@composables/conversion';
import { sendMediaOverviewDownloadCommand, useMediaOverviewBarDownloadCommandBus } from '@composables/event-bus';

const props = defineProps<{
	mediaItem: PlexMediaDTO;
}>();

const mediaOverviewStore = useMediaOverviewStore();
const { t } = useI18n();

const selection = ref<ISelection>({
	indexKey: 0,
	keys: [],
	allSelected: false,
});
const mediaRows = computed((): PlexMediaSlimDTO[] => {
	return Object.values(groupBy(props.mediaItem.mediaData, 'plexApiMediaId')).map((parts) => {
		const mediaData = parts[0]!;
		const title = parts.map((part) => part.fileName).join(' + ');
		return {
			id: mediaData.id,
			title,
			searchTitle: title,
			sortIndex: mediaData.plexApiPartId,
			year: props.mediaItem.year,
			duration: sumBy(parts, 'duration'),
			mediaSize: sumBy(parts, 'size'),
			childCount: 0,
			grandChildCount: 0,
			addedAt: props.mediaItem.addedAt,
			updatedAt: props.mediaItem.updatedAt,
			plexLibraryId: props.mediaItem.plexLibraryId,
			plexServerId: props.mediaItem.plexServerId,
			type: PlexMediaType.Movie,
			hasThumb: false,
			plexApiRatingKey: props.mediaItem.plexApiRatingKey,
			plexApiMetaDataKey: props.mediaItem.plexApiMetaDataKey,
			comparisonId: props.mediaItem.comparisonId,
			qualities: [{
				dataId: mediaData.id,
				mediaDataType: PlexMediaType.Movie,
				mediaId: props.mediaItem.id,
				videoQuality: mediaData.videoQuality,
				audioQuality: AudioQuality.None,
			} satisfies PlexMediaQualityDTO],
		};
	});
});
const selectedCount = computed((): number => get(selection).keys.length);

watch(() => props.mediaItem.id, (indexKey) => {
	set(selection, { indexKey, keys: [], allSelected: false });
}, { immediate: true, flush: 'sync' });
watch(selectedCount, () => {
	mediaOverviewStore.$patch({
		downloadButtonVisible: get(selectedCount) > 0,
	});
});

useMediaOverviewBarDownloadCommandBus().on(() => {
	const selected = get(mediaRows).find((row) => row.id === get(selection).keys[0]);
	if (selected) sendMediaOverviewDownloadCommand(toMoviePartDownloadMedia(selected));
});

function onSelection(payload: ISelection) {
	set(selection, {
		indexKey: props.mediaItem.id,
		keys: payload.keys,
		allSelected: payload.allSelected,
	});
}
function toMoviePartDownloadMedia(row: PlexMediaSlimDTO): DownloadMediaDTO[] {
	return toDownloadMedia(props.mediaItem).map((command) => ({
		...command,
		qualities: row.qualities,
	}));
}
</script>
