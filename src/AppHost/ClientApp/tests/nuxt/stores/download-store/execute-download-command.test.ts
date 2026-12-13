import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { DownloadActions, DownloadStatus, PlexMediaType, type ServerDownloadProgressDTO } from '@dto';
import { generateFailedResultDTO, generatePlexServer, generateResultDTO } from '@mock';
import { DownloadPaths } from '@api-urls';
import { useDownloadStore, useServerStore } from '@store';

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
	test.each([7, 8])('Should delete and clear only the selection on server %i when both tables are checked', async (serverId) => {
		// Arrange
		const store = useDownloadStore();
		useServerStore().servers = [generatePlexServer({ id: 7 }), generatePlexServer({ id: 8 })];
		const checked = { checked: true, partialChecked: false };
		const completed = queue()[0]!.downloads[0]!;
		const paused = { ...completed, id: 'paused', status: DownloadStatus.Paused };
		const added = { ...completed, id: 'new', status: DownloadStatus.Queued };
		const parent = { ...paused, id: 'parent', children: [paused] };
		const downloads = [
			{ id: 7, downloadableTasksCount: 1, downloads: [parent] },
			{ id: 8, downloadableTasksCount: 1, downloads: [completed] },
		];
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads, patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		store.updateSelectedDownloadTasks(7, { parent: checked, paused: checked });
		store.updateSelectedDownloadTasks(8, { retained: checked });
		const confirmed = store.getSelectedDownloadTaskIds(serverId);
		parent.children.push(added);
		await subscribeSpyTo(store.fetchDownloadList()).onComplete();
		mock.onDelete(DownloadPaths.deleteDownloadTaskEndpoint()).reply(200, generateResultDTO(null));
		const otherServerId = serverId === 7 ? 8 : 7;
		const expected = serverId === 7 ? paused.id : completed.id;
		const retained = serverId === 7 ? completed.id : paused.id;

		// Act
		await subscribeSpyTo(store.deleteSelectedDownloads(serverId, confirmed)).onComplete();

		// Assert
		expect(confirmed).toEqual([expected]);
		expect(mock.history.delete).toHaveLength(1);
		expect(JSON.parse(mock.history.delete[0]!.data)).toEqual([expected]);
		expect(store.getSelectedDownloadTasks(serverId)).toEqual({});
		expect(store.getSelectedDownloadTaskIds(otherServerId)).toEqual([retained]);
	});

	test('Should exclude removed and newly selected tasks and preserve both tables on failure', async () => {
		// Arrange
		const store = useDownloadStore();
		const first = queue()[0]!;
		const task = first.downloads[0]!;
		first.downloads.push({ ...task, id: 'removed' }, { ...task, id: 'new' });
		store.serverDownloads = [first, { id: 8, downloadableTasksCount: 1, downloads: [{ ...task, id: 'other' }] }];
		const checked = { checked: true, partialChecked: false };
		store.updateSelectedDownloadTasks(7, { retained: checked, removed: checked });
		store.updateSelectedDownloadTasks(8, { other: checked });
		const confirmed = store.getSelectedDownloadTaskIds(7);
		store.updateDownloadPatch({ serverId: 7, sequence: 1, deletedIds: ['removed'], upserts: [] });
		store.updateSelectedDownloadTasks(7, { retained: checked, removed: checked, new: checked });
		mock.onDelete(DownloadPaths.deleteDownloadTaskEndpoint()).reply(503, generateFailedResultDTO({ statusCode: 503, errors: [] }));

		// Act
		const result = subscribeSpyTo(store.deleteSelectedDownloads(7, confirmed));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()?.isSuccess).toBe(false);
		expect(JSON.parse(mock.history.delete[0]!.data)).toEqual(['retained']);
		expect(store.getSelectedDownloadTaskIds(7)).toEqual(['retained', 'new']);
		expect(store.getSelectedDownloadTaskIds(8)).toEqual(['other']);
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
