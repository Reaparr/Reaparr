<template>
	<QCardDialog
		:name="DialogType.MediaPosterDialog"
		width="min(800px, 65dvh)"
		close-button
		cy="media-poster-dialog"
		@closed="emit('close')">
		<template #title>
			<div class="media-poster-dialog__title ellipsis">
				{{ mediaItem.title }}
			</div>
		</template>
		<template #default>
			<img
				class="media-poster-dialog__image"
				:src="posterUrl || preview"
				:alt="mediaItem.title"
				@error="posterUrl = ''">
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { set } from '@vueuse/core';
import type { PlexMediaSlimDTO } from '@dto';
import { DialogType } from '@enums';
import { useDialogStore, useMediaStore } from '@store';

const props = defineProps<{ mediaItem: PlexMediaSlimDTO; preview: string }>();
const emit = defineEmits<{ (e: 'close'): void }>();
const dialogStore = useDialogStore();
const posterUrl = shallowRef('');

onMounted(() => dialogStore.openDialog(DialogType.MediaPosterDialog));

const mediaStore = useMediaStore();
watch(() => props.mediaItem, (item, _previous, onCleanup) => {
	set(posterUrl, '');
	const subscription = mediaStore.getMediaThumbnailUrl({
		plexServerId: item.plexServerId,
		plexKey: item.plexApiRatingKey.toString(),
		metaDataKey: item.plexApiMetaDataKey,
		width: 1000,
		height: 1500,
	}).subscribe({
		next: (url) => set(posterUrl, url),
		error: () => set(posterUrl, ''),
	});
	onCleanup(() => subscription.unsubscribe());
}, { immediate: true });
</script>

<style lang="scss" scoped>
.media-poster-dialog__title {
	contain: inline-size;
	padding-inline-end: 2.75rem;
}

.media-poster-dialog__image {
	display: block;
	width: 100%;
	max-height: calc(100dvh - 9rem);
	object-fit: contain;
	margin-bottom: 1rem;
}
</style>
