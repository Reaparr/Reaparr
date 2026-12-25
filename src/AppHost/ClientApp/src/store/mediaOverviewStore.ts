import Log from 'consola';
import { cloneDeep, isNumber, sortBy } from 'lodash-es';
import { acceptHMRUpdate, defineStore } from 'pinia';
import { computed, markRaw, reactive, type Ref, toRefs } from 'vue';
import { get, set } from '@vueuse/core';
import { useRouteQuery } from '@vueuse/router';
import {
	JobStatus,
	PlexMediaComparisonState,
	type PlexMediaMetadataDTO,
	type PlexMediaSlimDTO,
	type PlexMediaStatisticsDTO,
	PlexMediaType,
	ViewMode,
	type LibraryComparisonCompletedDTO,
	SortType,
	SortDirection,
} from '@dto';
import type { IMediaOverviewSort } from '@composables/event-bus';
import { type IMetaDataMediaFilter, type ISelection, type ISetupResult, type ISortOption, StoreNames } from '@interfaces';
import { plexLibraryApi, plexMediaApi } from '@api';

import { catchError, concatMap, defaultIfEmpty, every, filter, last, map, shareReplay, switchMap, takeUntil, tap } from 'rxjs/operators';
import { BehaviorSubject, defer, finalize, forkJoin, from, type Observable, of, range, Subject, type Subscription } from 'rxjs';
import { useBackgroundJobsStore, useLibraryStore, useSettingsStore } from '@store';
import {
	createDefaultMediaOverviewSort,
	getVideoQualityColor,
	parseFlexSortDsl,
	serializeFlexSortDsl,
	toggleMediaOverviewSort,
	translateVideoQuality,
} from '@composables';
import { useSubscription } from '@vueuse/rxjs';

interface IMediaOverviewStoreState {
	libraryId: number;
	pageSize: number;
	totalCount: number;
	itemsLength: number;
	sortedState: IMediaOverviewSort;
	scrollDict: Map<string, number>;
	queryHash: string;
	selection: ISelection;
	downloadButtonVisible: boolean;
	filterQuery: string;
	lastMediaItemViewed: PlexMediaSlimDTO | null;
	pendingMediaHighlightId: number | null;
	pendingMediaHighlightLibraryId: number | null;
	mediaLoadError: boolean;
	loading: boolean;
	navLoading: boolean;
	filterMetadataLoading: boolean;
	filterMetadataError: boolean;
	metadataLoading: boolean;
	metadataError: boolean;
	rolesLoading: boolean;
	rolesError: boolean;
	isDetailView: boolean;
	allMovieCount: number;
	allTvShowCount: number;
	allSeasonCount: number;
	allEpisodeCount: number;
	allFileSize: number;
	metadata: IMetaDataMediaFilter;
	metadataList: PlexMediaMetadataDTO;
	roles: PlexMediaMetadataDTO['roles'] | null;
	availableCountryIds: number[];
	availableGenreIds: number[];
	availableQualityIds: number[];
	availableAudioLanguages: string[];
	availableSubtitleLanguages: string[];
	availableLyricsLanguages: string[];
	languageEquivalents: Record<string, string[]>;
	// Meant to update to signify a reactive change in the mediaPages
	mediaPagesVersion: number;
	currentScrollIndex: number;
	scrollCommand: BehaviorSubject<{ index: number; highlight: boolean }>;
}

const VIDEO_MEDIA_TYPES: readonly PlexMediaType[] = [
	PlexMediaType.Movie,
	PlexMediaType.TvShow,
	PlexMediaType.OtherVideos,
];

