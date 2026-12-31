<template>
	<section
		class="media-detail-summary"
		:data-cy="`media-detail-summary-${mediaItem.id}`">
		<div class="media-detail-header">
			<div v-if="$slots.poster" class="media-detail-poster">
				<slot name="poster" />
			</div>
			<MediaDetailsInfoTable
				:title="mediaItem.title"
				:summary="mediaItem.summary"
				:summary-label="summaryLabel ?? t('components.details-overview.summary')">
				<template #metadata>
					<tr class="q-tr--no-hover">
						<td colspan="2" class="media-detail-summary-cell">
							<div class="media-detail-facts">
								<nav
									class="media-detail-summary__links"
									:aria-busy="loading"
									:aria-label="t('components.media-details-summary.links')">
									<a v-for="link in links" :key="link.url" :href="link.url" target="_blank"
										rel="noopener noreferrer" class="media-detail-summary__link">
										<q-icon :name="link.icon" :style="{ color: link.color }" size="22px" aria-hidden="true" />
										<span class="ellipsis" :title="link.label">{{ link.label }}</span>
										<span v-if="link.score !== undefined" class="media-detail-summary__score">{{ link.score == null ? '' : ` · ${link.score.toFixed(1)}` }}</span>
									</a>
								</nav>
								<div class="media-detail-summary__fields">
									<div v-for="field in summary.primary" :key="field.label" class="media-detail-summary__field">
										<strong>{{ field.label }}</strong>
										<div class="ellipsis" :title="field.value">
											{{ field.value }}
										</div>
									</div>
									<slot />
								</div>
							</div>
						</td>
					</tr>
				</template>
				<template #after-summary>
					<q-btn v-if="hasMore" flat no-caps class="media-detail-toggle" :aria-expanded="expanded"
						:icon-right="expanded ? 'mdi-chevron-up' : 'mdi-chevron-down'"
						:label="disclosureLabel"
						@click="expanded = !expanded" />
				</template>
			</MediaDetailsInfoTable>
		</div>
		<div v-if="opened" v-show="expanded" class="media-detail-panel background-sm rounded-borders">
			<dl v-if="summary.extra.length" class="media-detail-summary__fields media-detail-credits">
				<div
					v-for="field in summary.extra"
					:key="field.label"
					class="media-detail-summary__field"
					:class="{ 'media-detail-summary__field--wide': field.wide }">
					<dt>{{ field.label }}</dt>
					<dd class="ellipsis" :title="field.value">
						{{ field.value }}
					</dd>
				</div>
			</dl>
			<div v-if="cast.length" class="media-detail-summary__cast">
				<strong>{{ t('components.media-details-summary.cast') }} · {{ cast.length }}</strong>
				<ul ref="castGrid" :style="{ '--cast-columns': columns }">
					<li v-for="name in visibleCast" :key="name">
						<MediaDetailFilterLinks :media-item="mediaItem" filter="roleId" :label="t('components.media-details-summary.cast')"
							:options="[{ id: roleIds.get(name), label: name }]">
							<span class="media-detail-person">
								<span class="media-detail-portrait" aria-hidden="true" :data-initials="initials(name)">
									<span v-if="enrichment?.castPortraits?.[name]" class="media-detail-portrait__photo"
										:style="{ backgroundImage: `url(&quot;${enrichment.castPortraits[name]}&quot;)` }" />
								</span>
								<span class="ellipsis" :title="name">{{ name }}</span>
							</span>
						</MediaDetailFilterLinks>
					</li>
				</ul>
				<q-btn v-if="cast.length > previewCount" flat no-caps :aria-expanded="allCast"
					:label="allCast ? t('components.media-details-summary.show-less') : t('components.media-details-summary.all-cast', { count: cast.length })"
					:icon-right="allCast ? 'mdi-chevron-up' : 'mdi-chevron-down'" @click="allCast = !allCast" />
			</div>
		</div>
	</section>
</template>

<script setup lang="ts">
import { get, set, useResizeObserver } from '@vueuse/core';
import { fabImdb, fabLastfm } from '@quasar/extras/fontawesome-v6';
import { catchError, of, take } from 'rxjs';
import { PlexMediaType, type PlexMediaDTO, type PlexMediaEnrichmentDTO } from '@dto';
import { useMediaStore, useServerStore } from '@store';

type SummaryLink = { label: string; url: string; icon: string; color?: string; score?: number | null };
type SummaryField = { label: string; value: string; wide: boolean };

