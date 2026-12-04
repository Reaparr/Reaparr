import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import {
	generatePlexMediaSlims,
	generatePlexMediaStatisticsDTO,
	generateResultDTO,
	generateSupportedSorts,
} from '@mock';
import { useMediaOverviewStore } from '@store';
import { PlexMediaType } from '@dto';

describe('MediaOverviewStore - Selection', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	async function loadMovies(store: ReturnType<typeof useMediaOverviewStore>, count = 10, totalCount = count) {
		const type = PlexMediaType.Movie;
		const movies = generatePlexMediaStatisticsDTO(generatePlexMediaSlims({
			config: { movieCount: count },
			partialData: { plexServerId: 1, plexLibraryId: 0, type },
		}));
		movies.mediaCount = totalCount;
		movies.totalCount = totalCount;
		mock.onGet(new RegExp(`/api/PlexMedia`)).reply(200, generateResultDTO(movies));
		mock.onGet(new RegExp(`/api/PlexLibrary/0/metadata`)).reply((request) => [200, generateResultDTO({
			episodeCount: 0,
			mediaCount: 0,
			mediaSize: 0,
			movieCount: 0,
			seasonCount: 0,
			tvShowCount: 0,
			mediaList: [],
			roles: [],
			countries: [],
			genres: [],
			qualities: [],
			roleCount: 0,
			countryCount: 0,
			genreCount: 0,
			qualityCount: 0,
			supportedSorts: generateSupportedSorts(request.params.mediaType as PlexMediaType),
		})]);

		await subscribeSpyTo(store.refreshMediaData()).onComplete();
		return movies;
	}

	test('retains the original source for a selected movie when refreshing the page cache', async () => {
		const store = useMediaOverviewStore();
		const first = await loadMovies(store, 2);
		const row = first.mediaList[0]!;
		store.setSelection({ keys: [row.id], allSelected: false, indexKey: 0 });
		store.addMediaPage({ ...first, queryHash: 'replacement', mediaList: [] });
		expect(store.getMediaItems).toEqual([]);
		expect(store.getSelectedSource(row.id)).toEqual({ plexLibraryId: row.plexLibraryId, plexServerId: row.plexServerId, type: row.type });
		store.clearLibraryMediaData(99);
		expect(store.getSelectedSource(row.id)).toBeUndefined();
	});

	test('hasSelectedMedia should be false initially', () => {
		// Arrange
		const store = useMediaOverviewStore();

		// Assert
		expect(store.hasSelectedMedia).toBe(false);
	});

	test('hasSelectedMedia should be true after selecting items', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store);
		const firstId = store.getMediaItems[0]!.id;

		// Act
		store.setSelection({ keys: [firstId], allSelected: false, indexKey: 0 });

		// Assert
		expect(store.hasSelectedMedia).toBe(true);
	});

	test('isRootSelected should be null when only some items are selected (indeterminate)', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10);
		const someIds = store.getMediaItems.slice(0, 3).map((x) => x.id);

		// Act
		store.setSelection({ keys: someIds, allSelected: false, indexKey: 0 });

		// Assert
		expect(store.isRootSelected).toBeNull();
	});

	test('isRootSelected should reflect all loaded items when backend total exceeds the loaded cache', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 100, 250);

		// Act
		store.setRootSelected(true);

		// Assert
		expect(store.totalCount).toBe(250);
		expect(store.itemsLength).toBe(100);
		expect(store.isRootSelected).toBe(true);
		expect(store.selection.keys).toHaveLength(100);
	});

	test('isRootSelected should be true when all items are selected', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10);

		// Act
		store.setRootSelected(true);

		// Assert
		expect(store.isRootSelected).toBe(true);
		expect(store.selection.allSelected).toBe(true);
		expect(store.selection.keys.length).toBe(store.getMediaItems.length);
	});

	test('isRootSelected should be false when no items are selected', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10);

		// Act
		store.setRootSelected(false);

		// Assert
		expect(store.isRootSelected).toBe(false);
		expect(store.selection.keys.length).toBe(0);
	});

	test('setSelectionRange should select only items within the given sortIndex range', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10);

		// Items are sorted by title by default so sortIndex is assigned 1..N
		// Act — select items with sortIndex 2 through 5
		const result = subscribeSpyTo(store.setSelectionRange(2, 5));
		await result.onComplete();

		// Assert
		const selectedIds = store.selection.keys;
		const selectedItems = store.getMediaItems.filter((x) => selectedIds.includes(x.id));
		expect(result.getFirstValue()).toBe(true);
		expect(selectedItems.length).toBe(4); // sortIndex 2, 3, 4, 5
		for (const item of selectedItems) {
			expect(item.sortIndex).toBeGreaterThanOrEqual(2);
			expect(item.sortIndex).toBeLessThanOrEqual(5);
		}
	});

	test('setSelectionRange should preserve selection when range results are incomplete', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10, 100);
		store.setSelection({ indexKey: store.selection.indexKey, keys: [store.getMediaItems[0]!.id], allSelected: false });
		const originalKeys = [...store.selection.keys];

		// Act
		const result = subscribeSpyTo(store.setSelectionRange(1, 100));
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toBe(false);
		expect(store.selection.keys).toEqual(originalKeys);
	});
	test('setSelectionRange should fetch a missing page between cached pages and select the exact range', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const firstPage = await loadMovies(store, 100, 300);
		const lastPage = { ...firstPage, page: 3, mediaList: firstPage.mediaList.map((item) => ({ ...item, id: item.id + 200, sortIndex: item.sortIndex + 200 })) };
		store.addMediaPage(lastPage);
		const missingPage = { ...firstPage, page: 2, mediaList: firstPage.mediaList.map((item) => ({ ...item, id: -item.id, sortIndex: item.sortIndex + 100 })) };
		let requestedPage = 0;
		mock.onGet(new RegExp('/api/PlexMedia')).reply((request) => {
			requestedPage = Number(request.params.page);
			return [200, generateResultDTO(missingPage)];
		});

		// Act
		const result = subscribeSpyTo(store.setSelectionRange(99, 202));
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toBe(true);
		expect(requestedPage).toBe(2);
		expect(store.selection.keys).toEqual([...firstPage.mediaList.slice(98), ...missingPage.mediaList, ...lastPage.mediaList.slice(0, 2)].map((item) => item.id));
	});

	test('setSelectionRange should not commit when its page request is cancelled', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const firstPage = await loadMovies(store, 100, 200);
		const secondPage = { ...firstPage, page: 2, mediaList: firstPage.mediaList.map((item) => ({ ...item, id: -item.id, sortIndex: item.sortIndex + 100 })) };
		const originalKeys = [store.getMediaItems[0]!.id];
		store.setSelection({ indexKey: store.selection.indexKey, keys: originalKeys, allSelected: false });
		const { promise, resolve } = Promise.withResolvers<[number, unknown]>();
		const started = Promise.withResolvers<number>();
		mock.onGet(new RegExp('/api/PlexMedia')).reply((request) => {
			started.resolve(Number(request.params.page));
			return promise;
		});

		// Act
		const result = subscribeSpyTo(store.setSelectionRange(101, 102));
		const requestedPage = await started.promise;
		store.cancelPendingRequests();
		resolve([200, generateResultDTO(secondPage)]);
		await result.onComplete();

		// Assert
		expect(requestedPage).toBe(2);
		expect(result.getFirstValue()).toBe(false);
		expect(store.selection.keys).toEqual(originalKeys);
	});

	test('range selection joins a viewport request without issuing a second fetch', async () => {
		const store = useMediaOverviewStore();
		const first = await loadMovies(store, 100, 102);
		const next = { ...first, page: 2, mediaList: first.mediaList.slice(0, 2).map((row, i) => ({ ...row, id: -row.id, sortIndex: 101 + i })) };
		const response = Promise.withResolvers<[number, unknown]>();
		const started = Promise.withResolvers<boolean>();
		let calls = 0;
		mock.onGet(new RegExp('/api/PlexMedia')).reply(() => {
			calls++;
			started.resolve(true);
			return response.promise;
		});
		const viewport = subscribeSpyTo(store.requestMediaPage(2));
		await started.promise;
		const selection = subscribeSpyTo(store.setSelectionRange(100, 102));
		response.resolve([200, generateResultDTO(next)]);
		await Promise.all([viewport.onComplete(), selection.onComplete()]);
		expect(selection.getFirstValue()).toBe(true);
		expect(store.selection.keys).toEqual([first.mediaList[99]!.id, ...next.mediaList.map((row) => row.id)]);
		expect(calls).toBe(1);
	});

	test('setRootSelected(false) should clear all previously selected items', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 10);
		store.setRootSelected(true);
		expect(store.selection.keys.length).toBeGreaterThan(0);

		// Act
		store.setRootSelected(false);

		// Assert
		expect(store.selection.keys.length).toBe(0);
		expect(store.hasSelectedMedia).toBe(false);
	});

	test('$reset should clear selection state', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		await loadMovies(store, 5);
		store.setRootSelected(true);
		expect(store.hasSelectedMedia).toBe(true);

		// Act
		store.$reset();

		// Assert
		expect(store.hasSelectedMedia).toBe(false);
		expect(store.selection.keys).toEqual([]);
		expect(store.getMediaItems).toEqual([]);
	});
});
