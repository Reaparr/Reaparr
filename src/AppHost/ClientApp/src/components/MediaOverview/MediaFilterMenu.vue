<template>
	<q-menu
		class="media-filter-popup"
		:offset="[0, 12]"
		:no-esc-dismiss="showMenuSearch"
		@hide="goBackToMainMenu">
		<q-list
			class="media-filter-menu-list"
			@keyup.esc="closeSearch">
			<!-- Categories -->
			<template v-if="menuIndex === MediaMetaDataTypes.None">
				<q-item
					v-close-popup
					data-cy="media-filter-menu-all"
					clickable
					@click="clearMetadataFilter()">
					<q-item-section>{{ t('components.media-filter-menu.all') }}</q-item-section>
				</q-item>
				<q-separator />
				<q-item
					v-for="item in menuItems"
					:key="item.type"
					:data-cy="`media-filter-menu-category-${item.type}`"
					clickable
					@click="onMenuOpen(item.type)">
					<q-item-section>{{ item.text }}</q-item-section>
				</q-item>
			</template>
			<!-- Menu Level 2 -->
			<template v-else>
				<q-item
					data-cy="media-filter-back"
					clickable
					@click="goBackToMainMenu()">
					<q-item-section avatar>
						<q-icon
							size="2em"
							name="mdi-chevron-left" />
					</q-item-section>
					<q-item-section>{{ categoryLabel }}</q-item-section>
					<q-item-section side>
						<IconButton
							ref="searchButton"
							cy="media-filter-search"
							:aria-label="searchLabel"
							:aria-expanded="showMenuSearch"
							icon="mdi-magnify"
							@click.stop="toggleMenuSearch" />
					</q-item-section>
				</q-item>
				<!-- Search Input -->
				<q-item v-if="showMenuSearch">
					<q-input
						v-model="menuFilterQuery"
						:aria-label="searchLabel"
						autofocus
						color="red"
						class="full-width"
						dense />
				</q-item>
				<q-separator />
				<div
					v-if="optionsLoading"
					data-cy="media-filter-loading"
					class="q-pa-md text-center">
					<QSpinnerDots
						size="2em"
						color="primary" />
				</div>
				<div
					v-else-if="optionsError"
					class="q-pa-md text-center"
					role="alert">
					<div>{{ t('components.media-filter-menu.load-error') }}</div>
					<q-btn
						flat
						data-cy="media-filter-retry"
						:label="t('components.media-filter-menu.retry')"
						@click="retryOptions" />
				</div>
				<q-item v-else-if="!hasOptions">
					<q-item-section role="status">
						{{ isLanguageMenu ? t('components.media-filter-menu.no-languages') : t('components.media-filter-menu.no-options') }}
					</q-item-section>
				</q-item>
				<QVirtualScroll
					v-else-if="menuIndex !== MediaMetaDataTypes.Quality && menuIndex !== MediaMetaDataTypes.ComparisonState"
					:key="menuFilterQuery"
					v-slot="{ item: option }"
					class="media-filter-options"
					data-cy="media-filter-options"
					:items="visibleOptions"
					:virtual-scroll-item-size="48">
					<div
						:key="option.id"
						class="row no-wrap items-center q-pr-sm">
						<q-item
							class="col"
							:data-cy="isLanguageMenu ? `media-filter-language-${menuIndex}-${option.id}` : `media-filter-${menuIndex}-${option.id}`"
							:aria-pressed="option.id === filterOptions.selected"
							role="button"
							clickable
							@click="selectOption(option.id)">
							<q-item-section avatar>
								<q-icon
									v-if="option.id === filterOptions.selected"
									name="mdi-check" />
							</q-item-section>
							<q-item-section>{{ option.name }}</q-item-section>
						</q-item>
						<IconButton
							:cy="`media-filter-favorite-${menuIndex}-${option.id}`"
							:aria-label="t('components.media-filter-menu.favorite', { name: option.name })"
							:aria-pressed="isFavorite(option)"
							:icon="isFavorite(option) ? 'mdi-star' : 'mdi-star-outline'"
							:class="isFavorite(option) ? 'text-amber' : 'text-grey-5'"
							size="md"
							@click="toggleFavorite(option)" />
					</div>
				</QVirtualScroll>
				<QScroll
					v-else
					:fit="false"
					width="100%"
					:height="'260px'">
					<!-- Show Quality Sub-Menu -->
					<template v-if="menuIndex === MediaMetaDataTypes.Quality">
						<q-item
							v-for="qualityDto in qualityOptions"
							:key="qualityDto.name"
							clickable
							@click="selectQuality(qualityDto.id)">
							<q-item-section avatar>
								<q-icon
									v-if="qualityDto.id === mediaOverviewStore.metadata.qualityId"
									name="mdi-check" />
							</q-item-section>
							<q-item-section>
								<MediaVideoQuality :quality="qualityDto.quality" />
							</q-item-section>
						</q-item>
					</template>

					<!-- Show Comparison State Sub-Menu -->
					<template v-if="menuIndex === MediaMetaDataTypes.ComparisonState">
						<q-item
							v-for="comparisonState in comparisonStateOptions"
							:key="comparisonState.value"
							clickable
							@click="selectComparisonState(comparisonState.value)">
							<q-item-section avatar>
								<q-icon
									v-if="comparisonState.value === mediaOverviewStore.metadata.comparisonState"
									name="mdi-check" />
							</q-item-section>
							<q-item-section>
								<MediaComparisonStateButton
									:comparison-state="comparisonState.value"
									:media-type="mediaOverviewStore.getMediaType"
									show-label
									dense
									flat
									:cy="`comparison-filter-option-${comparisonState.value}`" />
							</q-item-section>
						</q-item>
					</template>
				</QScroll>
			</template>
		</q-list>
	</q-menu>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { type IMediaFilterOption, useMediaFilterFavorites } from '@composables';
