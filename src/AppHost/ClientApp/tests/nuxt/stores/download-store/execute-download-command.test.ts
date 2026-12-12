import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { DownloadActions, DownloadStatus, PlexMediaType, type ServerDownloadProgressDTO } from '@dto';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { DownloadPaths } from '@api-urls';
import { useDownloadStore } from '@store';

import { FrontendTelemetryAction, FrontendTelemetryEvent } from '@composables/telemetry/events';

const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});

const commands = [
	{ name: 'Delete', action: DownloadActions.Delete, ids: ['retained'], url: DownloadPaths.deleteDownloadTaskEndpoint() },
	{ name: 'Clear selected', action: DownloadActions.Clear, ids: ['retained'], url: DownloadPaths.clearCompletedDownloadTasksByDownloadTaskIdEndpoint() },
	{ name: 'Clear server', action: DownloadActions.Clear, ids: [], url: DownloadPaths.clearCompletedDownloadTasksByServerIdEndpoint(7) },
];

function queue(): ServerDownloadProgressDTO[] {
	return [{ id: 7, downloadableTasksCount: 1, downloads: [{
		id: 'retained', title: 'Completed movie', mediaType: PlexMediaType.Movie, status: DownloadStatus.Completed,
		children: [], percentage: 100, dataReceived: 100, dataTotal: 100, downloadSpeed: 0, timeRemaining: 0,
	}] }];
}

describe('DownloadStore.executeDownloadCommand()', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		capture.mockClear();
	});

	test.each([
		{ action: DownloadActions.Start, url: DownloadPaths.startDownloadTaskEndpoint('task') },
		{ action: DownloadActions.Pause, url: DownloadPaths.pauseDownloadTaskEndpoint('task') },
		{ action: DownloadActions.Stop, url: DownloadPaths.stopDownloadTaskEndpoint('task') },
		{ action: DownloadActions.Restart, url: DownloadPaths.restartDownloadTaskEndpoint('task') },
	])('Should send $action without reloading the queue', async ({ action, url }) => {
		// Arrange
		const store = useDownloadStore();
		mock.onPut(url).reply(200, generateResultDTO({}));
		mock.resetHistory();

		// Act
		const result = subscribeSpyTo(store.executeDownloadCommand(action, ['task'], 7));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()?.isSuccess).toBe(true);
		expect(mock.history.put.map((request) => request.url)).toEqual([url]);
		expect(mock.history.get).toHaveLength(0);
	});

	test.each(commands)('Should preserve the failure and queue when $name fails', async ({ action, ids, url }) => {
		// Arrange
		const store = useDownloadStore();
		const retained = queue();
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: retained, patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const failure = generateFailedResultDTO({ statusCode: 503, errors: [{ message: 'Mutation unavailable', reasons: [], metadata: {} }] });
		mock.onDelete(url).reply(503, failure);
		// A successful refresh must never replace the failed mutation result.
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: [], patchSequenceByServer: {} }));
		mock.resetHistory();

		// Act
		const result = subscribeSpyTo(store.executeDownloadCommand(action, ids, 7));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()).toMatchObject({ isSuccess: false, statusCode: 503, errors: failure.errors });
		expect(store.serverDownloads).toEqual(retained);
		expect(mock.history.get).toHaveLength(0);
	});

	test.each(commands)('Should refresh the visible queue after $name succeeds', async ({ action, ids, url }) => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		mock.onDelete(url).reply(200, generateResultDTO({ count: 1 }));
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: [], patchSequenceByServer: {} }));
		mock.resetHistory();

		// Act
		const result = subscribeSpyTo(store.executeDownloadCommand(action, ids, 7));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()?.isSuccess).toBe(true);
		expect(store.serverDownloads).toEqual([]);
		expect(mock.history.get).toHaveLength(1);
	});
	test('Should capture an ID-only control action after validation', async () => {
		const store = useDownloadStore();
		const failure = generateFailedResultDTO({ statusCode: 503, errors: [] });
		mock.onDelete(DownloadPaths.deleteDownloadTaskEndpoint()).reply(503, failure);

		const result = subscribeSpyTo(store.executeDownloadCommand(DownloadActions.Delete, ['retained'], 7));
		await result.onComplete();

		expect(capture).toHaveBeenCalledWith(FrontendTelemetryEvent.FrontendDownloadInteraction, {
			action: FrontendTelemetryAction.Delete,
			server_id: 7,
			download_task_ids: ['retained'],
			selection_count: 1,
		});
	});
});
