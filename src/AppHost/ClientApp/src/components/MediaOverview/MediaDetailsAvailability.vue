<template>
	<div
		v-if="availability.filters.length || availability.qualities.length"
		class="media-detail-availability media-detail-panel background-sm rounded-borders"
		data-cy="media-detail-availability">
		<div v-for="group in availability.filters" :key="group.filter" class="media-detail-availability__item"
			:class="{ 'media-detail-availability__item--wide': group.options.length > compactLimit }">
			<strong>{{ group.label }}</strong>
			<MediaDetailFilterLinks :media-item="mediaItem" v-bind="group" :collapsible="group.options.length > compactLimit" />
		</div>
		<div
			v-if="availability.qualities.length"
			class="media-detail-availability__item"
			:class="{ 'media-detail-availability__item--wide': availability.qualities.length > compactLimit }">
			<strong>{{ t('components.media-details-summary.audio-quality') }}</strong>
			<div class="row q-gutter-sm">
				<MediaAudioQuality v-for="quality in availability.qualities" :key="quality" :quality="quality" :truncated="false" />
			</div>
		</div>
	</div>
</template>

<script setup lang="ts">
import { AudioQuality, PlexMediaType, StreamType, VideoQuality, type PlexMediaDTO, type PlexMediaStreamDTO } from '@dto';
import { translateVideoQuality } from '@composables';
import { get } from '@vueuse/core';
import { useMediaOverviewStore } from '@store';

const props = defineProps<{ mediaItem: PlexMediaDTO }>();
const { t } = useI18n();
const overview = useMediaOverviewStore();
const compactLimit = 5;
const telemetry = useTelemetry();

const availability = computed(() => {
	const audio = new Set<string>();
	const subtitles = new Set<string>();
	const video = new Map<VideoQuality, number | null | undefined>();
	const music = props.mediaItem.type === PlexMediaType.MusicArtist;
	const qualities = new Set<AudioQuality>();
	function visit(item: PlexMediaDTO) {
		for (const file of item.mediaData) {
			if (!music && file.videoQuality && file.videoQuality !== VideoQuality.None && file.videoQuality !== VideoQuality.Unknown)
				video.set(file.videoQuality, file.qualityId);
			if (file.audioQuality && file.audioQuality !== AudioQuality.None && file.audioQuality !== AudioQuality.Unknown)
				qualities.add(file.audioQuality);
			const streams: PlexMediaStreamDTO[] = file.streams ?? [];
			for (const stream of streams) {
				const code = stream.languageFilter;
				if (!code) continue;
				if (stream.streamType === StreamType.Audio) audio.add(code);
				if (!music && stream.streamType === StreamType.Subtitle) subtitles.add(code);
			}
		}
		for (const child of item.children) {
			if (child.plexLibraryId !== item.plexLibraryId || child.plexServerId !== item.plexServerId) continue;
			if (music && child.parentId !== item.id) continue;
			visit(child);
		}
	}
	visit(props.mediaItem);
	const languages = (codes: Set<string>) => overview.getLanguageOptions([...codes]).map(({ code, label }) => ({ id: code, label }));
	const genres = props.mediaItem.genres?.filter((genre) => genre.name).map(({ id, name }) => ({ id, label: name })) ?? [];
	const countries = props.mediaItem.countryFilters?.map(({ id, name }) => ({ id, label: name }))
		?? props.mediaItem.countries?.map((label) => ({ label })) ?? [];
	const filters = [
		{ filter: 'genreId' as const, label: t('components.media-details-summary.genres'), options: genres },
		{ filter: 'countryId' as const, label: music ? t('components.media-details-summary.origin') : t('components.media-details-summary.country'), options: countries },
		{ filter: 'qualityId' as const, label: t('components.media-details-summary.resolutions'), options: [...video].map(([quality, id]) => ({ id, label: translateVideoQuality(quality) })) },
		{ filter: 'audioLanguage' as const, label: t('components.media-details-summary.audio'), options: languages(audio) },
		{ filter: 'subtitleLanguage' as const, label: t('components.media-details-summary.subtitles'), options: languages(subtitles) },
	].filter((group) => group.options.length);
	return { filters, qualities: [...qualities] };
});
watch(() => Boolean(get(availability).filters.length || get(availability).qualities.length), (visible) => {
	if (visible) telemetry.featureExposed('availability');
}, { immediate: true });
</script>

<style scoped lang="scss">
.media-detail-availability {
	display: flex;
	flex-wrap: wrap;
	align-items: start;
	gap: 1rem 1.5rem;
}

.media-detail-availability__item {
	display: flex;
	flex-direction: column;
	min-width: 0;
	max-width: 100%;
	gap: 0.375rem;

	strong {
		font-size: 0.8125rem;
		font-weight: 600;
	}

	&--wide {
		flex-basis: 100%;
	}
}
</style>
