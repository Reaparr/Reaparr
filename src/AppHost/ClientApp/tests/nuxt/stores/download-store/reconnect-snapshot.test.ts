import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { DownloadStatus, PlexMediaType, type DownloadPatchMessagePackDTO, type ServerDownloadProgressDTO } from '@dto';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { DownloadPaths, PlexServerPaths } from '@api-urls';
import { useDownloadStore, useServerStore } from '@store';

const url = DownloadPaths.getAllDownloadTasksEndpoint();
function queue(status = DownloadStatus.Queued, ids = ['current', 'removed']): ServerDownloadProgressDTO[] {
	return [{ id: 7, downloadableTasksCount: ids.length, downloads: ids.map((id) => ({
		id, title: id, status, mediaType: PlexMediaType.Movie, children: [], percentage: 0,
		dataReceived: 0, dataTotal: 100, downloadSpeed: 0, timeRemaining: 0,
	})) }];
}
function patch(sequence: number, status: DownloadStatus): DownloadPatchMessagePackDTO {
	return { serverId: 7, sequence, deletedIds: [], upserts: [{
		id: 'current', parentId: '', status, percentage: 75, dataReceived: 75, dataTotal: 100, downloadSpeed: 0, timeRemaining: 0,
	}] };
}

describe('DownloadStore reconnect snapshots', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should discard a deleted server from late snapshots, buffered and subsequent patches', async () => {
		const store = useDownloadStore();
		store.serverDownloads = queue();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(7)).reply(200, generateResultDTO({}));
		const fetch = subscribeSpyTo(store.fetchDownloadList());
		store.updateDownloadPatch(patch(1, DownloadStatus.Downloading));
		await subscribeSpyTo(useServerStore().deleteServer(7)).onComplete();
		expect(store.serverDownloads).toEqual([]);
		held.resolve([200, generateResultDTO({ downloads: queue(), patchSequenceByServer: { 7: 1 } })]);
		await fetch.onComplete();
		store.updateDownloadPatch(patch(2, DownloadStatus.Completed));
		expect(store.serverDownloads).toEqual([]);
		expect(store.latestPatchSequenceByServer).toEqual({});
		expect(mock.history.get).toHaveLength(1);
	});

	test('Should restore missed deletions and keep new-process patches received during reconnect', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		store.updateDownloadPatch(patch(100, DownloadStatus.Downloading));
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);

		// Act
		const reconnect = subscribeSpyTo(store.reconcileAfterReconnect());
		store.updateDownloadPatch(patch(1, DownloadStatus.Completed));
		held.resolve([200, generateResultDTO({ downloads: queue(DownloadStatus.Paused, ['current']), patchSequenceByServer: {} })]);
		await reconnect.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'current', status: DownloadStatus.Completed },
		]);
		expect(store.latestPatchSequenceByServer[7]).toBe(1);
		store.updateDownloadPatch(patch(2, DownloadStatus.Stopped));
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Stopped);
	});

	test('Should install a newer snapshot over an older buffered patch and reject delayed covered packets', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		const snapshot = queue(DownloadStatus.Completed, ['current']);
		snapshot[0]!.downloads[0]!.percentage = 100;
		const fetch = subscribeSpyTo(store.fetchDownloadList());
		store.updateDownloadPatch(patch(10, DownloadStatus.Downloading));

		// Act
		held.resolve([200, generateResultDTO({ downloads: snapshot, patchSequenceByServer: { 7: 10 } })]);
		await fetch.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Completed);
		expect(store.serverDownloads[0]!.downloads[0]!.percentage).toBe(100);
		store.updateDownloadPatch(patch(10, DownloadStatus.Paused));
		store.updateDownloadPatch(patch(9, DownloadStatus.Error));
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Completed);
		expect(store.serverDownloads[0]!.downloads[0]!.percentage).toBe(100);
		store.updateDownloadPatch(patch(11, DownloadStatus.Downloading));
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Downloading);
	});

	test('Should not resample live speed while replaying an already-applied patch over a stale snapshot', async () => {
		const store = useDownloadStore();
		const activeQueue = queue(DownloadStatus.Downloading, ['current']);
		activeQueue[0]!.downloads[0]!.dataReceived = 10;
		activeQueue[0]!.downloads[0]!.downloadSpeed = 10;
		mock.onGet(url).reply(200, generateResultDTO({ downloads: activeQueue, patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		expect(store.getServerQueueSummary(7)?.seconds).toBe(9);

		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		const fetch = subscribeSpyTo(store.fetchDownloadList());
		const livePatch = patch(1, DownloadStatus.Downloading);
		livePatch.upserts[0]!.dataReceived = 20;
		livePatch.upserts[0]!.downloadSpeed = 20;
		store.updateDownloadPatch(livePatch);
		const liveSummary = store.getServerQueueSummary(7);

		const staleQueue = queue(DownloadStatus.Downloading, ['current']);
		staleQueue[0]!.downloads[0]!.dataReceived = 15;
		staleQueue[0]!.downloads[0]!.downloadSpeed = 999;
		held.resolve([200, generateResultDTO({ downloads: staleQueue, patchSequenceByServer: {} })]);
		await fetch.onComplete();

		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Downloading);
		expect(liveSummary).toEqual({ received: 20, total: 100, seconds: 6, ifResumed: false });
		expect(store.getServerQueueSummary(7)).toEqual(liveSummary);
	});

	test('Should replay a newer buffered patch over an older snapshot using the snapshot watermark', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		const snapshot = queue(DownloadStatus.Paused, ['current']);
		snapshot[0]!.downloads[0]!.percentage = 10;
		const fetch = subscribeSpyTo(store.fetchDownloadList());
		store.updateDownloadPatch(patch(10, DownloadStatus.Completed));

		// Act
		held.resolve([200, generateResultDTO({ downloads: snapshot, patchSequenceByServer: { 7: 9 } })]);
		await fetch.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Completed);
		expect(store.serverDownloads[0]!.downloads[0]!.percentage).toBe(75);
		store.updateDownloadPatch(patch(10, DownloadStatus.Paused));
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Completed);
	});

	test('Should apply sequence floors independently for each server', async () => {
		// Arrange
		const store = useDownloadStore();
		const firstServer = queue()[0]!;
		const secondServer = queue()[0]!;
		secondServer.id = 8;
		secondServer.downloads[0]!.id = 'server-8';
		mock.onGet(url).reply(200, generateResultDTO({
			downloads: [firstServer, secondServer],
			patchSequenceByServer: { 7: 10, 8: 0 },
		}));
		await subscribeSpyTo(store.setup()).onComplete();
		const server8Patch = patch(1, DownloadStatus.Completed);
		server8Patch.serverId = 8;
		server8Patch.upserts[0]!.id = 'server-8';

		// Act
		store.updateDownloadPatch(patch(10, DownloadStatus.Error));
		store.updateDownloadPatch(server8Patch);

		// Assert
		expect(store.serverDownloads.find((server) => server.id === 7)!.downloads[0]!.status).toBe(DownloadStatus.Queued);
		expect(store.serverDownloads.find((server) => server.id === 8)!.downloads[0]!.status).toBe(DownloadStatus.Completed);
	});

	test('Should not refetch when a covered buffered patch targets a node removed by the snapshot', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		const fetch = subscribeSpyTo(store.fetchDownloadList());
		const removedPatch = patch(10, DownloadStatus.Completed);
		removedPatch.upserts[0]!.id = 'removed';
		store.updateDownloadPatch(removedPatch);
		const snapshot = queue(DownloadStatus.Queued, ['current']);

		// Act
		held.resolve([200, generateResultDTO({ downloads: snapshot, patchSequenceByServer: { 7: 10 } })]);
		await fetch.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads.map(({ id }) => id)).toEqual(['current']);
		expect(mock.history.get).toHaveLength(2);
	});

	test('Should ignore older snapshot responses and finalizers while retaining patches for the latest request', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const old = Promise.withResolvers<[number, unknown]>();
		const current = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).replyOnce(() => old.promise).onGet(url).replyOnce(() => current.promise);

		// Act
		const first = subscribeSpyTo(store.fetchDownloadList());
		const second = subscribeSpyTo(store.fetchDownloadList());
		store.updateDownloadPatch(patch(1, DownloadStatus.Completed));
		old.resolve([200, generateResultDTO({ downloads: queue(DownloadStatus.Paused), patchSequenceByServer: {} })]);
		await first.onComplete();
		store.updateDownloadPatch(patch(2, DownloadStatus.Stopped));
		current.resolve([200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} })]);
		await second.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Stopped);
		expect(store.latestPatchSequenceByServer[7]).toBe(2);
	});

	test('Should retain the queue and live patches after a failed reconnect without retrying automatically', async () => {
		const measured = vi.spyOn(useNuxtApp().$telemetry, 'performanceMeasured').mockClear();
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		mock.resetHistory();

		// Act
		const reconnect = subscribeSpyTo(store.reconcileAfterReconnect());
		const first = patch(1, DownloadStatus.Downloading);
		first.upserts[0]!.downloadSpeed = 10;
		store.updateDownloadPatch(first);
		const live = patch(2, DownloadStatus.Downloading);
		live.upserts[0]!.downloadSpeed = 20;
		store.updateDownloadPatch(live);
		const liveSummary = store.getServerQueueSummary(7);
		const unknown = patch(3, DownloadStatus.Downloading);
		unknown.upserts[0]!.id = 'created-during-outage';
		store.updateDownloadPatch(unknown);
		held.resolve([503, generateFailedResultDTO({ statusCode: 503 })]);
		await reconnect.onComplete();

		// Assert
		expect(reconnect.getLastValue()?.isSuccess).toBe(false);
		expect(measured).toHaveBeenCalledExactlyOnceWith('reconnect_snapshot', 'Failed', expect.any(Number), 3);
		expect(store.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'current', status: DownloadStatus.Downloading }, { id: 'removed', status: DownloadStatus.Queued },
		]);
		expect(store.getServerQueueSummary(7)).toEqual(liveSummary);
		const next = patch(4, DownloadStatus.Downloading);
		next.upserts[0]!.downloadSpeed = 45;
		store.updateDownloadPatch(next);
		expect(store.getServerQueueSummary(7)?.seconds).toBe(5);
		expect(mock.history.get).toHaveLength(1);
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(DownloadStatus.Completed, ['current']), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.reconcileAfterReconnect()).onComplete();
		expect(store.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'current', status: DownloadStatus.Completed },
		]);
	});

	test('Should reject an old-session snapshot and buffered patches after reset', async () => {
		const measured = vi.spyOn(useNuxtApp().$telemetry, 'performanceMeasured').mockClear();
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const old = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).replyOnce(() => old.promise).onGet(url).reply(200, generateResultDTO({ downloads: queue(DownloadStatus.Paused, ['current']), patchSequenceByServer: {} }));
		const reconnect = subscribeSpyTo(store.reconcileAfterReconnect());
		store.updateDownloadPatch(patch(100, DownloadStatus.Completed));

		// Act
		store.$reset();
		await subscribeSpyTo(store.fetchDownloadList()).onComplete();
		old.resolve([200, generateResultDTO({ downloads: queue(DownloadStatus.Downloading), patchSequenceByServer: {} })]);
		await reconnect.onComplete();
		expect(measured).not.toHaveBeenCalled();
		store.updateDownloadPatch(patch(1, DownloadStatus.Stopped));

		// Assert
		expect(store.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'current', status: DownloadStatus.Stopped },
		]);
		expect(store.latestPatchSequenceByServer[7]).toBe(1);
	});

	test('Should apply a buffered patch to a new task supplied by the snapshot without another lookup', async () => {
		// Arrange
		const store = useDownloadStore();
		mock.onGet(url).reply(200, generateResultDTO({ downloads: queue(), patchSequenceByServer: {} }));
		await subscribeSpyTo(store.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(url).reply(() => held.promise);
		mock.resetHistory();
		const created = patch(1, DownloadStatus.Downloading);
		created.upserts[0]!.id = 'created-during-outage';
		created.upserts[0]!.downloadSpeed = 10;

		// Act
		const reconnect = subscribeSpyTo(store.reconcileAfterReconnect());
		store.updateDownloadPatch(created);
		held.resolve([200, generateResultDTO({ downloads: queue(DownloadStatus.Queued, ['created-during-outage']), patchSequenceByServer: {} })]);
		await reconnect.onComplete();

		// Assert
		expect(store.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'created-during-outage', status: DownloadStatus.Downloading },
		]);
		expect(store.getServerQueueSummary(7)?.seconds).toBe(3);
		expect(mock.history.get).toHaveLength(1);
	});
});
