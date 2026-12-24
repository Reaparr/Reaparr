import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent } from 'vue';
import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generateLibrarySyncJobQueue, generatePlexAccount, generatePlexLibrary, generatePlexMediaSlims, generatePlexMediaStatisticsDTO, generateResultDTO, generateSettingsModel, generateSupportedSorts, Seed } from '@mock';
import { LibrarySyncJobStatus, PlexMediaType, ViewMode, type SettingsModelDTO } from '@dto';
import { useAccountStore, useBackgroundJobsStore, useGlobalStore, useLibraryStore, useMediaOverviewStore, useSettingsStore } from '@store';
import type { ResultDTO } from '@interfaces';
import { PlexLibraryPaths } from '@api-urls';
import MediaOverview from '@/components/MediaOverview/MediaOverview.vue';
import messages from '@/lang/en-US.json';

const slotShell = defineComponent({ template: '<div><slot /></div>' });
const mediaTable = defineComponent({ template: '<div data-cy="ready-media-table" />' });
const stubs = {
	MediaOverviewRefresh: true, MediaOverviewBar: true, QBanner: slotShell, QRow: slotShell,
	QCol: slotShell, QAlert: slotShell, BaseButton: true, MediaTable: mediaTable, PosterTable: true,
	AlphabetNavigation: true, MediaSelectionDialog: true, MediaComparisonDetailsDialog: true,
	MediaOptionsDialog: true, QLoadingOverlay: true, DownloadConfirmation: true, RefreshModeDialog: true,
};

function savedVisibilitySettings() {
	const settings = generateSettingsModel({ config: { seed: 45046 } });
	settings.generalSettings.hideMediaFromOwnedServers = true;
	settings.generalSettings.hideMediaFromOfflineServers = true;
	settings.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
	settings.displaySettings.movieViewMode = ViewMode.Table;
	return settings;
}