export const useMediaOverviewStore = defineStore(StoreNames.MediaOverviewStore, () => {
	const defaultState: IMediaOverviewStoreState = {
		libraryId: 0,
		pageSize: 100,
		totalCount: 0,
		itemsLength: 0,
		sortedState: createDefaultMediaOverviewSort(),
		scrollDict: new Map<string, number>([['#', 0]]),
		selection: { keys: [], allSelected: false, indexKey: 0 },
		downloadButtonVisible: false,
		filterQuery: '',
		queryHash: '',
		lastMediaItemViewed: null,
		pendingMediaHighlightId: null,
		pendingMediaHighlightLibraryId: null,
		mediaLoadError: false,
		loading: false,
		navLoading: false,
		filterMetadataLoading: false,
		filterMetadataError: false,
		metadataLoading: false,
		metadataError: false,
		rolesLoading: false,
		rolesError: false,
		isDetailView: false,
		allMovieCount: 0,
		allTvShowCount: 0,
		allSeasonCount: 0,
		allEpisodeCount: 0,
		allFileSize: 0,
		metadata: {
			countryId: 0,
			roleId: 0,
			genreId: 0,
			qualityId: 0,
			comparisonState: null,
			audioLanguage: '',
			subtitleLanguage: '',
			lyricsLanguage: '',
		},
		metadataList: {
			mediaCount: 0,
			roleCount: 0,
			countryCount: 0,
			genreCount: 0,
			qualityCount: 0,
			roles: [],
			countries: [],
			genres: [],
			qualities: [],
			supportedSorts: [],
		},
		roles: null,
		availableCountryIds: [],
		availableGenreIds: [],
		availableQualityIds: [],
		availableAudioLanguages: [],
		availableSubtitleLanguages: [],
		availableLyricsLanguages: [],
		languageEquivalents: {},
		mediaPagesVersion: 0,
		currentScrollIndex: 0,
		scrollCommand: new BehaviorSubject<{ index: number; highlight: boolean }>({ index: 0, highlight: false }),
	};

	const state = reactive<IMediaOverviewStoreState>(cloneDeep(defaultState));
	const settingsStore = useSettingsStore();
	const libraryStore = useLibraryStore();
	const telemetry = useTelemetry();
	const { $i18n } = useNuxtApp();
	const languageNames = computed(() => new Intl.DisplayNames(get($i18n.locale), { type: 'language' }));
	const mediaPages = new Map<number, readonly PlexMediaSlimDTO[]>();
	const pendingPages = new Map<number, Observable<PlexMediaStatisticsDTO | null>>();
	const comparisonRefreshKeysInFlight = new Map<string, number>();
	const selectedSources = new Map<number, Pick<PlexMediaSlimDTO, 'plexLibraryId' | 'plexServerId' | 'type'>>();
	let jobSubscription: Subscription | undefined;

	const searchQuery = useRouteQuery('q', '', { mode: 'replace' });
	const countryIdQuery = useRouteQuery('countryId', 0, { mode: 'replace' });
	const genreIdQuery = useRouteQuery('genreId', 0, { mode: 'replace' });
	const roleIdQuery = useRouteQuery('roleId', 0, { mode: 'replace' });
	const qualityIdQuery = useRouteQuery('qualityId', 0, { mode: 'replace' });
	const comparisonStateQuery = useRouteQuery<string>('comparisonState', '', { mode: 'replace' });
	const scrollIndexQuery = useRouteQuery('scrollIndex', 0, { mode: 'replace' });
	const sortQuery = useRouteQuery('sort', '', { mode: 'replace' });
	const audioLanguageQuery = useRouteQuery<string>('audioLanguage', '', { mode: 'replace' });
	const subtitleLanguageQuery = useRouteQuery<string>('subtitleLanguage', '', { mode: 'replace' });
	const lyricsLanguageQuery = useRouteQuery<string>('lyricsLanguage', '', { mode: 'replace' });

	let requestGeneration = 0;
	let cancelSubject$ = new Subject<void>();
	let initializationRequestId = 0;
	let initializationCancelSubject$ = new Subject<void>();
	let metadataRequestGeneration = 0;
	let metadataCancelSubject$ = new Subject<void>();
	let navigationRequestCount = 0;
	let filterMetadataRequestId = 0;
	let metadataRequestId = 0;

	// Media requests can be replaced by search/filter refreshes without interrupting
	// the library lookup and metadata required by the active initialization.
	const actions = {
		setup(): Observable<ISetupResult> {
			const jobs = useBackgroundJobsStore();
			jobSubscription?.unsubscribe();
			jobSubscription = jobs.getLibraryComparisonJobUpdate(JobStatus.Completed).pipe(
				filter(({ data }) => Array.isArray(data?.affectedLibraryIds)),
				switchMap(({ data }) => actions.refreshCurrentMediaDataWhenComparisonCompleted(data)),
			).subscribe();
			return of({ name: StoreNames.MediaOverviewStore, isSuccess: true });
		},
		cancelPendingRequests() {
			Log.debug('Cancelling pending media requests');
			invalidateMetadataGeneration();
			invalidateRequestGeneration();
			state.loading = false;
		},

		clearLibraryMediaData(libraryId: number): void {
			Log.debug('Clearing media overview data for disabled library', { libraryId });
			actions.cancelPendingRequests();
			invalidateLibraryInitialization();
			state.libraryId = libraryId;
			clearOverviewResults();
			state.selection = cloneDeep(defaultState.selection);
			selectedSources.clear();
			state.downloadButtonVisible = false;
			state.lastMediaItemViewed = null;
			actions.clearPendingMediaHighlight();
			state.isDetailView = false;
		},
		refreshAfterLibrariesDisabled(libraryIds: number[]) {
			const keys = state.selection.keys.filter((id) => !libraryIds.includes(selectedSources.get(id)?.plexLibraryId ?? 0));
			if (keys.length !== state.selection.keys.length) {
				rememberSelection({ ...state.selection, keys, allSelected: false });
			}
			clearOverviewResults();
			state.loading = true;
			return actions.refreshMediaDataWithMetadata();
		},
		refreshLoadedPages(): Observable<PlexMediaStatisticsDTO | null> {
			const generation = requestGeneration;
			const currentPage = actions.getPageForIndex(Math.max(0, state.currentScrollIndex - 1));
			const pages = [...mediaPages.keys()];
			const index = pages.indexOf(currentPage);
			if (index > 0) pages.unshift(...pages.splice(index, 1));
			return from(pages).pipe(
				concatMap((page) => requestMediaPageForGeneration(page, state.pageSize, true, generation)),
				last(null, null),
				takeUntil(cancelSubject$),
			);
		},
		refreshCurrentMediaDataWhenComparisonCompleted(notification: LibraryComparisonCompletedDTO): Observable<PlexMediaStatisticsDTO | null> {
			const mediaType = get(getters.getMediaType);
			const libraryId = state.libraryId;

			if (libraryId <= 0 || mediaType !== notification.mediaType || !notification.affectedLibraryIds.includes(libraryId)) {
				return of(null);
			}

			const refreshKey = getters.getCurrentRequestKey();
			if (comparisonRefreshKeysInFlight.has(refreshKey)) {
				return of(null);
			}

			const generation = requestGeneration;
			comparisonRefreshKeysInFlight.set(refreshKey, generation);
			return actions.refreshLoadedPages().pipe(
				finalize(() => {
					if (comparisonRefreshKeysInFlight.get(refreshKey) === generation) {
						comparisonRefreshKeysInFlight.delete(refreshKey);
					}
				}),
				map(() => null),
			);
		},
		initializeLibrary(libraryId: number): Observable<PlexMediaStatisticsDTO | null> {
			const pendingMediaHighlightId = state.pendingMediaHighlightId;
			const pendingMediaHighlightLibraryId = state.pendingMediaHighlightLibraryId;

			Log.debug('Initializing library', { libraryId, mediaType: get(getters.getMediaType) });

			actions.$reset();
			const generation = requestGeneration;
			const initializationId = initializationRequestId;
			// Update state
			state.libraryId = libraryId;
			if (pendingMediaHighlightLibraryId === libraryId) {
				state.pendingMediaHighlightId = pendingMediaHighlightId;
				state.pendingMediaHighlightLibraryId = pendingMediaHighlightLibraryId;
			}

			// Apply url query params
			actions.applyRouteQueryState();

			// Load the library first so metadata requests use the resolved media type.
			return defer(() =>
				state.libraryId > 0
					? libraryStore.refreshLibrary(state.libraryId)
					: of(null),
			).pipe(
				takeUntil(initializationCancelSubject$),
				switchMap(() => {
					if (!isLibraryInitializationActive(initializationId)) {
						return of(null);
					}
					const library = libraryStore.getLibrary(state.libraryId);
					if (library && (!library.isEnabled || library.syncedAt == null)) {
						state.loading = false;
						return of(null);
					}

					return loadOverview(generation).pipe(map(([media]) => media));
				}),
			);
		},
		refreshMetaData() {
			const requestId = ++metadataRequestId;
			const cancelSubject = metadataCancelSubject$;
			const metadataGeneration = metadataRequestGeneration;
			state.metadataLoading = true;
			state.metadataError = false;
			return plexLibraryApi.getLibraryMediaMetadata(state.libraryId, { excludeRoles: true, ...metadataScope() }).pipe(
				takeUntil(cancelSubject),
				tap((result) => {
					if (!isMetadataGenerationActive(metadataGeneration) || requestId !== metadataRequestId) return;
					if (!result.isSuccess || !result.value?.supportedSorts.length) {
						state.metadataError = true;
						return;
					}
					state.metadataList = Object.freeze(result.value);
					normalizeMetadataState();
				}),
				finalize(() => {
					if (isMetadataGenerationActive(metadataGeneration) && requestId === metadataRequestId) {
						state.metadataLoading = false;
					}
				}),
			);
		},
		refreshFilterMetadata() {
			const requestId = ++filterMetadataRequestId;
			const cancelSubject = metadataCancelSubject$;
			const metadataGeneration = metadataRequestGeneration;
			state.filterMetadataLoading = true;
			state.filterMetadataError = false;
			return plexLibraryApi.getMetadataFilter(state.libraryId, { excludeRoles: true, ...metadataScope() }).pipe(
				takeUntil(cancelSubject),
				tap((result) => {
					if (!isMetadataGenerationActive(metadataGeneration) || requestId !== filterMetadataRequestId) return;
					if (!result.isSuccess || !result.value) {
						state.filterMetadataError = true;
						return;
					}
					state.availableCountryIds = result.value.countries ?? [];
					state.availableGenreIds = result.value.genres ?? [];
					state.availableQualityIds = result.value.qualities ?? [];
					state.availableAudioLanguages = result.value.audioLanguages ?? [];
					state.availableSubtitleLanguages = result.value.subtitleLanguages ?? [];
					state.availableLyricsLanguages = result.value.lyricsLanguages ?? [];
					state.languageEquivalents = result.value.languageEquivalents ?? {};
				}),
				finalize(() => {
					if (isMetadataGenerationActive(metadataGeneration) && requestId === filterMetadataRequestId) {
						state.filterMetadataLoading = false;
					}
				}),
			);
		},
		loadRoles(): Observable<void> {
			if (state.roles !== null || state.rolesLoading) return of(undefined);
			const generation = metadataRequestGeneration;
			state.rolesLoading = true;
			state.rolesError = false;
			return plexLibraryApi.getLibraryMediaMetadata(state.libraryId, { excludeRoles: false, ...metadataScope() }).pipe(
				takeUntil(metadataCancelSubject$),
				tap((result) => {
					if (!isMetadataGenerationActive(generation)) return;
					if (!result.isSuccess || !result.value) {
						state.rolesError = true;
						return;
					}
					state.roles = markRaw(result.value.roles);
				}),
				map(() => undefined),
				finalize(() => {
					if (isMetadataGenerationActive(generation)) state.rolesLoading = false;
				}),
			);
		},
		retryFilterMetadata() {
			return forkJoin([
				state.metadataError ? actions.refreshMetaData() : of(null),
				state.filterMetadataError ? actions.refreshFilterMetadata() : of(null),
			]);
		},
		refreshMediaDataWithMetadata() {
			invalidateMetadataGeneration();
			return loadOverview(invalidateRequestGeneration());
		},
		refreshMediaData(): Observable<PlexMediaStatisticsDTO | null> {
			return refreshMediaDataForGeneration(invalidateRequestGeneration());
		},
		retryMediaLoad(): Observable<PlexMediaStatisticsDTO | null> {
			return actions.refreshMediaData();
		},
		requestMediaPage(page: number, size: number = state.pageSize, forceRefresh: boolean = false): Observable<PlexMediaStatisticsDTO | null> {
			return requestMediaPageForGeneration(page, size, forceRefresh, requestGeneration);
		},
		// Adds the requested media page to the cache
		addMediaPage(data: PlexMediaStatisticsDTO | null) {
			if (!data) {
				Log.warn('Media page request returned no data');
				return;
			}

			if (state.queryHash !== data.queryHash) {
				if (state.queryHash) {
					Log.warn(`mediaPages was cleared, with ${state.queryHash} vs ${data.queryHash}`);
				} else {
					Log.debug(`mediaPages was initialized with ${data.queryHash}`);
				}
				mediaPages.clear();
				state.itemsLength = 0;
				if (state.queryHash) {
					state.currentScrollIndex = 0;
				}
				state.scrollDict = cloneDeep(defaultState.scrollDict);
			}

			const mediaList = Array.isArray(data.mediaList) ? data.mediaList : [];
			const previousMediaCount = mediaPages.get(data.page)?.length ?? 0;
			mediaPages.set(data.page, markRaw(mediaList));
			state.mediaPagesVersion++;
			state.queryHash = data.queryHash ?? '';
			state.itemsLength += mediaList.length - previousMediaCount;
			state.totalCount = data.mediaCount ?? data.totalCount ?? state.totalCount;

			state.allMovieCount = data.totalMovieCount;
			state.allTvShowCount = data.totalTvShowCount;
			const isTvOverview = get(getters.getMediaType) === PlexMediaType.TvShow;
			state.allSeasonCount = isTvOverview ? data.seasonCount : data.totalSeasonCount;
			state.allEpisodeCount = isTvOverview ? data.episodeCount : data.totalEpisodeCount;
			state.allFileSize = data.totalMediaSize;

			// navigationIndexes are identical across all pages — only set once
			if (state.scrollDict.size <= 1 && data.navigationIndexes?.length) {
				state.scrollDict = new Map(data.navigationIndexes.map((x) => [x.label, x.index]));
			}

			Log.debug('mediaPages', mediaPages);
		},
		getPageForIndex(index: number): number {
			return Math.floor(index / state.pageSize) + 1;
		},
		requestRange(startIndex: number, endIndex: number): Observable<(PlexMediaStatisticsDTO | null)[]> {
			const generation = requestGeneration;
			const start = Math.max(0, startIndex);
			const end = state.totalCount > 0 || mediaPages.size > 0
				? Math.min(endIndex, state.totalCount - 1)
				: endIndex;
			if (end < start) return of([]);
			const firstPage = actions.getPageForIndex(start);
			const lastPage = actions.getPageForIndex(end);
			const requests: Observable<PlexMediaStatisticsDTO | null>[] = [];

			for (let page = firstPage; page <= lastPage; page++) {
				if (!mediaPages.has(page)) {
					requests.push(requestMediaPageForGeneration(page, state.pageSize, false, generation));
				}
			}

			if (requests.length) {
				navigationRequestCount++;
				state.navLoading = true;
				return forkJoin(requests).pipe(
					finalize(() => {
						if (!isRequestGenerationActive(generation)) {
							return;
						}
						navigationRequestCount = Math.max(0, navigationRequestCount - 1);
						state.navLoading = navigationRequestCount > 0;
					}),
				);
			}

			return of([]);
		},
		scrollToIndex(scrollIndex: number, highlight = true): Observable<(PlexMediaStatisticsDTO | null)[]> {
			if (scrollIndex < 0 || scrollIndex >= state.totalCount) {
				Log.warn(`Scroll index ${scrollIndex} is out of bounds for total count ${state.totalCount}`);
				return of([]);
			}

			return actions.requestRange(scrollIndex - 50, scrollIndex + 51).pipe(
				tap(() => state.scrollCommand.next({ index: scrollIndex, highlight })),
			);
		},
		setCountryFilter(countryId?: number | null): Observable<PlexMediaStatisticsDTO | null> {
			return of(countryId).pipe(
				map((x) => isNumber(x) && x > 0 ? x : 0),
				tap((value) => {
					state.metadata.countryId = value;
					set(countryIdQuery, value > 0 ? value : undefined);
					telemetry.mediaCountryFilterChanged(value, state.libraryId, get(getters.getMediaType));
				}),
				switchMap(() => actions.refreshMediaData()),
			);
		},

		setRoleFilter(roleId?: number | null): Observable<PlexMediaStatisticsDTO | null> {
			return of(roleId).pipe(
				map((x) => isNumber(x) && x > 0 ? x : 0),
				tap((value) => {
					state.metadata.roleId = value;
					set(roleIdQuery, value > 0 ? value : undefined);
					telemetry.mediaRoleFilterChanged(value, state.libraryId, get(getters.getMediaType));
				}),
				switchMap(() => actions.refreshMediaData()),
			);
		},

		setGenreFilter(genreId?: number | null): Observable<PlexMediaStatisticsDTO | null> {
			return of(genreId).pipe(
				map((x) => isNumber(x) && x > 0 ? x : 0),
				tap((value) => {
					state.metadata.genreId = value;
					set(genreIdQuery, value > 0 ? value : undefined);
					telemetry.mediaGenreFilterChanged(value, state.libraryId, get(getters.getMediaType));
				}),
				switchMap(() => actions.refreshMediaData()),
			);
		},

		setQualityFilter(qualityId?: number | null): Observable<PlexMediaStatisticsDTO | null> {
			return of(qualityId).pipe(
				map((x) => get(getters.getSupportsVideoQuality) && isNumber(x) && x > 0 ? x : 0),
				tap((value) => {
					state.metadata.qualityId = value;
					set(qualityIdQuery, value > 0 ? value : undefined);
					telemetry.mediaQualityFilterChanged(value, state.libraryId, get(getters.getMediaType));
				}),
				switchMap(() => actions.refreshMediaData()),
			);
		},

		setAudioLanguageFilter(audioLanguage?: string | null): Observable<PlexMediaStatisticsDTO | null> {
			return setStreamLanguageFilter('audioLanguage', audioLanguageQuery, audioLanguage);
		},
		setSubtitleLanguageFilter(subtitleLanguage?: string | null): Observable<PlexMediaStatisticsDTO | null> {
			return setStreamLanguageFilter('subtitleLanguage', subtitleLanguageQuery, subtitleLanguage);
		},
		setLyricsLanguageFilter(lyricsLanguage?: string | null): Observable<PlexMediaStatisticsDTO | null> {
			return setStreamLanguageFilter('lyricsLanguage', lyricsLanguageQuery, lyricsLanguage);
		},
		setComparisonStateFilter(comparisonState?: PlexMediaComparisonState | null): Observable<PlexMediaStatisticsDTO | null> {
			return of(comparisonState).pipe(
				map(normalizeComparisonState),
				tap((value) => {
					state.metadata.comparisonState = value;
					set(comparisonStateQuery, value ?? undefined);
					telemetry.mediaComparisonFilterChanged(value, state.libraryId, get(getters.getMediaType));
				}),
				switchMap(() => actions.refreshMediaData()),
			);
		},

		resetMetaDataFilterState() {
			state.metadata = { ...defaultState.metadata };
		},
		clearMetaDataFilter() {
			actions.resetMetaDataFilterState();
			set(countryIdQuery, undefined);
			set(roleIdQuery, undefined);
			set(genreIdQuery, undefined);
			set(qualityIdQuery, undefined);
			set(comparisonStateQuery, undefined);
			set(audioLanguageQuery, undefined);
			set(subtitleLanguageQuery, undefined);
			set(lyricsLanguageQuery, undefined);
		},
		applyRouteQueryState() {
			const search = String(get(searchQuery)).trim();
			const countryId = Number(get(countryIdQuery));
			const genreId = Number(get(genreIdQuery));
			const roleId = Number(get(roleIdQuery));
			const qualityId = Number(get(qualityIdQuery));
			const comparisonState = String(get(comparisonStateQuery)).trim();
			const mediaType = get(getters.getMediaType);
			const canNormalizeLanguages = mediaType !== PlexMediaType.None;
			const scrollIndex = Number(get(scrollIndexQuery));

			state.metadata.audioLanguage = restoreStreamLanguage(audioLanguageQuery, !canNormalizeLanguages || get(getters.getSupportsAudioLanguage));
			state.metadata.subtitleLanguage = restoreStreamLanguage(subtitleLanguageQuery, !canNormalizeLanguages || get(getters.getSupportsSubtitleLanguage));
			const allowLyrics = !canNormalizeLanguages || get(getters.getSupportsLyricsFilters);
			state.metadata.lyricsLanguage = restoreStreamLanguage(lyricsLanguageQuery, allowLyrics, true);

			if (search) {
				state.filterQuery = search;
			}

			if (countryId > 0) {
				state.metadata.countryId = countryId;
			}

			if (genreId > 0) {
				state.metadata.genreId = genreId;
			}

			if (roleId > 0) {
				state.metadata.roleId = roleId;
			}

			if (qualityId > 0) {
				state.metadata.qualityId = qualityId;
			}

			const parsedComparisonState = Object.values(PlexMediaComparisonState)
				.find((candidate) => candidate === comparisonState) ?? null;
			const canNormalizeComparison = hasSortCapabilities() && mediaType !== PlexMediaType.None;
			state.metadata.comparisonState = parsedComparisonState && canNormalizeComparison
				? normalizeComparisonState(parsedComparisonState)
				: parsedComparisonState;
			if (!state.metadata.comparisonState) {
				set(comparisonStateQuery, undefined);
			}

			if (scrollIndex > 0) {
				state.currentScrollIndex = scrollIndex;
			}
			const routeSort = get(sortQuery);
			const capabilitiesReady = hasSortCapabilities() && mediaType !== PlexMediaType.None;
			const routeValue = typeof routeSort === 'string' ? routeSort.trim() || undefined : undefined;
			const parsedSort = capabilitiesReady
				? parseFlexSortDsl(routeValue, getSupportedSortFields())
				: parseFlexSortDsl(routeValue);
			if (parsedSort) {
				state.sortedState = parsedSort;
			} else if (capabilitiesReady && routeSort) {
				state.sortedState = cloneDeep(defaultState.sortedState);
				set(sortQuery, undefined);
			}
		},
		changeAllMediaOverviewType(mediaType: PlexMediaType) {
			const previousType = settingsStore.displaySettings.allOverviewViewMode;
			settingsStore.displaySettings.allOverviewViewMode = mediaType;
			if (mediaType === PlexMediaType.PhotoAlbum) {
				actions.clearLibraryMediaData(0);
				actions.clearMetaDataFilter();
				state.filterQuery = '';
				set(searchQuery, undefined);
				normalizeUnsupportedSort();
				set(sortQuery, undefined);
				return;
			}
			// Music and video genre IDs come from different catalogs.
			if ((previousType === PlexMediaType.MusicArtist) !== (mediaType === PlexMediaType.MusicArtist)) {
				set(genreIdQuery, undefined);
			}
			useSubscription(actions.initializeLibrary(0).subscribe());
		},
		setSelection(selection: ISelection) {
			rememberSelection(selection);
			telemetry.mediaSelectionChanged(selection, state.libraryId, get(getters.getMediaType));
		},
		setSelectionRange(min: number, max: number): Observable<boolean> {
			if (!Number.isSafeInteger(min) || !Number.isSafeInteger(max) || min < 1 || max < min || max > state.totalCount) return of(false);
			const generation = requestGeneration;
			const queryHash = state.queryHash;
			const first = actions.getPageForIndex(min - 1);
			const last = actions.getPageForIndex(max - 1);
			return range(first, last - first + 1).pipe(
				concatMap((page) => mediaPages.has(page) ? of(true) : requestMediaPageForGeneration(page, state.pageSize, false, generation).pipe(map(Boolean), defaultIfEmpty(false))),
				every((loaded) => loaded && isRequestGenerationActive(generation) && state.queryHash === queryHash),
				map((loaded) => {
					if (!loaded) return false;
					const rows = getters.getMediaItemsForRange(min - 1, max);
					if (rows.length !== max - min + 1 || rows.some((row, i) => row.sortIndex !== min + i)) return false;
					const keys = rows.map((row) => row.id);
					if (new Set(keys).size !== keys.length) return false;
					rememberSelection({ indexKey: state.selection.indexKey, keys, allSelected: false });
					telemetry.mediaRangeSelected({ min, max, count: keys.length }, state.libraryId, get(getters.getMediaType));
					return true;
				}),
				catchError(() => of(false)),
			);
		},
		setRootSelected(value: boolean) {
			const keys = value ? get(getters.getMediaItems).map((x) => x.id) : [];
			rememberSelection({
				indexKey: state.selection?.indexKey ?? 0,
				keys,
				allSelected: value,
			});
			telemetry.mediaRootSelectionChanged(state.selection, state.libraryId, get(getters.getMediaType));
		},
		getSelectedSource(id: number) {
			return selectedSources.get(id);
		},
		clearSort() {
			state.sortedState = createDefaultMediaOverviewSort();
			set(sortQuery, undefined);
			telemetry.mediaSortReset(state.libraryId, get(getters.getMediaType));
			return actions.refreshMediaData();
		},
		setCurrentScrollIndex(scrollIndex: number) {
			state.currentScrollIndex = scrollIndex;
			set(scrollIndexQuery, scrollIndex);
		},
		setPendingMediaHighlight(mediaId: number, libraryId: number) {
			state.pendingMediaHighlightId = mediaId;
			state.pendingMediaHighlightLibraryId = libraryId;
		},
		clearPendingMediaHighlight() {
			state.pendingMediaHighlightId = null;
			state.pendingMediaHighlightLibraryId = null;
		},
		consumePendingMediaHighlight(mediaId: number) {
			if (state.pendingMediaHighlightId === mediaId) {
				actions.clearPendingMediaHighlight();
			}
		},
		setFilterQuery(query: string): Observable<PlexMediaStatisticsDTO | null> {
			state.filterQuery = query;
			set(searchQuery, query);
			telemetry.mediaSearchChanged(query, state.libraryId, get(getters.getMediaType));
			return actions.refreshMediaData();
		},
		clearFilter(): Observable<PlexMediaStatisticsDTO | null> {
			return actions.setFilterQuery('');
		},
		toggleSortMedia(field: SortType) {
			if (hasSortCapabilities() && !getSupportedSortFields().includes(field)) {
				return;
			}

			state.sortedState = toggleMediaOverviewSort(state.sortedState, field);

			// If default sort then undefined
			const sort = get(getters.getSortDSL);
			set(sortQuery, sort !== serializeFlexSortDsl(createDefaultMediaOverviewSort()) ? sort : undefined);
			telemetry.mediaSortChanged(state.sortedState, state.libraryId, get(getters.getMediaType));
			useSubscription(actions.refreshMediaData().subscribe());
		},
		$reset() {
			invalidateRequestGeneration();
			invalidateLibraryInitialization();
			invalidateMetadataGeneration();
			mediaPages.clear();
			selectedSources.clear();
			pendingPages.clear();
			Object.assign(state, cloneDeep(defaultState));
			state.loading = true;
		},
	};

	function rememberSelection(selection: ISelection): void {
		const missing = new Set(selection.keys);
		for (const id of selectedSources.keys()) {
			if (!missing.delete(id)) selectedSources.delete(id);
		}
		if (missing.size > 0) {
			for (const row of get(getters.getMediaItems)) {
				if (!missing.delete(row.id)) continue;
				const { plexServerId, plexLibraryId, type } = row;
				selectedSources.set(row.id, { plexServerId, plexLibraryId, type });
				if (missing.size === 0) break;
			}
		}
		state.selection = selection;
	}

	function metadataScope() {
		const mediaType = get(getters.getMediaType);
		if (state.libraryId !== 0) return { mediaType };
		return {
			mediaType,
			filterOwnedMedia: settingsStore.generalSettings.hideMediaFromOwnedServers,
			filterOfflineMedia: settingsStore.generalSettings.hideMediaFromOfflineServers,
		};
	}

	function loadOverview(generation: number) {
		const metadata = actions.refreshMetaData().pipe(shareReplay({ bufferSize: 1, refCount: true }));
		const filters = actions.refreshFilterMetadata();
		// Title is supported by every family. Restored custom sorts must be validated before the first request.
		const media = state.sortedState.field === SortType.Title
			? refreshMediaDataForGeneration(generation)
			: metadata.pipe(
					switchMap((result) => {
						if (!isRequestGenerationActive(generation)) return of(null);
						if (!hasSuccessfulSortMetadata(result)) {
							state.loading = false;
							state.mediaLoadError = true;
							return of(null);
						}
						return refreshMediaDataForGeneration(generation);
					}),
				);
		return forkJoin([media.pipe(defaultIfEmpty(null)), metadata, filters, state.metadata.roleId ? actions.loadRoles() : of(null)]);
	}

	function clearOverviewResults(): void {
		mediaPages.clear();
		state.mediaPagesVersion++;
		state.totalCount = 0;
		state.itemsLength = 0;
		state.queryHash = '';
		state.scrollDict = cloneDeep(defaultState.scrollDict);
		state.allMovieCount = 0;
		state.allTvShowCount = 0;
		state.allSeasonCount = 0;
		state.allEpisodeCount = 0;
		state.allFileSize = 0;
		state.metadataList = cloneDeep(defaultState.metadataList);
		state.availableCountryIds = [];
		state.availableGenreIds = [];
		state.availableQualityIds = [];
		state.availableAudioLanguages = [];
		state.availableSubtitleLanguages = [];
		state.availableLyricsLanguages = [];
		state.languageEquivalents = {};
	}

	function isRequestGenerationActive(generation: number): boolean {
		return generation === requestGeneration;
	}

	function isLibraryInitializationActive(initializationId: number): boolean {
		return initializationId === initializationRequestId;
	}

	function isMetadataGenerationActive(generation: number): boolean {
		return generation === metadataRequestGeneration;
	}

	function invalidateRequestGeneration(): number {
		const previousCancelSubject = cancelSubject$;
		requestGeneration++;
		cancelSubject$ = new Subject<void>();
		pendingPages.clear();
		comparisonRefreshKeysInFlight.clear();
		navigationRequestCount = 0;
		state.navLoading = false;
		previousCancelSubject.next();
		previousCancelSubject.complete();
		return requestGeneration;
	}

	function invalidateLibraryInitialization(): number {
		const previousCancelSubject = initializationCancelSubject$;
		initializationRequestId++;
		initializationCancelSubject$ = new Subject<void>();
		previousCancelSubject.next();
		previousCancelSubject.complete();
		return initializationRequestId;
	}

	function invalidateMetadataGeneration(): void {
		const previousCancelSubject = metadataCancelSubject$;
		metadataRequestGeneration++;
		metadataCancelSubject$ = new Subject<void>();
		filterMetadataRequestId++;
		metadataRequestId++;
		state.filterMetadataLoading = false;
		state.filterMetadataError = false;
		state.metadataLoading = false;
		state.metadataError = false;
		state.roles = null;
		state.rolesLoading = false;
		state.rolesError = false;
		previousCancelSubject.next();
		previousCancelSubject.complete();
	}

	function refreshMediaDataForGeneration(generation: number): Observable<PlexMediaStatisticsDTO | null> {
		if (!isRequestGenerationActive(generation)) {
			return of(null);
		}

		state.loading = true;
		state.mediaLoadError = false;
		mediaPages.clear();
		pendingPages.clear();
		state.itemsLength = 0;
		state.totalCount = 0;
		Log.debug('Starting media request', { libraryId: state.libraryId, mediaType: get(getters.getMediaType) });
		return requestMediaPageForGeneration(1, state.pageSize, false, generation).pipe(
			tap({
				next: (data) => {
					if (!isRequestGenerationActive(generation)) {
						return;
					}
					state.loading = false;
					if (!data) {
						state.mediaLoadError = true;
						Log.warn('Media request returned no data');
						return;
					}
					Log.debug('Media request completed successfully');
				},
				error: (err) => {
					if (!isRequestGenerationActive(generation)) {
						return;
					}
					state.loading = false;
					state.mediaLoadError = true;
					Log.error('Media request failed', err);
				},
				complete: () => {
					if (!isRequestGenerationActive(generation)) {
						return;
					}
					// Handle cancellation
					if (state.loading) {
						state.loading = false;
						Log.debug('Media request was cancelled');
					}
				},
			}),
		);
	}

	function requestMediaPageForGeneration(
		page: number,
		size: number,
		forceRefresh: boolean,
		generation: number,
	): Observable<PlexMediaStatisticsDTO | null> {
		if (!isRequestGenerationActive(generation)
			|| (!forceRefresh && mediaPages.has(page))) {
			return of(null);
		}
		const pending = pendingPages.get(page);
		if (pending) return pending;

		const mediaType = get(getters.getMediaType);
		const cancelSubject = cancelSubject$;
		if (state.libraryId > 0 && mediaType === PlexMediaType.None) {
			return libraryStore.refreshLibrary(state.libraryId).pipe(
				takeUntil(cancelSubject),
				switchMap((library) => library
					? requestMediaPageForGeneration(page, size, forceRefresh, generation)
					: of(null)),
			);
		}

		if (!hasSortCapabilities() && (state.sortedState.field !== SortType.Title || (!state.metadataLoading && !state.metadataError))) {
			return loadSortCapabilitiesForPage(page, size, forceRefresh, generation);
		}

		const request: Observable<PlexMediaStatisticsDTO | null> = plexMediaApi.getAllMediaByTypeEndpoint({
			q: state.filterQuery,
			page,
			size,
			sort: getRequestSort(),
			countryId: state.metadata.countryId > 0 ? state.metadata.countryId : undefined,
			genreId: state.metadata.genreId > 0 ? state.metadata.genreId : undefined,
			qualityId: get(getters.getSupportsVideoQuality) && state.metadata.qualityId > 0 ? state.metadata.qualityId : undefined,
			comparisonState: normalizeComparisonState(state.metadata.comparisonState) ?? undefined,
			roleId: state.metadata.roleId > 0 ? state.metadata.roleId : undefined,
			audioLanguage: normalizeStreamLanguage('audioLanguage', state.metadata.audioLanguage) || undefined,
			subtitleLanguage: normalizeStreamLanguage('subtitleLanguage', state.metadata.subtitleLanguage) || undefined,
			lyricsLanguage: normalizeStreamLanguage('lyricsLanguage', state.metadata.lyricsLanguage) || undefined,
			mediaType,
			plexLibraryId: state.libraryId > 0 ? state.libraryId : undefined,
			filterOwnedMedia: settingsStore.generalSettings.hideMediaFromOwnedServers,
			filterOfflineMedia: settingsStore.generalSettings.hideMediaFromOfflineServers,
		}).pipe(
			takeUntil(cancelSubject),
			map(({ isSuccess, value }): PlexMediaStatisticsDTO | null => {
				if (isSuccess && value) {
					return value;
				}

				return null;
			}),
			tap((data) => {
				if (isRequestGenerationActive(generation)) {
					actions.addMediaPage(data);
				}
			}),
			finalize(() => {
				if (pendingPages.get(page) === request) {
					pendingPages.delete(page);
				}
			}),
			shareReplay({ bufferSize: 1, refCount: true }),
		);
		pendingPages.set(page, request);
		return request;
	}

	function hasSuccessfulSortMetadata(result: { isSuccess: boolean; value?: PlexMediaMetadataDTO | null }): boolean {
		return result.isSuccess
			&& (result.value?.supportedSorts.length ?? 0) > 0
			&& hasSortCapabilities();
	}

	function loadSortCapabilitiesForPage(
		page: number,
		size: number,
		forceRefresh: boolean,
		generation: number,
	): Observable<PlexMediaStatisticsDTO | null> {
		return actions.refreshMetaData().pipe(
			takeUntil(cancelSubject$),
			switchMap((result) => {
				if (!hasSuccessfulSortMetadata(result) || !isRequestGenerationActive(generation)) {
					return of(null);
				}
				return requestMediaPageForGeneration(page, size, forceRefresh, generation);
			}),
		);
	}

	function normalizeComparisonState(value?: PlexMediaComparisonState | null): PlexMediaComparisonState | null {
		if (!get(getters.getSupportsComparison) || !value || !Object.values(PlexMediaComparisonState).includes(value))
			return null;
		if (get(getters.getMediaType) === PlexMediaType.MusicArtist && ![
			PlexMediaComparisonState.NotCompared,
			PlexMediaComparisonState.Owned,
			PlexMediaComparisonState.Pending,
			PlexMediaComparisonState.Missing,
			PlexMediaComparisonState.Partial,
		].includes(value))
			return null;
		return value;
	}

	type LanguageField = 'audioLanguage' | 'subtitleLanguage' | 'lyricsLanguage';

	function setStreamLanguageFilter(
		field: LanguageField,
		query: Ref<string>,
		value?: string | null,
	): Observable<PlexMediaStatisticsDTO | null> {
		return of(normalizeStreamLanguage(field, value)).pipe(
			tap((next) => {
				state.metadata[field] = next;
				set(query, next || undefined);
			}),
			switchMap(() => actions.refreshMediaData()),
		);
	}

	function parseStreamLanguage(value: string | null | undefined, allowUndetermined: boolean): string {
		const normalized = value?.trim().toLowerCase() ?? '';
		return normalized === 'und' && !allowUndetermined ? '' : normalized;
	}

	function normalizeStreamLanguage(field: LanguageField, value?: string | null): string {
		const supported = field === 'audioLanguage'
			? get(getters.getSupportsAudioLanguage)
			: field === 'lyricsLanguage' ? get(getters.getSupportsLyricsFilters) : get(getters.getSupportsSubtitleLanguage);
		return supported ? parseStreamLanguage(value, field === 'lyricsLanguage') : '';
	}

	function restoreStreamLanguage(query: Ref<string>, supported: boolean, allowUndetermined = false): string {
		const next = supported ? parseStreamLanguage(String(get(query)), allowUndetermined) : '';
		if (!next) {
			set(query, undefined);
		}
		return next;
	}

	function hasSortCapabilities(): boolean {
		return state.metadataList.supportedSorts.length > 0;
	}

	function getSupportedSortFields(): readonly SortType[] {
		return state.metadataList.supportedSorts;
	}

	function normalizeUnsupportedSort(): void {
		if (!hasSortCapabilities() || getSupportedSortFields().includes(state.sortedState.field)) {
			return;
		}

		state.sortedState = cloneDeep(defaultState.sortedState);
		set(sortQuery, undefined);
	}

	function normalizeMetadataState(): void {
		if (!hasSortCapabilities()) {
			return;
		}

		if (!get(getters.getSupportsVideoQuality)) {
			state.metadata.qualityId = 0;
			set(qualityIdQuery, undefined);
		}

		state.metadata.comparisonState = normalizeComparisonState(state.metadata.comparisonState);
		set(comparisonStateQuery, state.metadata.comparisonState ?? undefined);
		state.metadata.audioLanguage = normalizeStreamLanguage('audioLanguage', state.metadata.audioLanguage);
		state.metadata.subtitleLanguage = normalizeStreamLanguage('subtitleLanguage', state.metadata.subtitleLanguage);
		state.metadata.lyricsLanguage = normalizeStreamLanguage('lyricsLanguage', state.metadata.lyricsLanguage);
		set(lyricsLanguageQuery, state.metadata.lyricsLanguage || undefined);
		set(audioLanguageQuery, state.metadata.audioLanguage || undefined);
		set(subtitleLanguageQuery, state.metadata.subtitleLanguage || undefined);
		normalizeUnsupportedSort();
	}

	function languageName(code: string): string {
		if (code === 'und') return $i18n.t('components.media-filter-menu.undetermined');
		try {
			return get(languageNames).of(code) ?? code;
		} catch (error) {
			if (error instanceof RangeError) return code;
			throw error;
		}
	}

	function getRequestSort(): string {
		normalizeUnsupportedSort();
		return serializeFlexSortDsl(state.sortedState);
	}
	const getters = {
		hasSelectedMedia: computed((): boolean => {
			return state.selection.keys.length > 0;
		}),

		hasNoSearchResults: computed((): boolean => {
			return state.filterQuery != '' && get(getters.getMediaItems).length === 0;
		}),
		hasActiveFilter: computed((): boolean => {
			return state.metadata.countryId > 0
				|| state.metadata.roleId > 0
				|| state.metadata.genreId > 0
				|| state.metadata.qualityId > 0
				|| state.metadata.comparisonState !== null
				|| !!state.metadata.audioLanguage
				|| !!state.metadata.subtitleLanguage
				|| !!state.metadata.lyricsLanguage;
		}),
		hasNoFilterResults: computed((): boolean => {
			return get(getters.hasActiveFilter) && state.metadataList.mediaCount > 0 && get(getters.getMediaItems).length === 0;
		}),
		allMediaMode: computed(() => state.libraryId === 0),
		library: computed(() => libraryStore.getLibrary(state.libraryId)),
		getCurrentRequestKey: (): string => JSON.stringify({
			libraryId: state.libraryId,
			mediaType: get(getters.getMediaType),
			pageSize: state.pageSize,
			sort: get(getters.getSortDSL),
			query: state.filterQuery,
			countryId: state.metadata.countryId,
			genreId: state.metadata.genreId,
			qualityId: state.metadata.qualityId,
			comparisonState: state.metadata.comparisonState,
			roleId: state.metadata.roleId,
			audioLanguage: state.metadata.audioLanguage,
			subtitleLanguage: state.metadata.subtitleLanguage,
			lyricsLanguage: state.metadata.lyricsLanguage,
			filterOwnedMedia: settingsStore.generalSettings.hideMediaFromOwnedServers,
			filterOfflineMedia: settingsStore.generalSettings.hideMediaFromOfflineServers,
		}),
		getMediaItems: computed((): Readonly<PlexMediaSlimDTO[]> => {
			void state.mediaPagesVersion; // Trigger reactive change
			return Array.from(mediaPages.values()).flat();
		}),
		getScrollCommand(): Observable<{ index: number; highlight: boolean }> {
			return state.scrollCommand.asObservable();
		},
		getMediaItemsForRange: (start: number, end: number): Readonly<PlexMediaSlimDTO[]> => {
			void state.mediaPagesVersion; // Trigger reactive change
			const normalizedStart = Math.max(0, Math.floor(start));
			const normalizedEnd = Math.max(normalizedStart, Math.floor(end));
			const result: PlexMediaSlimDTO[] = [];

			for (let index = normalizedStart; index < normalizedEnd; index++) {
				const page = actions.getPageForIndex(index);
				const pageItems = mediaPages.get(page);

				if (!pageItems) {
					continue;
				}

				const indexInPage = index - ((page - 1) * state.pageSize);
				const mediaItem = pageItems[indexInPage];
				if (mediaItem) {
					result.push(mediaItem);
				}
			}

			return result;
		},
		getMediaViewMode: computed((): ViewMode => {
			switch (get(getters.getMediaType)) {
				case PlexMediaType.Movie:
					return settingsStore.displaySettings.movieViewMode;
				case PlexMediaType.TvShow:
					return settingsStore.displaySettings.tvShowViewMode;
				case PlexMediaType.MusicArtist:
					return settingsStore.displaySettings.musicArtistViewMode;
				case PlexMediaType.PhotoAlbum:
					return settingsStore.displaySettings.photoAlbumViewMode;
				case PlexMediaType.OtherVideos:
					return settingsStore.displaySettings.otherVideosViewMode;
				default:
					return ViewMode.Poster;
			}
		}),
		showSelectionButton: computed((): boolean => {
			return get(getters.getMediaViewMode) === ViewMode.Table && !state.isDetailView;
		}),
		showDownloadButton: computed((): boolean => {
			return state.downloadButtonVisible || (get(getters.hasSelectedMedia) && get(getters.getMediaViewMode) === ViewMode.Table);
		}),
		isRootSelected: computed((): boolean | null => {
			if (state.selection?.keys.length === state.itemsLength) {
				return true;
			}

			if (state.selection?.keys.length === 0) {
				return false;
			}

			return null;
		}),
		getActiveSort: computed((): IMediaOverviewSort => {
			return state.sortedState;
		}),
		getMediaType: computed((): PlexMediaType => state.libraryId === 0 ? settingsStore.displaySettings.allOverviewViewMode : libraryStore.getLibrary(state.libraryId)?.type ?? PlexMediaType.None),
		getSupportsVideoQuality: computed((): boolean => hasSortCapabilities()
			? getSupportedSortFields().includes(SortType.VideoQuality)
			: VIDEO_MEDIA_TYPES.includes(get(getters.getMediaType))),
		getSupportsSubtitleLanguage: computed((): boolean => VIDEO_MEDIA_TYPES.includes(get(getters.getMediaType))),
		getSupportsAudioLanguage: computed((): boolean => VIDEO_MEDIA_TYPES.includes(get(getters.getMediaType)) || get(getters.getMediaType) === PlexMediaType.MusicArtist),
		getSupportsLyricsFilters: computed((): boolean => get(getters.getMediaType) === PlexMediaType.MusicArtist),
		getLanguageOptions: (codes: string[]) => sortBy(codes.map((code) => ({ code, label: languageName(code) })), 'label'),
		getSupportsComparison: computed((): boolean => hasSortCapabilities()
			? getSupportedSortFields().includes(SortType.ComparisonState)
			: [PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.MusicArtist].includes(get(getters.getMediaType))),
		getIsSorted: computed((): boolean => {
			if (state.sortedState.sort === SortDirection.NoSort) {
				return false;
			}
			return !(state.sortedState.field === SortType.Title && state.sortedState.sort === SortDirection.Asc);
		}),
		getSortOptions: (
			supportedFields?: readonly SortType[],
			activeSort: IMediaOverviewSort = state.sortedState,
		): ISortOption[] => {
			const { t } = $i18n;
			const labels: Record<SortType, string> = {
				[SortType.Title]: t('general.sort.title'),
				[SortType.Year]: t('general.sort.year'),
				[SortType.AddedAt]: t('general.sort.added-at'),
				[SortType.UpdatedAt]: t('general.sort.updated-at'),
				[SortType.Duration]: t('general.sort.duration'),
				[SortType.MediaSize]: t('general.sort.size'),
				[SortType.VideoQuality]: t('general.sort.quality'),
				[SortType.AudioQuality]: t('general.sort.audio-quality'),
				[SortType.ComparisonState]: t('components.media-list.columns.comparison-state'),
			};
			const sortFields = supportedFields ?? state.metadataList.supportedSorts;
			return sortFields.flatMap((field) => {
				const label = labels[field];
				if (!label) return [];
				return [{
					field,
					label,
					direction: field === activeSort.field ? activeSort.sort : SortDirection.NoSort,
				}];
			});
		},
		getGenres: computed(() => sortBy(
			state.metadataList.genres.filter((x) => state.availableGenreIds.includes(x.id)),
			(x) => x.name,
		)),
		getRoles: computed(() => sortBy(state.roles ?? [], 'name')),
		getCountries: computed(() => sortBy(
			state.metadataList.countries.filter((x) => state.availableCountryIds.includes(x.id)),
			(x) => x.name,
		)),
		getQualities: computed(() => state.metadataList.qualities.filter((x) => {
			return state.availableQualityIds.includes(x.id);
		})),
		getComparisonStateOptions: computed(() => {
			const states = [
				PlexMediaComparisonState.NotCompared,
				PlexMediaComparisonState.Owned,
				PlexMediaComparisonState.Missing,
				PlexMediaComparisonState.HigherQuality,
				PlexMediaComparisonState.Pending,
				PlexMediaComparisonState.Partial,
				PlexMediaComparisonState.PartialAndHigherQuality,
			];

			return states.filter((comparisonState) => normalizeComparisonState(comparisonState) !== null).map((state) => ({
				value: state,
				label: translateMediaComparisonState(state),
			}));
		}),
		getFilterChips: computed(() => {
			const result: {
				text: string;
				key: keyof IMetaDataMediaFilter;
				color?: string;
				id: string;
				unset: Observable<PlexMediaStatisticsDTO | null>;
			}[] = [];

			if (state.metadata.countryId > 0) {
				result.push({
					text: state.metadataList.countries.find((x) => x.id === state.metadata.countryId)?.name ?? '',
					key: 'countryId',
					id: 'media-filter-chip-countryId',
					unset: actions.setCountryFilter(),
				});
			}

			if (state.metadata.roleId > 0) {
				result.push({
					text: state.roles?.find((x) => x.id === state.metadata.roleId)?.name ?? $i18n.t('components.media-filter-menu.meta-data.roles'),
					key: 'roleId',
					id: 'media-filter-chip-roleId',
					unset: actions.setRoleFilter(),
				});
			}

			if (state.metadata.genreId > 0) {
				result.push({
					text: state.metadataList.genres.find((x) => x.id === state.metadata.genreId)?.name ?? '',
					key: 'genreId',
					id: 'media-filter-chip-genreId',
					unset: actions.setGenreFilter(),
				});
			}

			if (state.metadata.qualityId > 0) {
				const quality = state.metadataList.qualities.find((x) => x.id === state.metadata.qualityId)?.quality;
				result.push({
					text: translateVideoQuality(quality),
					key: 'qualityId',
					color: getVideoQualityColor(quality),
					id: 'media-filter-chip-qualityId',
					unset: actions.setQualityFilter(),
				});
			}

			if (state.metadata.comparisonState) {
				result.push({
					text: get(getters.getComparisonStateOptions).find((x) => x.value === state.metadata.comparisonState)?.label ?? '',
					key: 'comparisonState',
					id: 'media-filter-chip-comparisonState',
					unset: actions.setComparisonStateFilter(),
				});
			}
			if (state.metadata.audioLanguage) {
				result.push({
					text: `${$i18n.t('components.media-filter-menu.meta-data.audio-language')}: ${languageName(state.metadata.audioLanguage)}`,
					key: 'audioLanguage',
					id: 'media-filter-chip-audioLanguage',
					unset: actions.setAudioLanguageFilter(),
				});
			}
			if (state.metadata.subtitleLanguage) {
				result.push({
					text: `${$i18n.t('components.media-filter-menu.meta-data.subtitle-language')}: ${languageName(state.metadata.subtitleLanguage)}`,
					key: 'subtitleLanguage',
					id: 'media-filter-chip-subtitleLanguage',
					unset: actions.setSubtitleLanguageFilter(),
				});
			}
			if (state.metadata.lyricsLanguage) {
				result.push({
					text: `${$i18n.t('components.media-filter-menu.meta-data.lyrics-language')}: ${languageName(state.metadata.lyricsLanguage)}`,
					key: 'lyricsLanguage',
					id: 'media-filter-chip-lyricsLanguage',
					unset: actions.setLyricsLanguageFilter(),
				});
			}

			return result;
		}),
		getSortDSL: computed((): string => {
			return serializeFlexSortDsl(state.sortedState);
		}),
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useMediaOverviewStore, import.meta.hot));
}
