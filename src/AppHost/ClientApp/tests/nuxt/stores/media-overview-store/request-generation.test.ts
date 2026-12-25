import { beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { of, Subject } from 'rxjs';
import { get, set } from '@vueuse/core';
import { useRouteQuery } from '@vueuse/router';
import { baseSetup, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import {
	generateFailedResultDTO,
	generatePlexMediaSlims,
	generatePlexMediaStatisticsDTO,
	generateResultDTO,
	generateSupportedSorts,
} from '@mock';
import { plexLibraryApi, plexMediaApi } from '@api';
import { useLibraryStore, useMediaOverviewStore, useSettingsStore } from '@store';
import {
	type PlexLibraryDTO,
	type PlexMediaFilterMetadataDTO,
	type PlexMediaMetadataDTO,
	type PlexMediaStatisticsDTO,
	PlexMediaType,
	SortDirection,
	SortType,
} from '@dto';
import type { ResultDTO } from '@interfaces';

describe('MediaOverviewStore - Request generation ownership', () => {
	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		getAxiosMock();
		setActivePinia(createPinia());
		vi.restoreAllMocks();
		setSortMetadata(PlexMediaType.Movie);
	});

	function setSortMetadata(mediaType: PlexMediaType) {
		const store = useMediaOverviewStore();
		store.metadataList = createMetadata(0, mediaType);
	}

	function createPage(title: string, queryHash: string, totalCount: number, page = 1): PlexMediaStatisticsDTO {
		const mediaList = generatePlexMediaSlims({
			config: { seed: 263, movieCount: 1 },
			partialData: {
				id: title.charCodeAt(0),
				title,
				plexServerId: 1,
				plexLibraryId: 0,
				type: PlexMediaType.Movie,
			},
		});
		const pageData = generatePlexMediaStatisticsDTO(mediaList);
		pageData.page = page;
		pageData.pageSize = 100;
		pageData.queryHash = queryHash;
		pageData.mediaCount = totalCount;
		pageData.totalCount = totalCount;
		return pageData;
	}

	function createLibrary(id: number): PlexLibraryDTO {
		return {
			id,
			type: PlexMediaType.Movie,
			isEnabled: true,
			syncedAt: '2026-01-01T00:00:00.000Z',
		} as PlexLibraryDTO;
	}

	function createMetadata(mediaCount: number, mediaType: PlexMediaType): PlexMediaMetadataDTO {
		return {
			mediaCount,
			countryCount: 0,
			genreCount: 0,
			qualityCount: 0,
			roleCount: 0,
			countries: [],
			genres: [],
			qualities: [],
			roles: [],
			supportedSorts: generateSupportedSorts(mediaType),
		};
	}

	function createFilterMetadata(ids: number): PlexMediaFilterMetadataDTO {
		return {
			countries: [ids],
			genres: [ids + 1],
			qualities: [ids + 2],
			roles: [ids + 3],
			audioLanguages: [],
			subtitleLanguages: [],
			lyricsLanguages: [],
			languageEquivalents: {},
		};
	}

	test.each([
		{ target: 2, success: true },
		{ target: 1, success: false },
		{ target: 1, success: true },
	])('Should scope disabling library $target (success: $success) to its own rows and pending reads', async ({ target, success }) => {
		// Arrange
		const store = useMediaOverviewStore();
		const libraries = useLibraryStore();
		const active = createLibrary(1);
		const changed = createLibrary(target);
		libraries.updateLibrary(active);
		libraries.updateLibrary(changed);
		store.libraryId = active.id;
		const first = createPage('A', 'current', 101);
		first.mediaList[0]!.plexLibraryId = active.id;
		store.addMediaPage(first);
		store.setRootSelected(true);
		const second = createPage('B', 'current', 101, 2);
		second.mediaList[0]!.plexLibraryId = active.id;
		const pending = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const media = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValueOnce(pending.asObservable()).mockReturnValue(of(generateResultDTO(first)));
		const disabled = { ...changed, isEnabled: false, syncedAt: null };
		vi.spyOn(plexLibraryApi, 'setLibraryEnabledEndpoint').mockReturnValue(of(success ? generateResultDTO(disabled) : generateFailedResultDTO({ statusCode: 409 })));
		vi.spyOn(plexLibraryApi, 'getLibrarySyncStatusEndpoint').mockReturnValue(of(generateResultDTO([])));
		const page = subscribeSpyTo(store.requestRange(100, 100));

		// Act
		const result = subscribeSpyTo(libraries.setLibraryEnabled(target, false));
		await result.onComplete();
		pending.next(generateResultDTO(second));
		pending.complete();
		await page.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(success ? disabled : null);
		expect(libraries.getLibrary(target)?.isEnabled).toBe(!success);
		expect(store.libraryId).toBe(active.id);
		expect(store.navLoading).toBe(false);
		if (target === active.id && success) {
			expect(store.getMediaItems).toEqual([]);
			expect(store.getMediaItemsForRange(0, 101)).toEqual([]);
			expect(store.totalCount).toBe(0);
			expect(store.selection.keys).toEqual([]);
			expect(store.getSelectedSource(first.mediaList[0]!.id)).toBeUndefined();
			expect(store.loading).toBe(false);
			return;
		}
		expect(store.getMediaItems).toEqual([...first.mediaList, ...second.mediaList]);
		expect(store.selection.keys).toEqual([first.mediaList[0]!.id]);
		expect(store.getSelectedSource(first.mediaList[0]!.id)?.plexLibraryId).toBe(active.id);
		await subscribeSpyTo(store.setFilterQuery('next')).onComplete();
		expect(media.mock.calls.at(-1)?.[0]).toMatchObject({ q: 'next', plexLibraryId: active.id, page: 1 });
	});

	test('Should load required metadata after a search supersedes a pending library lookup', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const libraryStore = useLibraryStore();
		const library = createLibrary(4);
		libraryStore.updateLibrary(library);
		const libraryResponse = new Subject<ResultDTO<PlexLibraryDTO>>();
		const searchMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const initializationMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const filterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const searchResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const secondPage = createPage('S', 'query-second', 1);
		let metadataCall = 0;
		const metadataRequest = vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockImplementation(() =>
			metadataCall++ === 0
				? searchMetadataResponse.asObservable()
				: initializationMetadataResponse.asObservable());
		const filterMetadataRequest = vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockReturnValue(filterMetadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getPlexLibraryByIdEndpoint').mockReturnValue(libraryResponse.asObservable());
		const mediaRequest = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValue(searchResponse.asObservable());

		// Act
		const initialization = subscribeSpyTo(store.initializeLibrary(library.id));
		const search = subscribeSpyTo(store.setFilterQuery('second'));
		expect(metadataRequest).toHaveBeenCalledTimes(1);
		expect(filterMetadataRequest).not.toHaveBeenCalled();
		expect(mediaRequest).not.toHaveBeenCalled();
		searchMetadataResponse.next(generateResultDTO(createMetadata(24, PlexMediaType.Movie)));
		searchMetadataResponse.complete();
		expect(mediaRequest).toHaveBeenCalledTimes(1);
		searchResponse.next(generateResultDTO(secondPage));
		searchResponse.complete();
		await search.onComplete();
		libraryResponse.next(generateResultDTO(library));
		libraryResponse.complete();
		expect(metadataRequest).toHaveBeenCalledTimes(2);
		expect(filterMetadataRequest).toHaveBeenCalledTimes(1);
		initializationMetadataResponse.next(generateResultDTO(createMetadata(42, PlexMediaType.Movie)));
		initializationMetadataResponse.complete();
		filterMetadataResponse.next(generateResultDTO(createFilterMetadata(40)));
		filterMetadataResponse.complete();
		await initialization.onComplete();

		// Assert
		expect(mediaRequest).toHaveBeenCalledWith(expect.objectContaining({ q: 'second' }));
		expect(store.filterQuery).toBe('second');
		expect(store.metadataList.mediaCount).toBe(42);
		expect(store.availableCountryIds).toEqual([40]);
		expect(store.availableGenreIds).toEqual([41]);
		expect(store.availableQualityIds).toEqual([42]);
		expect(store.roles).toBeNull();
		expect(store.getMediaItems).toEqual(secondPage.mediaList);
	});

	test('Should retain metadata and successful empty search status when initialization is superseded', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const libraryStore = useLibraryStore();
		const library = createLibrary(7);
		libraryStore.updateLibrary(library);
		const initialMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const filterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const initialMediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const queryMediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const metadataRequest = vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockReturnValue(initialMetadataResponse.asObservable());
		const filterMetadataRequest = vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockReturnValue(filterMetadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getPlexLibraryByIdEndpoint').mockReturnValue(of(generateResultDTO(library)));
		const queryPage = createPage('Q', 'query-new', 0);
		queryPage.mediaList = [];
		const mediaRequest = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockImplementation((query) =>
			query.q === 'new-query' ? queryMediaResponse.asObservable() : initialMediaResponse.asObservable());
		const initialization = subscribeSpyTo(store.initializeLibrary(library.id));

		// Act
		const query = subscribeSpyTo(store.setFilterQuery('new-query'));

		// Assert
		expect(metadataRequest).toHaveBeenCalledTimes(1);
		expect(filterMetadataRequest).toHaveBeenCalledTimes(1);
		expect(mediaRequest.mock.calls.map(([query]) => query.q)).toEqual(['', 'new-query']);
		expect(initialMediaResponse.observers).toHaveLength(0);

		expect(store.loading).toBe(true);
		expect(store.mediaLoadError).toBe(false);
		// Act
		initialMetadataResponse.next(generateResultDTO(createMetadata(42, PlexMediaType.Movie)));
		initialMetadataResponse.complete();
		expect(store.loading).toBe(true);
		expect(store.mediaLoadError).toBe(false);
		expect(mediaRequest).toHaveBeenCalledTimes(2);
		queryMediaResponse.next(generateResultDTO(queryPage));
		queryMediaResponse.complete();
		await query.onComplete();
		filterMetadataResponse.next(generateResultDTO(createFilterMetadata(40)));
		filterMetadataResponse.complete();
		await initialization.onComplete();

		// Assert
		expect(store.filterQuery).toBe('new-query');
		expect(store.metadataList.mediaCount).toBe(42);
		expect(store.availableCountryIds).toEqual([40]);
		expect(store.availableGenreIds).toEqual([41]);
		expect(store.availableQualityIds).toEqual([42]);
		expect(store.roles).toBeNull();
		expect(store.getMediaItems).toEqual(queryPage.mediaList);
		expect(store.loading).toBe(false);
		expect(store.mediaLoadError).toBe(false);
	});
	test('Should cancel obsolete library metadata and media when switching libraries', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const libraryStore = useLibraryStore();
		const firstLibrary = createLibrary(1);
		const secondLibrary = createLibrary(2);
		libraryStore.updateLibrary(firstLibrary);
		libraryStore.updateLibrary(secondLibrary);
		const firstLibraryResponse = new Subject<ResultDTO<PlexLibraryDTO>>();
		const secondLibraryResponse = new Subject<ResultDTO<PlexLibraryDTO>>();
		const firstMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const secondMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const firstFilterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const secondFilterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const firstMediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const secondMediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		vi.spyOn(plexLibraryApi, 'getPlexLibraryByIdEndpoint').mockImplementation((libraryId) =>
			libraryId === firstLibrary.id ? firstLibraryResponse.asObservable() : secondLibraryResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockImplementation((libraryId) =>
			libraryId === firstLibrary.id ? firstMetadataResponse.asObservable() : secondMetadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockImplementation((libraryId) =>
			libraryId === firstLibrary.id ? firstFilterMetadataResponse.asObservable() : secondFilterMetadataResponse.asObservable());
		vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockImplementation((query) =>
			query.plexLibraryId === firstLibrary.id ? firstMediaResponse.asObservable() : secondMediaResponse.asObservable());
		const firstInitialization = subscribeSpyTo(store.initializeLibrary(firstLibrary.id));
		firstLibraryResponse.next(generateResultDTO(firstLibrary));
		const secondInitialization = subscribeSpyTo(store.initializeLibrary(secondLibrary.id));

		// Act
		await firstInitialization.onComplete();
		firstMetadataResponse.next(generateResultDTO(createMetadata(11, PlexMediaType.Movie)));
		firstFilterMetadataResponse.next(generateResultDTO(createFilterMetadata(10)));
		firstMediaResponse.next(generateResultDTO(createPage('O', 'old-library', 1)));
		firstMetadataResponse.complete();
		firstFilterMetadataResponse.complete();
		firstMediaResponse.complete();
		expect(store.libraryId).toBe(secondLibrary.id);
		expect(store.metadataList.mediaCount).toBe(0);
		expect(store.roles).toBeNull();
		expect(store.getMediaItems).toEqual([]);
		secondLibraryResponse.next(generateResultDTO(secondLibrary));
		secondLibraryResponse.complete();
		secondMetadataResponse.next(generateResultDTO(createMetadata(22, PlexMediaType.Movie)));
		secondMetadataResponse.complete();
		secondFilterMetadataResponse.next(generateResultDTO(createFilterMetadata(20)));
		secondFilterMetadataResponse.complete();
		const newPage = createPage('N', 'new-library', 1);
		secondMediaResponse.next(generateResultDTO(newPage));
		secondMediaResponse.complete();
		await secondInitialization.onComplete();

		// Assert
		expect(store.libraryId).toBe(secondLibrary.id);
		expect(store.metadataList.mediaCount).toBe(22);
		expect(store.availableCountryIds).toEqual([20]);
		expect(store.availableGenreIds).toEqual([21]);
		expect(store.getMediaItems).toEqual(newPage.mediaList);
	});

	test('Should cancel the current page and discard queued recovery pages when the user changes search', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await subscribeSpyTo(store.setup()).onComplete();
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		store.filterQuery = 'original';
		store.addMediaPage(createPage('A', 'original-results', 250));
		store.addMediaPage(createPage('B', 'original-results', 250, 2));
		store.setCurrentScrollIndex(200);
		const pending = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const replacement = createPage('New', 'filtered-results', 1);
		const reads = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockImplementation(({ q }) =>
			q === 'original' ? pending.asObservable() : of(generateResultDTO(replacement)));

		// Act
		const recovery = subscribeSpyTo(store.refreshLoadedPages());
		expect(reads.mock.calls.map(([query]) => [query.q, query.page])).toEqual([['original', 2]]);
		expect(pending.observed).toBe(true);
		await subscribeSpyTo(store.setFilterQuery('new')).onComplete();
		expect(pending.observed).toBe(false);
		pending.next(generateResultDTO(createPage('Late', 'original-results', 250, 2)));
		pending.complete();
		await recovery.onComplete();

		// Assert
		expect(reads.mock.calls.map(([query]) => [query.q, query.page])).toEqual([['original', 2], ['new', 1]]);
		expect(store.getMediaItems).toEqual(replacement.mediaList);
		expect(store.queryHash).toBe('filtered-results');
		expect(store.totalCount).toBe(1);
		expect(store.loading).toBe(false);
	});

	test('Should ignore an obsolete refresh response and preserve active loading controls', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const firstPage = createPage('A', 'query-a', 100);
		const secondPage = createPage('B', 'query-b', 50);
		const firstResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const secondResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const request = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockImplementation((query) => {
			return query.q === 'second' ? secondResponse.asObservable() : firstResponse.asObservable();
		});

		// Act
		const first = subscribeSpyTo(store.refreshMediaData());
		const second = subscribeSpyTo(store.setFilterQuery('second'));
		expect(store.loading).toBe(true);
		secondResponse.next(generateResultDTO(secondPage));
		secondResponse.complete();
		await second.onComplete();
		firstResponse.next(generateResultDTO(firstPage));
		firstResponse.complete();
		await first.onComplete();

		// Assert
		expect(request).toHaveBeenCalledTimes(2);
		expect(store.getMediaItems).toEqual(secondPage.mediaList);
		expect(store.queryHash).toBe('query-b');
		expect(store.itemsLength).toBe(1);
		expect(store.totalCount).toBe(50);
		expect(store.loading).toBe(false);
		expect(store.mediaLoadError).toBe(false);
	});

	test('Should deduplicate same-query concurrent pagination and release navigation loading once', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const pageResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const request = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValue(pageResponse.asObservable());

		// Act
		const first = subscribeSpyTo(store.requestRange(100, 150));
		const second = subscribeSpyTo(store.requestRange(100, 150));
		expect(request).toHaveBeenCalledTimes(1);
		expect(store.navLoading).toBe(true);
		const page = createPage('P', 'pagination-query', 250, 2);
		pageResponse.next(generateResultDTO(page));
		pageResponse.complete();
		await first.onComplete();
		await second.onComplete();

		// Assert
		expect(store.getMediaItems).toEqual(page.mediaList);
		expect(store.itemsLength).toBe(1);
		expect(store.totalCount).toBe(250);
		expect(store.navLoading).toBe(false);
	});

	test('Should wait for capabilities before the first media request without losing a restored audio sort', async () => {
		// Arrange
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.MusicArtist;
		const sortQuery = useRouteQuery<string>('sort', '');
		setSortMetadata(PlexMediaType.MusicArtist);
		set(sortQuery, `${SortType.AudioQuality}:desc`);
		const store = useMediaOverviewStore();
		const metadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const filterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const mediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const metadataRequest = vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockReturnValue(metadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockReturnValue(filterMetadataResponse.asObservable());
		const mediaRequest = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValue(mediaResponse.asObservable());

		// Act
		const initialization = subscribeSpyTo(store.initializeLibrary(0));

		// Assert
		expect(metadataRequest).toHaveBeenCalledTimes(1);
		expect(mediaRequest).not.toHaveBeenCalled();
		expect(store.sortedState).toEqual({ field: SortType.AudioQuality, sort: SortDirection.Desc });

		filterMetadataResponse.next(generateResultDTO(createFilterMetadata(1)));
		filterMetadataResponse.complete();
		metadataResponse.next(generateResultDTO(createMetadata(1, PlexMediaType.MusicArtist)));
		metadataResponse.complete();
		expect(mediaRequest).toHaveBeenCalledTimes(1);
		expect(mediaRequest.mock.calls[0]?.[0]?.sort).toBe(`${SortType.AudioQuality}:desc`);

		mediaResponse.next(generateResultDTO(createPage('A', 'music-query', 1)));
		mediaResponse.complete();
		await initialization.onComplete();

		expect(store.sortedState).toEqual({ field: SortType.AudioQuality, sort: SortDirection.Desc });
		expect(get(sortQuery)).toBe(`${SortType.AudioQuality}:desc`);
	});

	test('Should stop initialization when capability metadata fails without replacing a restored audio sort', async () => {
		// Arrange
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.MusicArtist;
		const sortQuery = useRouteQuery<string>('sort', '');
		setSortMetadata(PlexMediaType.MusicArtist);
		set(sortQuery, `${SortType.AudioQuality}:desc`);
		const store = useMediaOverviewStore();
		const metadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const filterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const mediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		const mediaRequest = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValue(mediaResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockReturnValue(metadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockReturnValue(filterMetadataResponse.asObservable());

		// Act
		const initialization = subscribeSpyTo(store.initializeLibrary(0));
		filterMetadataResponse.next(generateResultDTO(createFilterMetadata(1)));
		filterMetadataResponse.complete();
		metadataResponse.next({
			isSuccess: false,
			statusCode: 500,
			errors: [],
			successes: [],
			value: undefined,
		});
		metadataResponse.complete();
		await initialization.onComplete();

		// Assert
		expect(mediaRequest).not.toHaveBeenCalled();
		expect(store.mediaLoadError).toBe(true);
		expect(store.loading).toBe(false);
		expect(store.sortedState).toEqual({ field: SortType.AudioQuality, sort: SortDirection.Desc });
		expect(get(sortQuery)).toBe(`${SortType.AudioQuality}:desc`);
	});

	test('Should reload capabilities before retrying a restored audio sort after metadata failure', async () => {
		// Arrange
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.MusicArtist;
		const sortQuery = useRouteQuery<string>('sort', '');
		setSortMetadata(PlexMediaType.MusicArtist);
		set(sortQuery, `${SortType.AudioQuality}:desc`);
		const store = useMediaOverviewStore();
		const firstMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const secondMetadataResponse = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		const filterMetadataResponse = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		const mediaResponse = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		let metadataCall = 0;
		const metadataRequest = vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockImplementation(() =>
			metadataCall++ === 0 ? firstMetadataResponse.asObservable() : secondMetadataResponse.asObservable());
		vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockReturnValue(filterMetadataResponse.asObservable());
		const mediaRequest = vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockReturnValue(mediaResponse.asObservable());

		// Act
		const initialization = subscribeSpyTo(store.initializeLibrary(0));
		filterMetadataResponse.next(generateResultDTO(createFilterMetadata(1)));
		filterMetadataResponse.complete();
		firstMetadataResponse.next({
			isSuccess: false,
			statusCode: 500,
			errors: [],
			successes: [],
			value: undefined,
		});
		firstMetadataResponse.complete();
		await initialization.onComplete();
		expect(mediaRequest).not.toHaveBeenCalled();

		const retry = subscribeSpyTo(store.retryMediaLoad());
		expect(metadataRequest).toHaveBeenCalledTimes(2);
		expect(mediaRequest).not.toHaveBeenCalled();
		secondMetadataResponse.next(generateResultDTO(createMetadata(1, PlexMediaType.MusicArtist)));
		secondMetadataResponse.complete();
		expect(mediaRequest).toHaveBeenCalledTimes(1);
		expect(mediaRequest.mock.calls[0]?.[0]?.sort).toBe(`${SortType.AudioQuality}:desc`);
		mediaResponse.next(generateResultDTO(createPage('A', 'retry-query', 1)));
		mediaResponse.complete();
		await retry.onComplete();

		// Assert
		expect(store.mediaLoadError).toBe(false);
		expect(store.sortedState).toEqual({ field: SortType.AudioQuality, sort: SortDirection.Desc });
		expect(get(sortQuery)).toBe(`${SortType.AudioQuality}:desc`);
	});
});