describe('MediaOverview startup visibility', () => {
	let { mock } = baseVars();
	let wrapper: VueWrapper | undefined;
	let pinia: Pinia;
	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
	});

	function mockVisibleMedia() {
		const movies = generatePlexMediaSlims({
			config: { seed: 45046, movieCount: 1 },
			partialData: { id: 101, title: 'Visible movie', type: PlexMediaType.Movie, plexServerId: 1, plexLibraryId: 1 },
		});
		mock.onGet('/api/PlexMedia').reply(200, generateResultDTO(generatePlexMediaStatisticsDTO(movies)));
		mock.onGet('/api/PlexLibrary/0/metadata').reply((request) => [200, generateResultDTO({
			mediaCount: 1, roleCount: 0, countryCount: 0, genreCount: 1, qualityCount: 0,
			roles: [], countries: [], genres: [{ id: 33, name: 'Visible genre' }], qualities: [],
			supportedSorts: generateSupportedSorts(request.params.mediaType as PlexMediaType),
		})]);
		mock.onGet('/api/PlexLibrary/0/metadata-filter').reply(200, generateResultDTO({
			roles: [], countries: [], genres: [33], qualities: [],
		}));
	}

	test('Should initialize media and metadata only after saved visibility settings and page setup are ready', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		const mediaStore = useMediaOverviewStore();
		const ready = useGlobalStore().pageReadyObservable;
		ready.next(false);
		const library = generatePlexLibrary({ seed: new Seed(201), plexServerId: 1, type: mediaStore.getMediaType, partialData: { id: 2, isEnabled: true } });
		useLibraryStore().updateLibrary(library);
		let finishSettings!: (response: [number, ResultDTO<SettingsModelDTO>]) => void;
		const settingsResponse = new Promise<[number, ResultDTO<SettingsModelDTO>]>((resolve) => {
			finishSettings = resolve;
		});
		mock.onGet('/api/Settings').reply(() => settingsResponse);
		mockVisibleMedia();
		const settingsSetup = subscribeSpyTo(settingsStore.setup());
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 0 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		expect(mock.history.get.map((request) => request.url)).toEqual(['/api/Settings']);

		// Act: loaded settings alone do not bypass the app's remaining setup work.
		useLibraryStore().updateLibrary({ ...library, isEnabled: false });
		await flushPromises();
		expect(mock.history.get.map((request) => request.url)).toEqual(['/api/Settings']);
		finishSettings([200, generateResultDTO(savedVisibilitySettings())]);
		await settingsSetup.onComplete();
		expect(mock.history.get.map((request) => request.url)).toEqual(['/api/Settings']);
		ready.next(true);
		await flushPromises();

		// Assert
		expect(mock.history.get.filter((request) => request.url !== '/api/Settings').map((request) => ({
			url: request.url, mediaType: request.params.mediaType,
			owned: request.params.filterOwnedMedia, offline: request.params.filterOfflineMedia,
		})).sort((left, right) => left.url!.localeCompare(right.url!))).toEqual([
			{ url: '/api/PlexLibrary/0/metadata', mediaType: PlexMediaType.Movie, owned: true, offline: true },
			{ url: '/api/PlexLibrary/0/metadata-filter', mediaType: PlexMediaType.Movie, owned: true, offline: true },
			{ url: '/api/PlexMedia', mediaType: PlexMediaType.Movie, owned: true, offline: true },
		]);
		expect(mediaStore.getMediaItems.map((item) => ({ id: item.id, title: item.title }))).toEqual([{ id: 101, title: 'Visible movie' }]);
		expect(mediaStore.metadataList.genres).toEqual([{ id: 33, name: 'Visible genre' }]);
		expect(mediaStore.availableGenreIds).toEqual([33]);
		expect(wrapper.find('[data-cy="ready-media-table"]').exists()).toBe(true);
	});
	test.each(['during', 'after'])('restarts with matching metadata when settings arrive %s page recovery', async (timing) => {
		const settings = useSettingsStore();
		const store = useMediaOverviewStore();
		const initial = savedVisibilitySettings();
		initial.generalSettings.hideMediaFromOwnedServers = false;
		initial.generalSettings.hideMediaFromOfflineServers = false;
		mock.onGet('/api/Settings').replyOnce(200, generateResultDTO(initial));
		await subscribeSpyTo(settings.setup()).onComplete();
		useGlobalStore().pageReadyObservable.next(true);
		mockVisibleMedia();
		const page = (number: number, queryHash: string) => ({
			...generatePlexMediaStatisticsDTO(generatePlexMediaSlims({
				config: { seed: 45046, movieCount: 1 },
				partialData: { id: number, title: `${queryHash} ${number}`, type: PlexMediaType.Movie, plexServerId: 1, plexLibraryId: 1 },
			})),
			page: number, pageSize: 100, mediaCount: 201, totalCount: 201, queryHash,
		});
		mock.onGet('/api/PlexMedia').reply(({ params }) => [200, generateResultDTO(page(params.page, 'old'))]);
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 0 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		await subscribeSpyTo(store.requestMediaPage(2)).onComplete();
		const snapshot = Promise.withResolvers<[number, unknown]>();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet('/api/Settings').replyOnce(() => snapshot.promise);
		mock.onGet('/api/PlexMedia').reply(({ params }) => {
			if (!params.filterOwnedMedia && timing === 'during') return held.promise;
			return [200, generateResultDTO(page(params.page, params.filterOwnedMedia ? 'new' : 'old'))];
		});
		mock.resetHistory();
		await subscribeSpyTo(useBackgroundJobsStore().reconcileAfterReconnect()).onComplete();
		await flushPromises();
		expect(mock.history.get.filter(({ url }) => url === '/api/PlexMedia').map(({ params }) => params.page))
			.toEqual(timing === 'during' ? [1] : [1, 2]);

		snapshot.resolve([200, generateResultDTO(savedVisibilitySettings())]);
		await flushPromises();
		held.resolve([200, generateResultDTO(page(1, 'stale'))]);
		await flushPromises();

		const updated = mock.history.get.filter(({ params }) => params?.filterOwnedMedia);
		expect(updated.map(({ url }) => url).sort()).toEqual(['/api/PlexLibrary/0/metadata', '/api/PlexLibrary/0/metadata-filter', '/api/PlexMedia']);
		expect(updated.every(({ params }) => params.filterOfflineMedia && params.mediaType === PlexMediaType.Movie)).toBe(true);
		expect(store.getMediaItems.map(({ title }) => title)).toEqual(['new 1']);
		expect(store.queryHash).toBe('new');
	});

	test('keeps the first page of a settings refresh alive across another reconnect', async () => {
		const settings = useSettingsStore();
		const store = useMediaOverviewStore();
		const jobs = useBackgroundJobsStore();
		const initial = savedVisibilitySettings();
		initial.generalSettings.hideMediaFromOwnedServers = false;
		mock.onGet('/api/Settings').replyOnce(200, generateResultDTO(initial));
		await subscribeSpyTo(settings.setup()).onComplete();
		useGlobalStore().pageReadyObservable.next(true);
		mockVisibleMedia();
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 0 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		const page = Promise.withResolvers<[number, unknown]>();
		mock.onGet('/api/Settings').reply(200, generateResultDTO(savedVisibilitySettings()));
		mock.onGet('/api/PlexMedia').reply(() => page.promise);
		mock.resetHistory();
		await subscribeSpyTo(settings.refreshSettings()).onComplete();
		await flushPromises();
		expect(store.loading).toBe(true);
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		await flushPromises();
		const reads = mock.history.get.filter(({ url }) => url === '/api/PlexMedia');
		expect(reads.map(({ params }) => [params.page, params.filterOwnedMedia])).toEqual([[1, true]]);
		expect(reads[0]!.signal?.aborted).toBe(false);
		const movies = generatePlexMediaSlims({
			config: { seed: 45046, movieCount: 1 },
			partialData: { id: 102, title: 'Updated', type: PlexMediaType.Movie, plexServerId: 1, plexLibraryId: 1 },
		});
		page.resolve([200, generateResultDTO(generatePlexMediaStatisticsDTO(movies))]);
		await flushPromises();
		expect(store.loading).toBe(false);
		expect(store.getMediaItems.map(({ title }) => title)).toEqual(['Updated']);
	});

	test('refreshes loaded pages in place on reconnect and stops when the overview closes', async () => {
		const jobs = useBackgroundJobsStore();
		const store = useMediaOverviewStore();
		useSettingsStore().setSettingsState(savedVisibilitySettings());
		useGlobalStore().pageReadyObservable.next(true);
		mockVisibleMedia();
		const page = (number: number, title: string) => ({
			...generatePlexMediaStatisticsDTO(generatePlexMediaSlims({
				config: { seed: 45046, movieCount: 1 },
				partialData: { id: number, title, type: PlexMediaType.Movie, plexServerId: 1, plexLibraryId: 1 },
			})),
			page: number, pageSize: 100, mediaCount: 201, totalCount: 201, queryHash: 'movies',
		});
		mock.onGet('/api/PlexMedia').reply(({ params }) => [200, generateResultDTO(page(params.page, `Old ${params.page}`))]);
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 0 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		await subscribeSpyTo(store.requestMediaPage(3)).onComplete();
		store.setCurrentScrollIndex(201);
		const table = wrapper.get('[data-cy="ready-media-table"]').element;
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet('/api/PlexMedia').reply(({ params }) => params.page === 3
			? held.promise
			: [500, generateFailedResultDTO()]);
		mock.resetHistory();

		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		await flushPromises();
		expect(mock.history.get.filter(({ url }) => url === '/api/PlexMedia').map(({ params }) => params.page)).toEqual([3]);
		expect(store.getMediaItemsForRange(200, 201).map(({ title }) => title)).toEqual(['Old 3']);
		expect(store.currentScrollIndex).toBe(201);
		expect(store.loading).toBe(false);
		expect(store.getMediaItems.map((item) => item.title)).toEqual(['Old 1', 'Old 3']);
		expect(wrapper.get('[data-cy="ready-media-table"]').element).toBe(table);
		held.resolve([200, generateResultDTO(page(3, 'Updated'))]);
		await flushPromises();
		expect(store.getMediaItemsForRange(200, 201).map(({ title }) => title)).toEqual(['Updated']);
		expect(store.getMediaItemsForRange(0, 1).map(({ title }) => title)).toEqual(['Old 1']);
		expect(store.totalCount).toBe(201);
		expect(store.itemsLength).toBe(2);
		expect(store.getMediaItems.map((item) => item.title)).toEqual(['Old 1', 'Updated']);
		expect(store.currentScrollIndex).toBe(201);
		expect(wrapper.get('[data-cy="ready-media-table"]').element).toBe(table);
		expect(mock.history.get.filter((request) => request.url === '/api/PlexMedia').map((request) => request.params.page)).toEqual([3, 1]);
		expect(mock.history.get.some((request) => request.url?.includes('/metadata'))).toBe(false);

		wrapper.unmount();
		wrapper = undefined;
		mock.resetHistory();
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		expect(mock.history.get.some((request) => request.url === '/api/PlexMedia')).toBe(false);
	});

	test.each(['omitted', 'null'])('distinguishes first sync, failure and a synced empty library with an initially %s timestamp', async (timestamp) => {
		const libraries = useLibraryStore();
		const library = generatePlexLibrary({
			seed: new Seed(691), plexServerId: 7, type: PlexMediaType.TvShow, partialData: { id: 11, isEnabled: true, count: 0, syncedAt: null },
		});
		if (timestamp === 'omitted') delete library.syncedAt;
		useAccountStore().accounts = [generatePlexAccount({ id: 1, config: { seed: 691 }, partialData: { plexServerAccess: [7], plexLibraryAccess: [11] } })];
		useGlobalStore().pageReadyObservable.next(true);
		mock.onGet(PlexLibraryPaths.getPlexLibraryByIdEndpoint(11)).reply(200, generateResultDTO(library));
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 11 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		expect(mock.history.get.map(({ url }) => url)).toEqual([PlexLibraryPaths.getPlexLibraryByIdEndpoint(11)]);
		expect(wrapper.text()).toContain('has not yet been synced');
		expect(wrapper.text()).not.toContain('has been synced but contains no media');

		const queued = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 7, status: LibrarySyncJobStatus.Queued });
		libraries.updateSyncQueue(queued);
		await flushPromises();
		expect(wrapper.getComponent({ name: 'MediaOverviewRefresh' }).props('variant')).toBe('panel');
		libraries.updateSyncQueue({ ...queued, status: LibrarySyncJobStatus.Failed });
		await flushPromises();
		expect(wrapper.text()).toContain('Library sync failed.');
		expect(wrapper.text()).not.toContain('has not yet been synced');
		expect(wrapper.text()).not.toContain('has been synced but contains no media');

		libraries.updateLibrary({ ...library, syncedAt: '2026-01-01T00:00:00Z' });
		libraries.updateSyncQueue({ ...queued, status: LibrarySyncJobStatus.Completed });
		await flushPromises();
		expect(wrapper.text()).not.toContain('Library sync failed.');
		expect(wrapper.text()).toContain('has been synced but contains no media');
	});

	test.each([LibrarySyncJobStatus.Cancelled, LibrarySyncJobStatus.Failed])('applies blocked visibility changes when sync ends with %s', async (status) => {
		const settings = useSettingsStore();
		const media = useMediaOverviewStore();
		const libraries = useLibraryStore();
		const library = generatePlexLibrary({ seed: new Seed(691), plexServerId: 7, type: PlexMediaType.Movie, partialData: { id: 11 } });
		libraries.updateLibrary({ ...library, isEnabled: true });
		useAccountStore().accounts = [generatePlexAccount({ id: 1, config: { seed: 691 }, partialData: { plexServerAccess: [7], plexLibraryAccess: [11] } })];
		const queue = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 7, status: LibrarySyncJobStatus.Queued });
		libraries.syncQueues = [queue];
		media.libraryId = 11;
		useGlobalStore().pageReadyObservable.next(false);
		mock.onGet('/api/Settings').replyOnce(200, generateResultDTO(generateSettingsModel({ config: { seed: 691 } })));
		await subscribeSpyTo(settings.setup()).onComplete();
		mockVisibleMedia();
		mock.onGet('/api/PlexLibrary/11/metadata').reply(200, generateResultDTO({ ...media.metadataList, supportedSorts: generateSupportedSorts(PlexMediaType.Movie) }));
		mock.onGet('/api/PlexLibrary/11/metadata-filter').reply(200, generateResultDTO({ roles: [], countries: [], genres: [33], qualities: [] }));
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 11 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		mock.onGet('/api/Settings').reply(200, generateResultDTO(savedVisibilitySettings()));
		mock.resetHistory();
		await subscribeSpyTo(settings.refreshSettings()).onComplete();
		await flushPromises();
		expect(mock.history.get.map(({ url }) => url)).toEqual(['/api/Settings']);

		libraries.syncQueues = [{ ...queue, status }];
		await flushPromises();
		expect(mock.history.get.filter(({ url }) => url === '/api/PlexMedia').map(({ params }) => [params.plexLibraryId, params.filterOwnedMedia, params.filterOfflineMedia]))
			.toEqual([[11, true, true]]);
		expect(media.availableGenreIds).toEqual([33]);
	});

	test.each(['queued', 'processing', 'disabled', 'inaccessible', 'other library'] as const)(
		'Should skip reconnect reads for a %s overview and resume once eligible', async (reason) => {
			// Arrange
			const jobs = useBackgroundJobsStore();
			const media = useMediaOverviewStore();
			const libraries = useLibraryStore();
			const accounts = useAccountStore();
			const library = generatePlexLibrary({ seed: new Seed(691), plexServerId: 7, type: PlexMediaType.Movie, partialData: { id: 11 } });
			const account = generatePlexAccount({ id: 1, config: { seed: 691 }, partialData: { plexServerAccess: [7], plexLibraryAccess: [11] } });
			useGlobalStore().pageReadyObservable.next(false);
			useSettingsStore().setSettingsState(savedVisibilitySettings());
			libraries.updateLibrary({ ...library, isEnabled: reason !== 'disabled' });
			accounts.accounts = reason === 'inaccessible' ? [] : [account];
			if (reason === 'queued' || reason === 'processing') {
				libraries.syncQueues = [generateLibrarySyncJobQueue({
					plexLibraryId: 11, plexServerId: 7, createdAt: '2026-01-01T00:00:00Z',
					status: reason === 'queued' ? LibrarySyncJobStatus.Queued : LibrarySyncJobStatus.Processing,
				})];
			}
			media.libraryId = reason === 'other library' ? 0 : 11;
			media.metadataList.supportedSorts = generateSupportedSorts(PlexMediaType.Movie);
			const page = generatePlexMediaStatisticsDTO(generatePlexMediaSlims({
				config: { seed: 691, movieCount: 1 },
				partialData: { id: 23, title: 'Cached', plexServerId: 7, plexLibraryId: 11, type: PlexMediaType.Movie },
			}));
			media.addMediaPage(page);
			mock.onGet('/api/PlexMedia').reply(200, generateResultDTO({ ...page, mediaList: [{ ...page.mediaList[0]!, title: 'Current' }] }));
			wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 11 }, global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
			} });

			// Act
			await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
			await flushPromises();
			expect(mock.history.get.map(({ url }) => url)).toEqual(['/api/BackgroundJobs']);
			expect(media.getMediaItems.map(({ title }) => title)).toEqual(['Cached']);
			libraries.syncQueues = [];
			libraries.updateLibrary(library);
			accounts.accounts = [account];
			media.libraryId = 11;
			await wrapper.vm.$nextTick();
			await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
			await flushPromises();

			// Assert
			const reads = mock.history.get.filter(({ url }) => url === '/api/PlexMedia');
			expect(reads.map(({ params }) => [params.plexLibraryId, params.page, params.mediaType])).toEqual([[11, 1, PlexMediaType.Movie]]);
			expect(media.getMediaItems.map(({ title }) => title)).toEqual(['Current']);
		},
	);

	test('Should refresh Home once for a disabled movie library and keep selections from other sources', async () => {
		// Arrange
		const libraries = useLibraryStore();
		const store = useMediaOverviewStore();
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		const [movies, shows] = [PlexMediaType.Movie, PlexMediaType.TvShow].map((type, index) => generatePlexLibrary({
			seed: new Seed(201 + index), plexServerId: 1, type, partialData: { id: 2 + index, isEnabled: true },
		}));
		libraries.updateLibrary(movies!);
		libraries.updateLibrary(shows!);
		mockVisibleMedia();
		useGlobalStore().pageReadyObservable.next(true);
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: 0 }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs,
		} });
		await flushPromises();
		const removed = generatePlexMediaSlims({ config: { seed: 201, movieCount: 1 }, partialData: {
			id: 102, plexServerId: 1, plexLibraryId: movies!.id, type: PlexMediaType.Movie,
		} });
		store.addMediaPage(generatePlexMediaStatisticsDTO([...store.getMediaItems, ...removed]));
		store.setRootSelected(true);
		store.filterQuery = 'Visible';
		store.metadata.genreId = 33;
		const disabled = { ...movies!, isEnabled: false, syncedAt: null };
		const write = Promise.withResolvers<[number, unknown]>();
		mock.onPut(PlexLibraryPaths.setLibraryEnabledEndpoint(disabled.id)).reply(() => write.promise);
		mock.resetHistory();

		// Act
		mock.onPut(PlexLibraryPaths.setLibraryEnabledEndpoint(shows!.id)).reply(200, generateResultDTO({ ...shows!, isEnabled: false, syncedAt: null }));
		await subscribeSpyTo(libraries.setLibraryEnabled(shows!.id, false)).onComplete();
		await flushPromises();
		expect(mock.history.get.map((request) => request.url)).toEqual(['/api/PlexLibrary/sync-status']);
		mock.resetHistory();
		expect(store.selection.keys).toEqual([101, 102]);
		const result = subscribeSpyTo(libraries.setLibraryEnabled(disabled.id, false));
		libraries.updateLibrary(disabled);
		await vi.waitFor(() => expect(store.getMediaItems.map((row) => row.id)).toEqual([101]));
		write.resolve([200, generateResultDTO(disabled)]);
		await result.onComplete();
		await flushPromises();

		// Assert
		expect(result.getFirstValue()).toEqual(disabled);
		expect(store.libraryId).toBe(0);
		expect(store.selection.keys).toEqual([101]);
		expect(store.getSelectedSource(101)?.plexLibraryId).toBe(1);
		expect(store.getSelectedSource(102)).toBeUndefined();
		expect(store.allMovieCount).toBe(1);
		expect(store.availableGenreIds).toEqual([33]);
		expect(mock.history.get.map((request) => request.url).sort()).toEqual([
			'/api/PlexLibrary/0/metadata', '/api/PlexLibrary/0/metadata-filter', '/api/PlexLibrary/sync-status', '/api/PlexMedia',
		]);
		const query = mock.history.get.find((request) => request.url === '/api/PlexMedia')!.params;
		expect(query).toMatchObject({ q: 'Visible', genreId: 33, mediaType: PlexMediaType.Movie });
		expect(query.plexLibraryId).toBeUndefined();
	});
	test('renders the inaccessible-library banner between the overview bar and media content', async () => {
		// Arrange
		const library = generatePlexLibrary({ seed: new Seed(45047), plexServerId: 1, type: PlexMediaType.Movie, partialData: { id: 45047 } });
		useLibraryStore().updateLibrary(library);
		useGlobalStore().pageReadyObservable.next(false);
		const accountStore = useAccountStore();
		accountStore.accounts = [];
		const mediaStore = useMediaOverviewStore();
		mediaStore.libraryId = library.id;
		mediaStore.itemsLength = 1;
		mediaStore.loading = false;
		const layout = defineComponent({ template: '<div><header><slot name="header" /></header><main><slot /></main></div>' });
		const wrapperStubs = { ...stubs, MediaOverviewLayout: layout, MediaOverviewBar: { template: '<div data-cy="overview-bar" />' } };

		// Act
		wrapper = await mountSuspended(MediaOverview, { props: { libraryId: library.id }, global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })], stubs: wrapperStubs,
		} });
		await flushPromises();

		// Assert
		const bar = wrapper.get('[data-cy="overview-bar"]');
		const banner = wrapper.get('[data-cy="media-overview-inaccessible-library-banner"]');
		const content = wrapper.get('main');
		expect(banner.element.closest('.media-overview-bar')).toBeNull();
		expect(bar.element.compareDocumentPosition(banner.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
		expect(banner.element.compareDocumentPosition(content.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
	});
});
