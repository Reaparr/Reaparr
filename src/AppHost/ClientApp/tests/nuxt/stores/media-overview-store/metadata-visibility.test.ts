import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { Subject } from 'rxjs';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import {
	generatePlexLibrary,
	generatePlexMedia,
	generatePlexMediaStatisticsDTO,
	generateResultDTO,
	generateSupportedSorts,
	Seed,
} from '@mock';
import { plexLibraryApi, plexMediaApi } from '@api';
import { useLibraryStore, useMediaOverviewStore, useSettingsStore } from '@store';
import {
	PlexMediaType,
	VideoQuality,
	type PlexMediaFilterMetadataDTO,
	type PlexMediaMetadataDTO,
	type PlexMediaStatisticsDTO,
} from '@dto';
import type { ResultDTO } from '@interfaces';

function metadataFor(scopeId: number, mediaType: PlexMediaType): PlexMediaMetadataDTO {
	return {
		countries: [{ id: scopeId, name: `Country ${scopeId}` }],
		countryCount: 1,
		genreCount: 1,
		genres: [{ id: scopeId, name: `Genre ${scopeId}` }],
		mediaCount: scopeId,
		qualities: [{
			count: 1,
			id: scopeId,
			name: `Quality ${scopeId}`,
			quality: VideoQuality.FullHD,
		}],
		qualityCount: 1,
		roleCount: 1,
		roles: [{ id: scopeId, name: `Role ${scopeId}` }],
		supportedSorts: generateSupportedSorts(mediaType),
	};
}

function filterMetadataFor(scopeId: number): PlexMediaFilterMetadataDTO {
	return {
		countries: [scopeId],
		genres: [scopeId],
		qualities: [scopeId],
		roles: [scopeId],
		audioLanguages: [],
		subtitleLanguages: [],
		lyricsLanguages: [],
		languageEquivalents: {},
	};
}

function mediaFor(scopeId: number): PlexMediaStatisticsDTO {
	const item = generatePlexMedia({
		config: { seed: 2400 + scopeId },
		partialData: {
			id: scopeId,
			plexLibraryId: 0,
			plexServerId: 1,
			title: `Media ${scopeId}`,
			type: PlexMediaType.Movie,
		},
	});
	const result = generatePlexMediaStatisticsDTO([item]);
	result.mediaCount = scopeId;
	result.totalCount = scopeId;
	result.queryHash = `scope-${scopeId}`;
	return result;
}

function setupControlledRequests() {
	const mediaMetadataRequests: Array<Subject<ResultDTO<PlexMediaMetadataDTO>>> = [];
	const filterMetadataRequests: Array<Subject<ResultDTO<PlexMediaFilterMetadataDTO>>> = [];
	const mediaRequests: Array<Subject<ResultDTO<PlexMediaStatisticsDTO>>> = [];
	vi.spyOn(plexLibraryApi, 'getLibraryMediaMetadata').mockImplementation(() => {
		const request = new Subject<ResultDTO<PlexMediaMetadataDTO>>();
		mediaMetadataRequests.push(request);
		return request.asObservable();
	});
	vi.spyOn(plexLibraryApi, 'getMetadataFilter').mockImplementation(() => {
		const request = new Subject<ResultDTO<PlexMediaFilterMetadataDTO>>();
		filterMetadataRequests.push(request);
		return request.asObservable();
	});
	vi.spyOn(plexMediaApi, 'getAllMediaByTypeEndpoint').mockImplementation(() => {
		const request = new Subject<ResultDTO<PlexMediaStatisticsDTO>>();
		mediaRequests.push(request);
		return request.asObservable();
	});
	return { mediaMetadataRequests, filterMetadataRequests, mediaRequests };
}