import { PlexMediaComparisonState, PlexMediaType } from '@dto';
import { MediaMetaDataTypes } from '@enums';
import type IconButton from '@components/Buttons/IconButton.vue';
import { useLibraryStore, useMediaOverviewStore, useServerStore } from '@store';

const telemetry = useTelemetry();
const mediaOverviewStore = useMediaOverviewStore();
const libraryStore = useLibraryStore();
const serverStore = useServerStore();
const { t } = useI18n();

const menuIndex = ref<MediaMetaDataTypes>(MediaMetaDataTypes.None);
const showMenuSearch = ref(false);
const searchButton = useTemplateRef<InstanceType<typeof IconButton>>('searchButton');
const menuFilterQuery = ref<string>('');
const { isFavorite, toggleFavorite, pinFavorites } = useMediaFilterFavorites(menuIndex);

const normalizedQuery = computed(() => get(menuFilterQuery).trim().toLowerCase());
const menuItems = computed((): { text: string; type: MediaMetaDataTypes }[] => {
	const isMovieOrTv = [PlexMediaType.Movie, PlexMediaType.TvShow].includes(mediaOverviewStore.getMediaType);
	return [
		{
			text: t('components.media-filter-menu.meta-data.country'),
			type: MediaMetaDataTypes.Country,
		},
		{
			text: t('components.media-filter-menu.meta-data.genre'),
			type: MediaMetaDataTypes.Genres,
		},
		{
			text: t('components.media-filter-menu.meta-data.roles'),
			type: MediaMetaDataTypes.Roles,
		},
		{
			text: t('components.media-filter-menu.meta-data.quality'),
			type: MediaMetaDataTypes.Quality,
		},
		{
			text: t('components.media-filter-menu.meta-data.comparison-state'),
			type: MediaMetaDataTypes.ComparisonState,
		},
		{
			text: t('components.media-filter-menu.meta-data.audio-language'),
			type: MediaMetaDataTypes.AudioLanguage,
		},
		{
			text: t('components.media-filter-menu.meta-data.subtitle-language'),
			type: MediaMetaDataTypes.SubtitleLanguage,
		},
		{
			text: t('components.media-filter-menu.meta-data.lyrics-language'),
			type: MediaMetaDataTypes.LyricsLanguage,
		},
	].filter((item) => {
		switch (item.type) {
			case MediaMetaDataTypes.Quality:
				return mediaOverviewStore.getSupportsVideoQuality;
			case MediaMetaDataTypes.ComparisonState:
				return mediaOverviewStore.getSupportsComparison;
			case MediaMetaDataTypes.AudioLanguage:
				return mediaOverviewStore.getSupportsAudioLanguage;
			case MediaMetaDataTypes.SubtitleLanguage:
				return mediaOverviewStore.getSupportsSubtitleLanguage;
			case MediaMetaDataTypes.LyricsLanguage:
				return mediaOverviewStore.getSupportsLyricsFilters;
			case MediaMetaDataTypes.Country:
				return isMovieOrTv || mediaOverviewStore.availableCountryIds.length > 0;
			case MediaMetaDataTypes.Genres:
				return isMovieOrTv || mediaOverviewStore.availableGenreIds.length > 0;
			case MediaMetaDataTypes.Roles:
				return isMovieOrTv || mediaOverviewStore.metadataList.roleCount > 0;
			default:
				return false;
		}
	});
});
const categoryLabel = computed(() => get(menuItems).find((item) => item.type === get(menuIndex))?.text);
const searchLabel = computed(() => t('components.media-filter-menu.search', { category: get(categoryLabel) }));
const optionsLoading = computed(() => {
	if (get(menuIndex) === MediaMetaDataTypes.ComparisonState) return false;
	if (get(menuIndex) === MediaMetaDataTypes.Roles) return mediaOverviewStore.rolesLoading;
	return mediaOverviewStore.filterMetadataLoading || (!get(isLanguageMenu) && mediaOverviewStore.metadataLoading);
});
const optionsError = computed(() => {
	if (get(menuIndex) === MediaMetaDataTypes.ComparisonState) return false;
	if (get(menuIndex) === MediaMetaDataTypes.Roles) return mediaOverviewStore.rolesError;
	return mediaOverviewStore.filterMetadataError || (!get(isLanguageMenu) && mediaOverviewStore.metadataError);
});
const isOwnedLibrary = computed(() => {
	if (mediaOverviewStore.allMediaMode)
		return false;

	const serverId = libraryStore.getLibrary(mediaOverviewStore.libraryId)?.plexServerId ?? 0;
	return serverStore.getServer(serverId)?.owned ?? false;
});
const possibleComparisonStates = computed((): PlexMediaComparisonState[] => {
	if (mediaOverviewStore.getMediaType === PlexMediaType.MusicArtist) {
		return [
			PlexMediaComparisonState.NotCompared,
			PlexMediaComparisonState.Owned,
			PlexMediaComparisonState.Pending,
			PlexMediaComparisonState.Partial,
			...(get(isOwnedLibrary) ? [] : [PlexMediaComparisonState.Missing]),
		];
	}

	const baseStates = [
		PlexMediaComparisonState.NotCompared,
		PlexMediaComparisonState.Owned,
		PlexMediaComparisonState.HigherQuality,
		PlexMediaComparisonState.Pending,
	];

	if (mediaOverviewStore.getMediaType !== PlexMediaType.TvShow)
		return get(isOwnedLibrary) ? baseStates : [...baseStates, PlexMediaComparisonState.Missing];

	return [
		...baseStates,
		...(get(isOwnedLibrary) ? [] : [PlexMediaComparisonState.Missing]),
		PlexMediaComparisonState.Partial,
		PlexMediaComparisonState.PartialAndHigherQuality,
	];
});
const comparisonStateOptions = computed(() => {
	const query = get(normalizedQuery);
	return mediaOverviewStore.getComparisonStateOptions.filter((x) => {
		if (!get(possibleComparisonStates).includes(x.value))
			return false;

		return !query || x.label.toLowerCase().includes(query);
	});
});

