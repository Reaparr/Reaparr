import { describe, beforeAll, test, expect, beforeEach } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { subscribeSpyTo, baseSetup, getAxiosMock, baseVars } from '@services-test-base';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { DownloadPaths } from '@api/api-paths';
import { StoreNames, type ISetupResult } from '@interfaces';
import { useDownloadStore } from '@store';

describe('DownloadStore.setup()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should distinguish a failed initial request from an empty queue and ignore superseded results', async () => {
		const store = useDownloadStore();
		const url = DownloadPaths.getAllDownloadTasksEndpoint();
		const late = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).replyOnce(503, generateFailedResultDTO({ statusCode: 503 }));
		const initial = subscribeSpyTo(store.setup());
		await initial.onComplete();
		expect(initial.getFirstValue()?.isSuccess).toBe(false);
		expect(store.initialSnapshot).toBe('failed');

		mock.onGet(url).replyOnce(() => late.promise).onGet(url).reply(200, generateResultDTO({ downloads: [], patchSequenceByServer: {} }));
		const retry = subscribeSpyTo(store.fetchDownloadList());
		expect(store.initialSnapshot).toBe('loading');
		await subscribeSpyTo(store.fetchDownloadList()).onComplete();
		late.resolve([503, generateFailedResultDTO({ statusCode: 503 })]);
		await retry.onComplete();
		expect(store.initialSnapshot).toBe('ready');
		expect(store.getServersWithDownloads).toEqual([]);
		store.$reset();
		expect(store.initialSnapshot).toBe('loading');
	});

	test('Should return success and complete when setup is run', async () => {
		// Arrange
		const downloadStore = useDownloadStore();
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: [], patchSequenceByServer: {} }));
		mock.onGet(DownloadPaths.getDownloadTaskByGuidEndpoint('*')).reply(200, generateResultDTO([]));
		const setupResult: ISetupResult = {
			isSuccess: true,
			name: StoreNames.DownloadStore,
		};

		// Act
		const result = subscribeSpyTo(downloadStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
		expect(result.receivedComplete()).toEqual(true);
	});
});
