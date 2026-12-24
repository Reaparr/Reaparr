import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { flushPromises } from '@vue/test-utils';
import { generateJobStatusUpdate, generatePlexAccount, generatePlexServers, generateResultDTO } from '@mock';
import { DownloadPaths, PlexAccountPaths, PlexLibraryPaths, PlexServerConnectionPaths, PlexServerPaths } from '@api/api-paths';
import { JobStatus, JobTypes, type PlexLibraryDTO, type PlexServerConnectionDTO } from '@dto';
import { useAccountStore, useBackgroundJobsStore, useDownloadStore, useLibraryStore, useServerConnectionStore, useServerStore } from '@store';

describe('ServerStore deletion evicts related store state atomically', () => {
	let { mock, config } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should evict the same access on a live client and one that missed the entire deletion', async () => {
		const servers = generatePlexServers({ config: { seed: 263, plexServerCount: 2 } });
		const target = servers[0]!.id;
		const other = servers[1]!.id;
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		mock.onGet(list).reply(200, generateResultDTO(servers));
		async function client() {
			const pinia = createPinia();
			setActivePinia(pinia);
			const store = useServerStore();
			const jobs = useBackgroundJobsStore();
			const libraries = useLibraryStore();
			const accounts = useAccountStore();
			await subscribeSpyTo(store.setup()).onComplete();
			libraries.libraries = [{ id: 11, plexServerId: target }, { id: 21, plexServerId: other }] as PlexLibraryDTO[];
			accounts.accounts = [generatePlexAccount({ id: 1, partialData: { plexServerAccess: [target, other], plexLibraryAccess: [11, 21] } })];
			return { pinia, store, jobs, libraries, accounts };
		}
		const offline = await client();
		const live = await client();
		mock.resetHistory();
		live.jobs.setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Started, data: { plexServerId: target },
		}));
		expect(offline.store.getServer(target)).not.toBeNull();
		expect(mock.history.get).toHaveLength(0);
		setActivePinia(offline.pinia);
		mock.onGet(list).reply(200, generateResultDTO([servers[1]]));
		await subscribeSpyTo(offline.jobs.reconcileAfterReconnect()).onComplete();
		await flushPromises();
		expect(mock.history.get.filter((request) => request.url === list)).toHaveLength(1);
		for (const { store, libraries, accounts } of [live, offline]) {
			expect(store.servers.map((server) => server.id)).toEqual([other]);
			expect(libraries.libraries.map((library) => library.id)).toEqual([21]);
			expect(accounts.accounts[0]).toMatchObject({ plexServerAccess: [other], plexLibraryAccess: [21] });
		}
	});

	test('Should restore related data only for a temporary omission, not a confirmed deletion', async () => {
		const servers = generatePlexServers({ config: { seed: 263, plexServerCount: 2 } });
		const [first, second] = servers;
		const id = first!.id;
		const other = second!.id;
		const store = useServerStore();
		const libraries = useLibraryStore();
		const accounts = useAccountStore();
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		mock.onGet(list).replyOnce(200, generateResultDTO(servers)).onGet(list).replyOnce(200, generateResultDTO([]));
		await subscribeSpyTo(store.setup()).onComplete();
		const rows = [{ id: 11, plexServerId: id }, { id: 21, plexServerId: other }] as PlexLibraryDTO[];
		libraries.libraries = rows;
		await subscribeSpyTo(store.refreshPlexServers()).onComplete();
		expect(libraries.libraries).toEqual([]);
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Completed, data: { plexServerId: other },
		}));
		const account = generatePlexAccount({ id: 1, partialData: { plexServerAccess: [id, other], plexLibraryAccess: [11, 21] } });
		mock.onGet(list).reply(200, generateResultDTO(servers));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO(rows));
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([account]));
		mock.onGet(PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint()).reply(200, generateResultDTO([{ id: 101, plexServerId: id }]));
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: [{ id, downloads: [] }], patchSequenceByServer: {} }));

		await subscribeSpyTo(store.refreshPlexServers()).onComplete();
		await flushPromises();
		expect(store.servers).toEqual([first]);
		expect(libraries.libraries).toEqual([rows[0]]);
		expect(accounts.accounts[0]).toMatchObject({ plexServerAccess: [id], plexLibraryAccess: [11] });
		expect(useServerConnectionStore().serverConnections).toEqual([{ id: 101, plexServerId: id }]);
		expect(useDownloadStore().serverDownloads).toEqual([{ id, downloads: [] }]);
	});

	test('Should remove the server libraries, connections and account access in one tick', async () => {
		config = { seed: 263, plexServerCount: 1 };
		const servers = generatePlexServers({ config });
		const serverId = servers[0]!.id;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(200, generateResultDTO(servers));
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(serverId)).reply(200, generateResultDTO({}));

		const store = useServerStore();
		const libraryStore = useLibraryStore();
		const connectionStore = useServerConnectionStore();
		const accountStore = useAccountStore();

		libraryStore.libraries = [
			{ id: 11, plexServerId: serverId },
			{ id: 12, plexServerId: serverId },
			{ id: 21, plexServerId: 9999 },
		] as PlexLibraryDTO[];
		connectionStore.serverConnections = [
			{ id: 101, plexServerId: serverId },
			{ id: 102, plexServerId: serverId },
			{ id: 201, plexServerId: 9999 },
		] as PlexServerConnectionDTO[];
		connectionStore.connectionLoadingById = { 101: true, 102: true, 201: true };

		const account = generatePlexAccount({ id: 1, partialData: { plexServerAccess: [serverId, 9999], plexLibraryAccess: [11, 12, 21] } });
		accountStore.accounts = [{ ...account }];
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(() => held.promise);
		const refresh = subscribeSpyTo(accountStore.refreshAccounts());

		await subscribeSpyTo(store.setup()).onComplete();
		await subscribeSpyTo(store.deleteServer(serverId)).onComplete();

		expect(store.getServer(serverId)).toBeNull();
		expect(libraryStore.libraries).toEqual([{ id: 21, plexServerId: 9999 }]);
		expect(connectionStore.serverConnections).toEqual([{ id: 201, plexServerId: 9999 }]);
		expect(connectionStore.connectionLoadingById).toEqual({ 201: true });
		expect(accountStore.accounts[0]).toMatchObject({ plexServerAccess: [9999], plexLibraryAccess: [21] });
		held.resolve([200, generateResultDTO([account])]);
		await refresh.onComplete();
		expect(accountStore.accounts[0]).toMatchObject({ plexServerAccess: [9999], plexLibraryAccess: [21] });
	});
});
