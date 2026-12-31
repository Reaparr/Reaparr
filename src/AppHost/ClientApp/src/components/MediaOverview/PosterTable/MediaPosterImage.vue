<template>
	<QGlowContainer :style="{ '--media-thumbnail-width': `${thumbWidth}px`, '--media-thumbnail-height': `${thumbHeight}px` }">
		<q-skeleton
			v-if="loading"
			class="media-poster-skeleton"
			animation="fade"
			square
			dark />
		<template v-else>
			<div
				v-if="imageUrl"
				class="media-poster relative-position">
				<q-img
					loading="lazy"
					:src="imageUrl"
					fit="fill"
					no-spinner
					crossorigin="anonymous"
					class="media-poster--image"
					:alt="mediaItem.title"
					@load="imageReady = true"
					@error="imageUrl = ''" />
				<button
					v-if="imageReady"
					type="button"
					class="media-poster__enlarge absolute-full"
					data-cy="media-poster-enlarge"
					aria-haspopup="dialog"
					:aria-label="$t('components.media-poster-image-content.enlarge', { title: mediaItem.title })"
					@click="showPoster = true">
					<q-icon name="mdi-magnify-plus-outline" size="24px" class="media-poster__zoom" aria-hidden="true" />
				</button>
				<MediaPosterDialog v-if="showPoster" :media-item="mediaItem" :preview="imageUrl" @close="showPoster = false" />
			</div>
			<!--	Show fallback image	-->
			<MediaPosterImageContent
				v-else
				fallback
				:actions="actions"
				:media-item="mediaItem"
				:all-media-mode="allMediaMode"
				:thumb-width="thumbWidth"
				:thumb-height="thumbHeight"
				@download="$emit('download', $event)"
				@open-media-details="$emit('open-media-details')" />
		</template>
	</QGlowContainer>
</template>

<script setup lang="ts">
import { set } from '@vueuse/core';
import type { Subscription } from 'rxjs';
import type { PlexMediaSlimDTO } from '@dto';
import type { IMediaActionEmits } from '@interfaces';
import { useSettingsStore, useMediaStore } from '@store';

const props = withDefaults(defineProps<{
	mediaItem: PlexMediaSlimDTO;
	actions?: boolean;
	allMediaMode?: boolean;
	active?: boolean;

	thumbWidth?: number;
	thumbHeight?: number;
}>(), {
	actions: false,
	allMediaMode: false,
	active: true,
	thumbWidth: 200,
	thumbHeight: 300,
});
let currentSubscription: Subscription | null = null;

const imageUrl = ref('');
const imageReady = shallowRef(false);
const showPoster = shallowRef(false);
const loading = ref(true);

const settingsStore = useSettingsStore();
const mediaStore = useMediaStore();

// Watch for changes in mediaItem, active state (handles RecycleScroller element recycling) or server
// access; a known inaccessible server is skipped by the store while access is unknown or denied
// and re-requested when a validated account gains access.
// Only load thumbnail when the view is active to skip work on off-screen items
watch([
	() => props.active, () => props.mediaItem.id, () => props.mediaItem.plexServerId,
	() => props.mediaItem.plexApiRatingKey, () => props.mediaItem.plexApiMetaDataKey, () => props.mediaItem.hasThumb,
	() => mediaStore.canRequestThumbnail(props.mediaItem.plexServerId),
], ([isActive]) => {
	set(showPoster, false);
	set(imageReady, false);
	if (isActive) {
		loadThumbnail(props.mediaItem);
	}
}, { immediate: true });

function loadThumbnail(mediaItem: PlexMediaSlimDTO) {
	// Cancel any pending subscription when media item changes
	if (currentSubscription) {
		currentSubscription.unsubscribe();
		currentSubscription = null;
	}

	// Reset state for the new item
	set(loading, true);

	if (!mediaItem?.hasThumb || mediaItem.plexApiMetaDataKey === 0 || mediaItem.plexApiRatingKey === 0) {
		set(imageUrl, '');
		set(loading, false);
		return;
	}

	const scale = settingsStore.generalSettings.useLowQualityPosterImages ? 1 : 1.5;
	currentSubscription = mediaStore.getMediaThumbnailUrl({
		plexServerId: mediaItem.plexServerId,
		plexKey: mediaItem.plexApiRatingKey.toString(),
		metaDataKey: mediaItem.plexApiMetaDataKey,
		width: Math.round(props.thumbWidth * scale),
		height: Math.round(props.thumbHeight * scale),
	}).subscribe({
		next: (url) => {
			set(imageUrl, url);
			set(loading, false);
		},
		error: () => {
			// Fallback to empty URL to show a fallback image
			set(imageUrl, '');
			set(loading, false);
		},
	});
}

onUnmounted(() => {
	if (currentSubscription) {
		currentSubscription.unsubscribe();
	}
});

defineEmits<IMediaActionEmits>();
</script>

<style lang="scss">
@use '@/assets/scss/_mixins.scss';

.q-img__content > div {
  padding: 0;
}

.media-poster-skeleton {
  @extend .background-sm;
  width: var(--media-thumbnail-width, 200px);
  height: var(--media-thumbnail-height, 300px);
  padding: 0;
}

.media-poster {
  @extend .background-sm;

  width: var(--media-thumbnail-width, 200px);

  &--image {
    height: var(--media-thumbnail-height, 300px);
    padding: 0;
  }

  &__enlarge {
    border: 0;
    background: transparent;
    cursor: pointer;

    &:hover .media-poster__zoom,
    &:focus-visible .media-poster__zoom {
      visibility: visible;
    }

    &:focus-visible {
      outline: 3px solid white;
      outline-offset: -5px;
      box-shadow: inset 0 0 0 6px black;
    }
  }

  &__zoom {
    position: absolute;
    right: 0.5rem;
    bottom: 0.5rem;
    width: 36px;
    height: 36px;
    border-radius: 50%;
    background: rgb(0 0 0 / 75%);
    color: white;
    pointer-events: none;

    @media (hover: hover) {
      visibility: hidden;
    }
  }

}
</style>
