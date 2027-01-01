<template>
	<span ref="row" class="media-detail-filters">
		<span v-for="(option, index) in options" :key="option.id ?? option.label" class="media-detail-filters__value"
			:class="{ 'media-detail-filters__hidden': collapsible && !expanded && index >= limit }">
			<RouterLink
				v-if="path && option.id"
				:to="{ path, query: { [filter]: option.id } }"
				@click="telemetry.mediaDetailOpened(mediaItem, section)"
				:title="option.label"
				:aria-label="`${label}: ${option.label}`">
				<slot>{{ option.label }}</slot>
			</RouterLink>
			<slot v-else>{{ option.label }}</slot>
		</span>
		<button v-if="collapsible" ref="toggle" type="button" :aria-expanded="expanded"
			:class="{ 'media-detail-filters__hidden': limit >= options.length }"
			:aria-label="`${label}: ${toggleLabel}`" @click="expanded = !expanded">
			{{ toggleLabel }}<q-icon :name="expanded ? 'mdi-chevron-up' : 'mdi-chevron-down'" />
		</button>
	</span>
</template>

<script setup lang="ts">
import { PlexMediaType, type PlexMediaDTO } from '@dto';
import { get, set, useResizeObserver } from '@vueuse/core';

const props = defineProps<{
	mediaItem: PlexMediaDTO;
	filter: 'genreId' | 'roleId' | 'countryId' | 'audioLanguage' | 'subtitleLanguage' | 'qualityId';
	label: string;
	options: { id?: string | number | null; label: string }[];
	collapsible?: boolean;
}>();

const { t } = useI18n();
const telemetry = useTelemetry();
const section = computed(() => ['audioLanguage', 'subtitleLanguage', 'qualityId'].includes(props.filter) ? 'availability' : 'metadata');
const row = useTemplateRef<HTMLElement>('row');
const toggle = useTemplateRef<HTMLButtonElement>('toggle');
const expanded = ref(false);
const measuredLimit = ref<number>();
const limit = computed(() => get(measuredLimit) ?? props.options.length);
const toggleLabel = computed(() => get(expanded)
	? t('components.media-details-summary.show-less')
	: t('components.media-details-summary.more-values', { count: props.options.length - get(limit) }));

function fitRow() {
	const container = get(row);
	const button = get(toggle);
	if (!container || !button || !container.clientWidth || get(expanded)) return;
	const gap = parseFloat(getComputedStyle(container).columnGap) || 0;
	const available = container.clientWidth;
	let used = 0;
	let fits = 0;
	for (const chip of container.querySelectorAll<HTMLElement>('.media-detail-filters__value')) {
		used += chip.getBoundingClientRect().width + (used ? gap : 0);
		if (used > available) break;
		if (used + gap + button.offsetWidth <= available) fits++;
	}
	set(measuredLimit, used <= available ? undefined : fits);
}
if (props.filter !== 'roleId') {
	useResizeObserver(() => props.collapsible ? get(row) : null, fitRow);
	useResizeObserver(toggle, fitRow);
	watch([toggle, expanded, () => props.options], fitRow, { flush: 'post' });
}

const path = computed(() => {
	const { type, plexLibraryId } = props.mediaItem;
	switch (type) {
		case PlexMediaType.Movie: return `/movies/${plexLibraryId}`;
		case PlexMediaType.TvShow: return `/tvshows/${plexLibraryId}`;
		case PlexMediaType.OtherVideos: return `/other-videos/${plexLibraryId}`;
		case PlexMediaType.MusicArtist: return `/music/${plexLibraryId}`;
		default: return undefined;
	}
});
</script>

<style scoped lang="scss">
.media-detail-filters {
	display: flex;
	max-width: 100%;
	flex-wrap: wrap;
	gap: 0.375rem 0.5rem;
	position: relative;
	min-width: 0;
}

.media-detail-filters__value {
	max-width: 100%;
	white-space: nowrap;
	flex: none;
}

.media-detail-filters__hidden {
	position: absolute;
	inset: 0 auto auto 0;
	visibility: hidden;
}

.media-detail-filters a {
	display: block;
	white-space: nowrap;
	overflow: hidden;
	text-overflow: ellipsis;

	&:focus-visible {
		outline: 2px solid currentColor;
		outline-offset: -2px;
	}
}

.media-detail-filters {
	a, button {
		font: inherit;
		line-height: 1.25rem;
		min-height: 2.25rem;
		padding: 0.4375rem 0.625rem;
		border: 1px solid var(--q-primary);
		border-radius: 0.375rem;
		background: transparent;
		color: inherit;
		text-decoration: none;
		cursor: pointer;

		&:hover {
			background: color-mix(in srgb, var(--q-primary) 16%, transparent);
		}

		@media (pointer: coarse) {
			min-height: 44px;
			padding-block: 0.6875rem;
		}
	}

	button {
		border-color: transparent;
		font-weight: 600;
		font-variant-numeric: tabular-nums;
		white-space: nowrap;
	}
}
</style>