const isLanguageMenu = computed(() => [MediaMetaDataTypes.AudioLanguage, MediaMetaDataTypes.SubtitleLanguage, MediaMetaDataTypes.LyricsLanguage].includes(get(menuIndex)));
const filterOptions = computed(() => {
	const { metadata } = mediaOverviewStore;
	switch (get(menuIndex)) {
		case MediaMetaDataTypes.Genres:
			return { items: mediaOverviewStore.getGenres, selected: metadata.genreId };
		case MediaMetaDataTypes.Country:
			return { items: mediaOverviewStore.getCountries, selected: metadata.countryId };
		case MediaMetaDataTypes.Roles:
			return { items: mediaOverviewStore.getRoles, selected: metadata.roleId };
		case MediaMetaDataTypes.AudioLanguage:
			return languageOptions(mediaOverviewStore.availableAudioLanguages, metadata.audioLanguage);
		case MediaMetaDataTypes.SubtitleLanguage:
			return languageOptions(mediaOverviewStore.availableSubtitleLanguages, metadata.subtitleLanguage);
		case MediaMetaDataTypes.LyricsLanguage:
			return languageOptions(mediaOverviewStore.availableLyricsLanguages, metadata.lyricsLanguage);
		default:
			return { items: [], selected: null };
	}
});

function languageOptions(codes: string[], selected: string) {
	return { items: mediaOverviewStore.getLanguageOptions(codes).map(({ code, label }) => ({ id: code, name: label })), selected };
}