const props = defineProps<{ mediaItem: PlexMediaDTO; summaryLabel?: string }>();
const { t, locale } = useI18n();
const mediaStore = useMediaStore();
const serverStore = useServerStore();
const enrichment = shallowRef<PlexMediaEnrichmentDTO | null>(null);
const loading = shallowRef(true);
const expanded = ref(false);
const cast = computed<string[]>(() => {
	if (props.mediaItem.type === PlexMediaType.MusicArtist) return [];
	const credits = get(enrichment)?.cast;
	return credits?.length ? credits : props.mediaItem.cast ?? [];
});
const roleIds = computed(() => {
	const ids = new Map<string, number | null>();
	for (const { name, id } of props.mediaItem.roles ?? [])
		ids.set(name, ids.has(name) && ids.get(name) !== id ? null : id);
	return ids;
});
const disclosureLabel = computed(() => {
	if (get(cast).length) return get(expanded) ? t('components.media-details-summary.hide-cast') : t('components.media-details-summary.show-cast');
	return get(expanded) ? t('components.media-details-summary.show-less') : t('components.media-details-summary.show-more');
});
const opened = ref(false);
const allCast = ref(false);
const columns = ref(2);
const castGrid = useTemplateRef<HTMLElement>('castGrid');
const previewCount = computed(() => get(columns) * 3);
const visibleCast = computed(() => get(allCast) ? get(cast) : get(cast).slice(0, get(previewCount)));
useResizeObserver(castGrid, ([entry]) => {
	const width = entry?.contentRect.width;
	if (width) set(columns, width < 330 ? 1 : width < 650 ? 2 : Math.min(5, Math.floor(width / 215)));
});
watch(expanded, (value) => {
	if (value) set(opened, true);
	else set(allCast, false);
});

function initials(name: string) {
	const words = name.trim().split(/\s+/);
	return `${words[0]?.[0] ?? ''}${words.length > 1 ? words.at(-1)?.[0] ?? '' : ''}`.toUpperCase();
}

const providerIcons: Record<string, Pick<SummaryLink, 'icon' | 'color'>> = {
	Radarr: { icon: 'img:/img/logo/radarr.svg' },
	Sonarr: { icon: 'img:/img/logo/sonarr.svg' },
	'Last.fm': { icon: fabLastfm, color: '#e31b23' },
	Discogs: { icon: 'mdi-album', color: '#dfab45' },
	Trakt: { icon: 'img:/img/logo/trakt.svg' },
	'Rotten Tomatoes': { icon: 'img:/img/logo/rottentomatoes.svg' },
};

const links = computed(() => {
	const item = props.mediaItem;
	const result: SummaryLink[] = [];
	const imdb = item.imdbId && /^tt\d+$/.test(item.imdbId) ? item.imdbId : null;
	const movie = item.type === PlexMediaType.Movie;
	const extraLinks = get(enrichment)?.links ?? [];
	if (imdb)
		result.push({ label: 'IMDb', icon: fabImdb, color: '#f5c518', url: `https://www.imdb.com/title/${imdb}/`, score: get(enrichment)?.imdbRating ?? null });
	if (item.tmdbId && item.tmdbId > 0)
		result.push({ label: 'TMDB', icon: 'img:/img/logo/tmdb.svg', url: movie
			? `https://www.themoviedb.org/movie/${item.tmdbId}`
			: item.type === PlexMediaType.TvShow ? `https://www.themoviedb.org/tv/${item.tmdbId}` : '', score: get(enrichment)?.tmdbRating ?? null });
	if (item.type === PlexMediaType.TvShow && item.tvdbId && item.tvdbId > 0)
		result.push({ label: 'TVDB', url: `https://thetvdb.com/dereferrer/series/${item.tvdbId}`, icon: 'img:/img/logo/tvdb.svg' });
	if (movie && item.tmdbId && item.tmdbId > 0)
		result.push({ label: 'Letterboxd', url: `https://letterboxd.com/tmdb/${item.tmdbId}/`, icon: 'img:/img/logo/letterboxd.svg' });
	if (imdb && (movie || item.type === PlexMediaType.TvShow)) {
		const type = movie ? 'movie' : 'show';
		if (!extraLinks.some((link) => link.label === 'Trakt'))
			result.push({ label: 'Trakt', url: `https://trakt.tv/${type}s/${imdb}`, icon: 'img:/img/logo/trakt.svg' });
		result.push({ label: 'MDBList', url: `https://mdblist.com/${type}/${imdb}`, icon: 'mdi-format-list-checks', color: '#38b8a2' });
		if (movie)
			result.push({ label: 'MovieChat', url: `https://moviechat.org/${imdb}/`, icon: 'mdi-forum', color: '#52b9ed' });
	}
	if (item.type === PlexMediaType.MusicArtist && item.musicBrainzArtistId && /^[\da-f]{8}-(?:[\da-f]{4}-){3}[\da-f]{12}$/i.test(item.musicBrainzArtistId))
		result.push({ label: 'MusicBrainz', url: `https://musicbrainz.org/artist/${encodeURIComponent(item.musicBrainzArtistId)}`, icon: 'img:/img/logo/musicbrainz.svg' });
	const machineIdentifier = serverStore.getServer(item.plexServerId)?.machineIdentifier;
	if (machineIdentifier && item.plexApiRatingKey > 0)
		result.push({ label: t('components.media-details-summary.open-in-plex'), url: `https://app.plex.tv/desktop/#!/server/${encodeURIComponent(machineIdentifier)}/details?key=%2Flibrary%2Fmetadata%2F${item.plexApiRatingKey}`, icon: 'img:/img/logo/plex.svg' });
	for (const link of extraLinks) {
		const provider = link.label.split(' (')[0]!;
		const add = (provider === 'Radarr' || provider === 'Sonarr') && link.url.includes('/add/new?term=');
		const label = add ? t('components.media-details-summary.add-to', { name: link.label }) : link.label;
		result.push({ label, url: link.url, ...(providerIcons[provider] ?? { icon: 'mdi-open-in-new' }) });
	}
	return result.filter((link) => link.url);
});