describe('MediaOverviewStore metadata visibility scope', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	afterEach(() => {
		vi.restoreAllMocks();
	});

	test.each([
		{ owned: false, offline: false },
		{ owned: false, offline: true },
		{ owned: true, offline: false },
		{ owned: true, offline: true },
	])('Should send both all-library metadata scope flags for owned=$owned and offline=$offline', async ({ owned, offline }) => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		settingsStore.generalSettings.hideMediaFromOwnedServers = owned;
		settingsStore.generalSettings.hideMediaFromOfflineServers = offline;
		const store = useMediaOverviewStore();
		mock.onGet('/api/PlexLibrary/0/metadata').reply((request) => [200, generateResultDTO(metadataFor(1, request.params.mediaType as PlexMediaType))]);
		mock.onGet('/api/PlexLibrary/0/metadata-filter').reply(200, generateResultDTO(filterMetadataFor(1)));

		// Act
		await subscribeSpyTo(store.refreshMetaData()).onComplete();
		await subscribeSpyTo(store.refreshFilterMetadata()).onComplete();

		// Assert
		const metadataRequest = mock.history.get.find((request) => request.url === '/api/PlexLibrary/0/metadata');
		const filterRequest = mock.history.get.find((request) => request.url === '/api/PlexLibrary/0/metadata-filter');
		expect(metadataRequest?.params).toEqual({
			mediaType: PlexMediaType.Movie,
			excludeRoles: true,
			filterOwnedMedia: owned,
			filterOfflineMedia: offline,
		});
		expect(filterRequest?.params).toEqual({
			mediaType: PlexMediaType.Movie,
			excludeRoles: true,
			filterOwnedMedia: owned,
			filterOfflineMedia: offline,
		});
	});

	test('Should load scoped roles once on demand and discard late results when scope changes', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		const settings = useSettingsStore();
		settings.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		settings.generalSettings.hideMediaFromOwnedServers = true;
		settings.generalSettings.hideMediaFromOfflineServers = false;
		const { mediaMetadataRequests } = setupControlledRequests();

		// Act
		const first = subscribeSpyTo(store.loadRoles());
		await subscribeSpyTo(store.loadRoles()).onComplete();
		expect(plexLibraryApi.getLibraryMediaMetadata).toHaveBeenCalledExactlyOnceWith(0, {
			excludeRoles: false,
			mediaType: PlexMediaType.Movie, filterOwnedMedia: true, filterOfflineMedia: false,
		});
		store.$reset();
		await first.onComplete();
		store.libraryId = 42;
		const second = subscribeSpyTo(store.loadRoles());
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(1, PlexMediaType.Movie)));
		expect(store.rolesLoading).toBe(true);
		expect(store.getRoles).toEqual([]);
		const roles = [{ id: 8, name: 'Zoe' }, { id: 7, name: 'Ada' }];
		mediaMetadataRequests[1]!.next(generateResultDTO({ ...metadataFor(2, PlexMediaType.Movie), roles }));
		mediaMetadataRequests[1]!.complete();
		await second.onComplete();
		await subscribeSpyTo(store.loadRoles()).onComplete();

		// Assert
		expect(store.getRoles.map((role) => role.name)).toEqual(['Ada', 'Zoe']);
		expect(roles.map((role) => role.id)).toEqual([8, 7]);
		expect(mediaMetadataRequests).toHaveLength(2);
	});

	test('Should retry only failed filter metadata without reloading current media when retrying', async () => {
		// Arrange
		const store = useMediaOverviewStore();
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		mock.onGet('/api/PlexMedia').reply(200, generateResultDTO(mediaFor(5)));
		mock.onGet('/api/PlexLibrary/0/metadata').reply(200, generateResultDTO(metadataFor(5, PlexMediaType.Movie)));
		mock.onGet('/api/PlexLibrary/0/metadata-filter').networkErrorOnce();
		mock.onGet('/api/PlexLibrary/0/metadata-filter').reply(200, generateResultDTO(filterMetadataFor(5)));

		// Act
		await subscribeSpyTo(store.initializeLibrary(0)).onComplete();
		expect(store.filterMetadataError).toBe(true);
		expect(store.mediaLoadError).toBe(false);
		expect(store.getMediaItems.map((item) => item.id)).toEqual([5]);
		mock.resetHistory();
		await subscribeSpyTo(store.retryFilterMetadata()).onComplete();

		// Assert
		expect(mock.history.get.map((request) => request.url)).toEqual(['/api/PlexLibrary/0/metadata-filter']);
		expect(store.filterMetadataError).toBe(false);
		expect(store.getGenres).toEqual([{ id: 5, name: 'Genre 5' }]);
		expect(store.getMediaItems.map((item) => item.id)).toEqual([5]);
	});

	test('Should omit roles and aggregate flags from direct-library metadata', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.generalSettings.hideMediaFromOwnedServers = true;
		settingsStore.generalSettings.hideMediaFromOfflineServers = true;
		const library = generatePlexLibrary({
			seed: new Seed(2401),
			plexServerId: 1,
			type: PlexMediaType.Movie,
			partialData: { id: 42, title: 'Movies' },
		});
		useLibraryStore().updateLibrary(library);
		const store = useMediaOverviewStore();
		store.libraryId = library.id;
		mock.onGet(`/api/PlexLibrary/${library.id}/metadata`).reply(200, generateResultDTO(metadataFor(1, library.type)));
		mock.onGet(`/api/PlexLibrary/${library.id}/metadata-filter`).reply(200, generateResultDTO(filterMetadataFor(1)));

		// Act
		await subscribeSpyTo(store.refreshMetaData()).onComplete();
		await subscribeSpyTo(store.refreshFilterMetadata()).onComplete();

		// Assert
		const metadataRequest = mock.history.get.find((request) => request.url === `/api/PlexLibrary/${library.id}/metadata`);
		const filterRequest = mock.history.get.find((request) => request.url === `/api/PlexLibrary/${library.id}/metadata-filter`);
		expect(metadataRequest?.params).toEqual({ mediaType: PlexMediaType.Movie, excludeRoles: true });
		expect(filterRequest?.params).toEqual({ mediaType: PlexMediaType.Movie, excludeRoles: true });
	});

	test('Should update media, metadata counts, quality rows, and filter ids when all-library visibility changes', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		const store = useMediaOverviewStore();
		const { mediaMetadataRequests, filterMetadataRequests, mediaRequests } = setupControlledRequests();
		store.filterQuery = 'keep-this-search';
		store.metadata.genreId = 77;

		// Act
		const first = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(1, PlexMediaType.Movie)));
		mediaRequests[0]!.next(generateResultDTO(mediaFor(1)));
		filterMetadataRequests[0]!.next(generateResultDTO({
			...filterMetadataFor(1), audioLanguages: ['eng', 'fra'], subtitleLanguages: ['eng', 'nld'],
		}));
		mediaRequests[0]!.complete();
		mediaMetadataRequests[0]!.complete();
		filterMetadataRequests[0]!.complete();
		await first.onComplete();
		expect(store.availableAudioLanguages).toEqual(['eng', 'fra']);
		expect(store.availableSubtitleLanguages).toEqual(['eng', 'nld']);

		settingsStore.generalSettings.hideMediaFromOwnedServers = true;
		settingsStore.generalSettings.hideMediaFromOfflineServers = true;
		const second = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		mediaMetadataRequests[1]!.next(generateResultDTO(metadataFor(2, PlexMediaType.Movie)));
		mediaRequests[1]!.next(generateResultDTO(mediaFor(2)));
		filterMetadataRequests[1]!.next(generateResultDTO({
			...filterMetadataFor(2), audioLanguages: ['fra'], subtitleLanguages: ['nld'],
		}));
		mediaRequests[1]!.complete();
		mediaMetadataRequests[1]!.complete();
		filterMetadataRequests[1]!.complete();
		await second.onComplete();

		// Assert
		expect(store.getMediaItems.map((item) => item.id)).toEqual([2]);
		expect(store.metadataList.mediaCount).toBe(2);
		expect(store.metadataList.qualityCount).toBe(1);
		expect(store.metadataList.qualities[0]?.id).toBe(2);
		expect(store.availableQualityIds).toEqual([2]);
		expect(store.availableGenreIds).toEqual([2]);
		expect(store.availableAudioLanguages).toEqual(['fra']);
		expect(store.availableSubtitleLanguages).toEqual(['nld']);
		expect(store.filterQuery).toBe('keep-this-search');
		expect(store.metadata.genreId).toBe(77);
	});

	test('Should display title-sorted media before metadata arrives without duplicate requests', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		const store = useMediaOverviewStore();
		const { mediaMetadataRequests, filterMetadataRequests, mediaRequests } = setupControlledRequests();

		// Act
		const refresh = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		expect(store.metadataList.supportedSorts).toEqual([]);
		expect(mediaMetadataRequests).toHaveLength(1);
		expect(mediaRequests).toHaveLength(1);
		mediaRequests[0]!.next(generateResultDTO(mediaFor(5)));
		expect(store.loading).toBe(false);
		expect(store.getMediaItems.map((item) => item.id)).toEqual([5]);
		expect(store.metadataLoading).toBe(true);
		expect(store.getSupportsComparison).toBe(true);
		expect(store.getSupportsVideoQuality).toBe(true);
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(5, PlexMediaType.Movie)));
		filterMetadataRequests[0]!.next(generateResultDTO(filterMetadataFor(5)));
		mediaRequests[0]!.complete();
		mediaMetadataRequests[0]!.complete();
		filterMetadataRequests[0]!.complete();
		await refresh.onComplete();

		// Assert
		expect(mediaMetadataRequests).toHaveLength(1);
		expect(mediaRequests).toHaveLength(1);
		expect(store.getMediaItems.map((item) => item.id)).toEqual([5]);
		expect(store.loading).toBe(false);
		expect(store.mediaLoadError).toBe(false);
	});

	test('Should keep metadata updates alive when a search refresh supersedes the visibility media request', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		const store = useMediaOverviewStore();
		const { mediaMetadataRequests, filterMetadataRequests, mediaRequests } = setupControlledRequests();

		// Act
		const visibilityRefresh = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(2, PlexMediaType.Movie)));
		const searchRefresh = subscribeSpyTo(store.setFilterQuery('new-query'));
		mediaRequests[1]!.next(generateResultDTO(mediaFor(3)));
		mediaRequests[1]!.complete();
		await searchRefresh.onComplete();
		mediaRequests[0]!.next(generateResultDTO(mediaFor(2)));
		mediaRequests[0]!.complete();
		expect(store.filterMetadataLoading).toBe(true);
		filterMetadataRequests[0]!.next(generateResultDTO(filterMetadataFor(2)));
		mediaMetadataRequests[0]!.complete();
		filterMetadataRequests[0]!.complete();
		await visibilityRefresh.onComplete();

		// Assert
		expect(store.filterQuery).toBe('new-query');
		expect(store.getMediaItems.map((item) => item.id)).toEqual([3]);
		expect(store.metadataList.mediaCount).toBe(2);
		expect(store.metadataList.qualityCount).toBe(1);
		expect(store.metadataList.qualities[0]?.id).toBe(2);
		expect(store.availableQualityIds).toEqual([2]);
	});

	test('Should ignore late metadata, filter, and media responses from an older visibility scope', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		settingsStore.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		const store = useMediaOverviewStore();
		const { mediaMetadataRequests, filterMetadataRequests, mediaRequests } = setupControlledRequests();

		// Act
		const first = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(1, PlexMediaType.Movie)));
		settingsStore.generalSettings.hideMediaFromOwnedServers = true;
		settingsStore.generalSettings.hideMediaFromOfflineServers = true;
		const second = subscribeSpyTo(store.refreshMediaDataWithMetadata());
		mediaMetadataRequests[1]!.next(generateResultDTO(metadataFor(2, PlexMediaType.Movie)));
		mediaRequests[1]!.next(generateResultDTO(mediaFor(2)));
		filterMetadataRequests[1]!.next(generateResultDTO(filterMetadataFor(2)));
		mediaRequests[1]!.complete();
		mediaMetadataRequests[1]!.complete();
		filterMetadataRequests[1]!.complete();
		await second.onComplete();
		mediaRequests[0]!.next(generateResultDTO(mediaFor(1)));
		mediaMetadataRequests[0]!.next(generateResultDTO(metadataFor(1, PlexMediaType.Movie)));
		filterMetadataRequests[0]!.next(generateResultDTO(filterMetadataFor(1)));
		mediaRequests[0]!.complete();
		mediaMetadataRequests[0]!.complete();
		filterMetadataRequests[0]!.complete();
		await first.onComplete();

		// Assert
		expect(store.getMediaItems.map((item) => item.id)).toEqual([2]);
		expect(store.metadataList.mediaCount).toBe(2);
		expect(store.metadataList.qualities[0]?.id).toBe(2);
		expect(store.availableQualityIds).toEqual([2]);
		expect(store.availableGenreIds).toEqual([2]);
	});
});
