import { beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { flushPromises } from '@vue/test-utils';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generateJobStatusUpdate, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api/api-paths';
import { JobStatus, JobTypes } from '@dto';
import { useBackgroundJobsStore, useServerStore } from '@store';

describe('ServerStore.deleteServer()', () => {
	let { mock, config } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		vi.restoreAllMocks();
	});

	async function setupWithServer() {
		config = { seed: 263, plexServerCount: 1 };
		const servers = generatePlexServers({ config });
		const serverId = servers[0]!.id;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint())
			.replyOnce(200, generateResultDTO(servers));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		return { store, serverId, servers };
	}

	test('Should remove the server and report success when the delete succeeds', async () => {
		// Arrange
		const { store, serverId } = await setupWithServer();
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId))
			.reply(200, generateResultDTO({}));

		// Act
		const result = subscribeSpyTo(store.deleteServer(serverId));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()).toMatchObject({ isSuccess: true });
		expect(store.getServer(serverId)).toBeNull();
		expect(mock.history.delete).toHaveLength(1);
	});

	test('Should keep the live server and preserve the error when the delete fails', async () => {
		// Arrange
		const { store, serverId } = await setupWithServer();
		const failure = generateFailedResultDTO({
			statusCode: 500,
			errors: [{ message: 'Failed to delete server', reasons: [], metadata: {} }],
		});
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId))
			.reply(500, failure);

		// Act
		const result = subscribeSpyTo(store.deleteServer(serverId));
		await result.onComplete();

		// Assert
		expect(result.getLastValue()).toMatchObject({ isSuccess: false, errors: failure.errors });
		expect(store.getServer(serverId)).not.toBeNull();
		expect(store.servers).toHaveLength(1);
	});

	test('Should keep the server available when scheduling rolls back during a list refresh', async () => {
		const { store, servers, serverId } = await setupWithServer();
		const deletion = Promise.withResolvers<[number, unknown]>();
		const late = Promise.withResolvers<[number, unknown]>();
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId)).reply(() => deletion.promise);
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		mock.onGet(list).replyOnce(200, generateResultDTO([])).onGet(list).replyOnce(() => late.promise);
		const request = subscribeSpyTo(store.deleteServer(serverId));
		await subscribeSpyTo(store.refreshPlexServers()).onComplete();
		expect(store.servers).toEqual(servers);
		const refresh = subscribeSpyTo(store.refreshPlexServers());
		deletion.resolve([500, generateFailedResultDTO({ statusCode: 500 })]);
		await request.onComplete();
		late.resolve([200, generateResultDTO([])]);
		await refresh.onComplete();
		expect(request.getLastValue()?.isSuccess).toBe(false);
		expect(store.isDeleted(serverId)).toBe(false);
		expect(store.servers).toEqual(servers);
		mock.onGet(list).reply(200, generateResultDTO(servers));
		await subscribeSpyTo(store.refreshPlexServers()).onComplete();
		expect(store.servers).toEqual(servers);
	});

	test('Should not infer acceptance from a second request after a gateway timeout', async () => {
		const { store, serverId } = await setupWithServer();
		mock.resetHistory();
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId))
			.reply(504, generateFailedResultDTO({ statusCode: 504 }));
		const result = subscribeSpyTo(store.deleteServer(serverId));
		await result.onComplete();
		expect(result.getLastValue()).toMatchObject({ isSuccess: false, statusCode: 504 });
		expect(store.getServer(serverId)).not.toBeNull();
		expect(mock.history.get).toHaveLength(0);
	});

	test.each([true, false])('Should isolate failed cleanup (failure before acceptance: %s)', async (early) => {
		const { store, serverId } = await setupWithServer();
		mock.resetHistory();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId)).reply(() => held.promise);
		const result = subscribeSpyTo(store.deleteServer(serverId));
		const accept = async () => {
			held.resolve([200, generateResultDTO({})]);
			await result.onComplete();
		};
		if (!early) {
			await accept();
			expect(store.getServer(serverId)).toBeNull();
		}
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Failed, data: { plexServerId: serverId },
		}));
		await flushPromises();
		if (early) await accept();
		expect(store.getServer(serverId)).toBeNull();
		expect(store.deletions).toMatchObject([{ plexServerId: serverId }]);
		expect(mock.history.get).toHaveLength(0);
	});

	test('Should reconcile a delayed deletion snapshot without losing live failures or reviving completed jobs', async () => {
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexServerPaths.getPlexServerDeletionsEndpoint()).reply(() => held.promise);
		const { store } = await setupWithServer();
		const jobs = useBackgroundJobsStore();
		const failed = { plexServerId: 32, serverName: 'First' };
		const completed = { plexServerId: 33, serverName: 'Second' };
		jobs.setStatusJobUpdate(generateJobStatusUpdate({ jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Failed, data: failed }));
		jobs.setStatusJobUpdate(generateJobStatusUpdate({ jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Completed, data: completed }));
		const other = { plexServerId: 34, serverName: 'Other' };
		held.resolve([200, generateResultDTO([completed, other])]);
		await flushPromises();
		expect(store.deletions).toEqual([other, failed]);
	});

	test('Should not offer retry again when an older failure snapshot arrives after retry acceptance', async () => {
		const { store, serverId } = await setupWithServer();
		const failed = { plexServerId: serverId, serverName: 'Failed deletion' };
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Failed, data: failed,
		}));
		expect(store.deletions).toEqual([failed]);
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexServerPaths.getPlexServerDeletionsEndpoint()).reply(() => held.promise);
		const snapshot = subscribeSpyTo(store.refreshDeletions());
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId)).reply(200, generateResultDTO({}));
		await subscribeSpyTo(store.deleteServer(serverId)).onComplete();
		held.resolve([200, generateResultDTO([failed])]);
		await snapshot.onComplete();
		expect(store.deletions).toEqual([]);
		expect(store.getServer(serverId)).toBeNull();
	});

	test('Should load unrelated servers when deletion starts during setup', async () => {
		const servers = generatePlexServers({ config: { seed: 263, plexServerCount: 2 } });
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(() => held.promise);
		const store = useServerStore();
		const setup = subscribeSpyTo(store.setup());

		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Started, data: { plexServerId: servers[0]!.id },
		}));
		held.resolve([200, generateResultDTO(servers)]);
		await setup.onComplete();

		expect(store.servers).toEqual([servers[1]]);
	});

	test('Should not repopulate the previous session when a server list resolves after reset', async () => {
		const { store, servers } = await setupWithServer();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(() => held.promise);
		const refresh = subscribeSpyTo(store.refreshPlexServers());
		store.$reset();
		held.resolve([200, generateResultDTO(servers)]);
		await refresh.onComplete();
		expect(store.servers).toEqual([]);
	});

	test('Should ignore a stale server-list response that was in flight when the delete was confirmed', async () => {
		// Arrange
		const { store, serverId, servers } = await setupWithServer();

		const { promise: staleFetchResponse, resolve: resolveStaleFetch } = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint())
			.replyOnce(() => staleFetchResponse);

		const staleFetch = subscribeSpyTo(store.refreshPlexServers());

		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId))
			.reply(200, generateResultDTO({}));

		// Act
		const deleteResult = subscribeSpyTo(store.deleteServer(serverId));
		await deleteResult.onComplete();
		expect(store.getServer(serverId)).toBeNull();

		resolveStaleFetch([200, generateResultDTO(servers)]);
		await staleFetch.onComplete();

		// Assert
		expect(store.getServer(serverId)).toBeNull();
		expect(store.servers).toHaveLength(0);
	});
});
