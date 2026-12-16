<template>
	<q-icon
		:class="{
			'q-media-type-icon': true,
			'q-media-type-icon--inactive': !props.active,
			'q-media-type-icon--loading': props.loading,
		}"
		:name="icon"
		:size="size + 'px'">
		<q-tooltip
			v-if="props.tooltip"
			anchor="top middle"
			self="center middle">
			<QText :value="tooltipLabel" />
		</q-tooltip>
	</q-icon>
</template>

<script setup lang="ts">
import Convert from '@class/Convert';
import { PlexMediaType } from '@dto';

const props = withDefaults(defineProps<{
	mediaType?: PlexMediaType;
	size?: number;
	active?: boolean;
	loading?: boolean;
	tooltip?: boolean;
}>(), {
	mediaType: PlexMediaType.None,
	size: 24,
	active: true,
	loading: false,
	tooltip: false,
});

const { t } = useI18n();

const icon = computed((): string => {
	return Convert.mediaTypeToIcon(props.mediaType);
});

const tooltipLabel = computed((): string => {
	switch (props.mediaType) {
		case PlexMediaType.TvShow:
			return t('components.media-type-labels.tv-show');
		case PlexMediaType.Season:
			return t('components.media-type-labels.season');
		case PlexMediaType.Episode:
			return t('components.media-type-labels.episode');
		case PlexMediaType.Movie:
			return t('components.media-type-labels.movie');
		case PlexMediaType.MusicArtist:
			return t('components.media-type-labels.music-artist');
		case PlexMediaType.MusicAlbum:
			return t('components.media-type-labels.music-album');
		case PlexMediaType.MusicTrack:
			return t('components.media-type-labels.music-track');
		case PlexMediaType.PhotoAlbum:
			return t('components.media-type-labels.photo-album');
		case PlexMediaType.PhotoImage:
			return t('components.media-type-labels.photo-image');
		case PlexMediaType.OtherVideos:
			return t('components.media-type-labels.other-videos');
		default:
			return t('components.media-type-labels.unknown');
	}
});
</script>

<style lang="scss">
.q-media-type-icon {
  opacity: 1;

  &--inactive {
    opacity: 0.5;
  }

  @keyframes pulse {
    0% {
      opacity: 0.5;
    }
    50% {
      opacity: 1;
    }
    100% {
      opacity: 0.5;
    }
  }

  &--loading {
    animation: pulse 1.5s infinite;
  }
}
</style>