const matches = computed<IMediaFilterOption[]>(() => {
	const { items } = get(filterOptions);
	const query = get(normalizedQuery);
	if (!query) return items;
	return items.filter(({ name, id }) => name.toLowerCase().includes(query)
		|| (typeof id === 'string' && id.includes(query)));
});
const visibleOptions = computed(() => pinFavorites(get(matches)));

const qualityOptions = computed(() => {
	const query = get(normalizedQuery);
	return mediaOverviewStore.getQualities.filter((item) => !query || item.name.toLowerCase().includes(query));
});
const hasOptions = computed(() => {
	if (get(menuIndex) === MediaMetaDataTypes.Quality) return get(qualityOptions).length > 0;
	if (get(menuIndex) === MediaMetaDataTypes.ComparisonState) return get(comparisonStateOptions).length > 0;
	return get(visibleOptions).length > 0;
});

watch(() => get(menuIndex) === MediaMetaDataTypes.Roles && mediaOverviewStore.roles === null && !mediaOverviewStore.rolesLoading && !mediaOverviewStore.rolesError, (needsRoles) => {
	if (needsRoles) useSubscription(mediaOverviewStore.loadRoles().subscribe());
});

function retryOptions(): void {
	if (get(menuIndex) === MediaMetaDataTypes.Roles) {
		useSubscription(mediaOverviewStore.loadRoles().subscribe());
	} else {
		useSubscription(mediaOverviewStore.retryFilterMetadata().subscribe());
	}
}

function selectQuality(qualityId: number): void {
	useSubscription(mediaOverviewStore.setQualityFilter(qualityId).subscribe());
}

function selectComparisonState(comparisonState: PlexMediaComparisonState): void {
	useSubscription(mediaOverviewStore.setComparisonStateFilter(comparisonState).subscribe());
}

function selectOption(id: number | string): void {
	if (typeof id === 'string') {
		const category = get(menuIndex);
		const request = category === MediaMetaDataTypes.AudioLanguage
			? mediaOverviewStore.setAudioLanguageFilter(id)
			: category === MediaMetaDataTypes.LyricsLanguage
				? mediaOverviewStore.setLyricsLanguageFilter(id)
				: mediaOverviewStore.setSubtitleLanguageFilter(id);
		useSubscription(request.subscribe());
		return;
	}
	switch (get(menuIndex)) {
		case MediaMetaDataTypes.Genres:
			useSubscription(mediaOverviewStore.setGenreFilter(id).subscribe());
			break;
		case MediaMetaDataTypes.Country:
			useSubscription(mediaOverviewStore.setCountryFilter(id).subscribe());
			break;
		case MediaMetaDataTypes.Roles:
			useSubscription(mediaOverviewStore.setRoleFilter(id).subscribe());
			break;
	}
}

function onMenuOpen(category: MediaMetaDataTypes) {
	set(menuIndex, category);
	set(menuFilterQuery, '');
}
function closeSearch(event: KeyboardEvent) {
	if (!get(showMenuSearch) || event.isComposing) return;
	event.stopPropagation();
	if (get(menuFilterQuery)) {
		set(menuFilterQuery, '');
		return;
	}
	set(showMenuSearch, false);
	get(searchButton)?.$el.focus();
}
function toggleMenuSearch() {
	set(showMenuSearch, !get(showMenuSearch));
	set(menuFilterQuery, '');
}
function goBackToMainMenu() {
	set(menuIndex, MediaMetaDataTypes.None);
	set(showMenuSearch, false);
	set(menuFilterQuery, '');
}
function clearMetadataFilter() {
	const hadActiveFilter = mediaOverviewStore.hasActiveFilter;
	mediaOverviewStore.clearMetaDataFilter();
	if (hadActiveFilter) {
		telemetry.mediaFiltersCleared(mediaOverviewStore.libraryId, mediaOverviewStore.getMediaType);
	}

	useSubscription(mediaOverviewStore.refreshMediaData().subscribe());
}
</script>

<style lang="scss">
.media-filter-popup {
  width: min(400px, calc(100vw - 32px));
}

.media-filter-menu-list {
  overflow-wrap: anywhere;
}

.media-filter-options {
  height: 260px;
}

@media (max-width: $breakpoint-sm-max) {
  .media-filter-menu-list {
    max-height: min(70dvh, 600px);
    overflow-y: auto;
  }
}
</style>
