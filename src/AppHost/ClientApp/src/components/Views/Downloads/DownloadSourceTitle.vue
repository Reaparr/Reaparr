<template>
	<NuxtLink
		v-if="href"
		:to="href"
		:data-cy="`column-title-${task.id}`"
		class="download-source-title"
		@click.stop>
			<span>{{ task.title }}</span>
			<QIcon
				name="mdi-link-variant"
				aria-hidden="true"
				class="download-source-title__icon" />
	</NuxtLink>
	<span v-else :data-cy="`column-title-${task.id}`">{{ task.title }}</span>
</template>

<script setup lang="ts">
import { PlexMediaType, type DownloadProgressDTO } from '@dto';
import Convert from '@class/Convert';

const props = defineProps<{
	task: Pick<DownloadProgressDTO, 'id' | 'title' | 'mediaType' | 'mediaId' | 'plexLibraryId'>;
}>();
const href = computed(() => {
	const { mediaId, plexLibraryId, mediaType: rowType } = props.task;
	if (!mediaId || !plexLibraryId) return null;
	const rootType = rowType === PlexMediaType.Season || rowType === PlexMediaType.Episode
		? PlexMediaType.TvShow
		: rowType === PlexMediaType.MusicAlbum || rowType === PlexMediaType.MusicTrack
			? PlexMediaType.MusicArtist
			: rowType;
	return Convert.mediaTypeToDetailsPath({
		type: rootType,
		plexLibraryId,
		id: mediaId,
	});
});
</script>

<style lang="scss">
.download-source-title {
	display: inline-flex;
	align-items: center;
	gap: 0.35rem;
	color: inherit;
	text-decoration: none;
	text-align: left;

	&:hover {
		text-decoration: underline;
	}

	&:focus-visible {
		outline: 2px solid currentColor;
		outline-offset: 2px;
	}
}

.download-source-title__icon {
	font-size: 0.9em;
	opacity: 0.72;
}
</style>
