<template>
	<!-- Show all available qualities as chips -->
	<div
		v-if="display.rows.length"
		class="media-quality-container"
		:class="{ 'media-quality-container--compact': isCompactMusic }"
		:role="isCompactMusic ? 'group' : undefined"
		:aria-label="isCompactMusic ? t('components.media-details-summary.audio-quality') : undefined">
		<template
			v-for="(quality, j) in display.rows"
			:key="j">
			<MediaAudioQuality
				v-if="isAudioMediaType(quality.mediaDataType)"
				:quality="audioQuality(quality)"
				:truncated="truncated"
				:count="display.audioCount"
				:clickable="clickable"
				@click="$emit('download', [quality])" />
			<MediaVideoQuality
				v-else
				:quality="quality.videoQuality"
				:clickable="clickable"
				:truncated="truncated"
				:count="display.rows.length"
				@click="$emit('download', [quality])" />
		</template>
	</div>
</template>

<script setup lang="ts">
import { AudioQuality, PlexMediaType, type PlexMediaQualityDTO } from '@dto';
import type { IMediaActionEmits } from '@interfaces';
import { get } from '@vueuse/core';

const props = withDefaults(defineProps<{
	qualities: PlexMediaQualityDTO[];
	truncated?: boolean; // Whether to truncate the display of qualities
	// Whether the chips are clickable
	clickable?: boolean;
}>(), {
	truncated: true,
	clickable: false,
});

const { t } = useI18n();

function isAudioMediaType(type: PlexMediaType): boolean {
	return type === PlexMediaType.MusicArtist || type === PlexMediaType.MusicAlbum || type === PlexMediaType.MusicTrack;
}

function audioQuality({ audioQuality }: PlexMediaQualityDTO): AudioQuality {
	return audioQuality && audioQuality !== AudioQuality.None ? audioQuality : AudioQuality.Unknown;
}

const display = computed(() => {
	const known = props.qualities.some((row) => isAudioMediaType(row.mediaDataType) && audioQuality(row) !== AudioQuality.Unknown);
	const seen = new Set<AudioQuality>();
	const rows = props.qualities.filter((row) => {
		if (!isAudioMediaType(row.mediaDataType)) return true;
		const quality = audioQuality(row);
		const selectable = props.clickable && row.mediaDataType === PlexMediaType.MusicTrack;
		if (!selectable && (seen.has(quality) || (known && quality === AudioQuality.Unknown))) return false;
		seen.add(quality);
		return true;
	});
	return { rows, audioCount: seen.size };
});
const isCompactMusic = computed(() => props.truncated && get(display).audioCount > 1);

defineEmits<IMediaActionEmits>();
</script>

<style lang="scss" scoped>
.media-quality-container {
  text-align: center;
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem;
  justify-content: center;
}

.media-quality-container--compact {
  flex-wrap: nowrap;
  justify-content: flex-start;
}

@media (max-width: $breakpoint-sm-max) {
  .media-quality-container {
    min-width: 0;
    max-width: 100%;
    gap: clamp(0.2rem, 0.8vw, 0.4rem);
  }

  .media-quality-container > * {
    min-width: 0;
    max-width: 100%;
  }
}
</style>