const summary = computed(() => {
	const item = props.mediaItem;
	const rich = get(enrichment);
	const values: SummaryField[] = [];
	const add = (label: string, value: string | number | string[] | null | undefined) => {
		const text = Array.isArray(value) ? value.filter(Boolean).join(', ') : value;
		if (text !== null && text !== undefined && text !== '')
			values.push({ label, value: String(text), wide: Array.isArray(value) && value.length > 1 });
	};
	add(t('components.media-details-summary.original-title'), rich?.originalTitle);
	add(t('components.media-details-summary.studio'), item.studio);
	add(t('components.media-details-summary.rating'), item.contentRating);
	const date = item.originallyAvailableAt?.slice(0, 10);
	if (date && !date.startsWith('0001-') && Number.isFinite(Date.parse(date)))
		add(t('components.media-details-summary.release-date'), new Date(date).toLocaleDateString(get(locale), { timeZone: 'UTC', dateStyle: 'medium' }));
	else if (item.year > 0) add(t('components.media-details-summary.year'), item.year);
	if (item.duration > 0 && (item.type === PlexMediaType.Movie || item.type === PlexMediaType.OtherVideos))
		add(t('components.media-details-summary.runtime'), item.duration < 60 ? `${item.duration} s` : `${Math.round(item.duration / 60)} min`);
	const primaryCount = values.length;
	add(t('components.media-details-summary.director'), rich?.directors);
	add(t('components.media-details-summary.writers'), rich?.writers);
	add(t('components.media-details-summary.edition'), rich?.editionTitle);
	if (item.type === PlexMediaType.TvShow) {
		add(t('components.media-details-summary.network'), rich?.network);
		add(t('components.media-details-summary.status'), rich?.status);
		add(t('components.media-details-summary.end-year'), rich?.endYear);
		add(t('components.media-details-summary.episode-runtime'), rich?.episodeRuntimeMinutes ? `${rich.episodeRuntimeMinutes} min` : null);
	}
	if (item.type === PlexMediaType.TvShow)
		add(t('components.media-details-summary.creators'), rich?.creators);
	if (item.type === PlexMediaType.MusicArtist)
		add(t('components.media-details-summary.members'), rich?.members);
	return { primary: values.slice(0, primaryCount), extra: values.slice(primaryCount) };
});
const hasMore = computed(() => get(cast).length > 0 || get(summary).extra.length > 0);

watch([() => props.mediaItem.id, () => props.mediaItem.type], ([mediaId, mediaType], _previous, onCleanup) => {
	set(loading, true);
	set(enrichment, null);
	set(expanded, false);
	set(opened, false);
	set(allCast, false);
	const subscription = mediaStore.getMediaEnrichment(mediaId, mediaType).pipe(
		take(1),
		catchError(() => of(null)),
	).subscribe((result) => {
		set(enrichment, result);
		set(loading, false);
	});
	onCleanup(() => subscription.unsubscribe());
}, { immediate: true });
</script>

<style scoped lang="scss">
.media-detail-summary {
	min-width: 0;
}

.media-detail-facts {
	display: flex;
	flex-direction: column;
	padding: 0.5rem 1rem 0.75rem;
}

.media-detail-credits:has(+ .media-detail-summary__cast) {
	padding-bottom: 1rem;
}

.media-detail-summary__fields {
	display: grid;
	grid-template-columns: repeat(auto-fit, minmax(min(100%, 11rem), 1fr));
	gap: 0.75rem 1rem;
	margin: 0;
}

.media-detail-summary__links {
	display: flex;
	flex-wrap: wrap;
	gap: 0.35rem 0.9rem;
	align-items: center;
	min-height: 2.25rem;
	margin-bottom: 0.6rem;
}

.media-detail-summary__score {
	min-width: 5ch;
	white-space: pre;
	font-variant-numeric: tabular-nums;
}

.media-detail-summary__cast {
	--portrait-size: 44px;

	@media (max-width: $breakpoint-sm-max) {
		--portrait-size: 40px;
	}

	ul {
		display: grid;
		grid-template-columns: repeat(var(--cast-columns), minmax(0, 1fr));
		gap: 0.5rem 1rem;
		padding: 0;
		margin: 0.25rem 0 0;
		list-style: none;
	}

	:deep(.media-detail-filters__value) { width: 100%; }
	:deep(.media-detail-filters a) { padding: 0.25rem; }

	.media-detail-person {
		display: grid;
		grid-template-columns: var(--portrait-size) minmax(0, 1fr);
		align-items: center;
		gap: 0.625rem;
		min-height: var(--portrait-size);
		font-size: 0.875rem;
	}

}

.media-detail-portrait {
	position: relative;
	display: grid;
	place-items: center;
	width: var(--portrait-size);
	height: var(--portrait-size);
	border-radius: 50%;
	overflow: hidden;
	background: rgba(128, 128, 128, 0.2);
	font-weight: 600;

	&::before {
		content: attr(data-initials);
	}

	&__photo {
		position: absolute;
		inset: 0;
		background-position: center;
		background-size: cover;
		background-repeat: no-repeat;
	}
}

.media-detail-summary__link {
	display: inline-flex;
	align-items: center;
	min-height: 2.25rem;
	min-width: 0;
	color: inherit;
	font-weight: 600;
	white-space: nowrap;
	text-decoration: none;
	cursor: pointer;
	padding-inline: 0.375rem;
	margin-inline: -0.375rem;
	border-radius: 0.375rem;

	&:hover,
	&:focus-visible {
		background: color-mix(in srgb, var(--q-primary) 16%, transparent);
	}
}

.media-detail-summary__link .q-icon {
	flex: none;
	margin-right: 0.35rem;
}

@media (pointer: coarse) {
	.media-detail-summary__link { min-height: 44px; }
}

.media-detail-summary__field {
	min-width: 0;
	max-width: 100%;
}

.media-detail-summary__field--wide {
	grid-column: 1 / -1;
}

.media-detail-summary__field dt {
	white-space: nowrap;
}

:slotted(.media-detail-availability__item) {
	display: flex;
	flex-direction: column;
	min-width: 0;
}

.media-detail-summary__field dt,
.media-detail-summary__field strong,
:deep(.media-detail-availability__item > strong) {
	font-size: 0.8125rem;
	font-weight: 600;
	line-height: 1.5;
}

.media-detail-summary__field dd {
	margin: 0;
	line-height: 1.5rem;
}

@media (max-width: $breakpoint-xs-max) {
	.media-detail-facts {
		padding: 0.5rem;

		.media-detail-summary__fields {
			margin-left: calc(100px + 1rem);
			min-height: 104px;
			display: flex;
			flex-wrap: wrap;
			gap: 0.375rem 0.75rem;
			align-content: start;
		}
	}

	.media-detail-summary__field {
		max-width: 100%;
	}

	.media-detail-summary__links {
		order: 1;
		margin: 0.75rem 0 0;
	}
}

.media-detail-summary__link:focus-visible {
	outline: 2px solid currentColor;
	outline-offset: 3px;
}
</style>
