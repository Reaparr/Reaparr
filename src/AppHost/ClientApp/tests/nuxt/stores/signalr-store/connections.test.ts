import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { HubConnectionState } from '@microsoft/signalr';
import { testHubs } from '~~/tests/_base/global-auth-setup';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { useBackgroundJobsStore, useSignalrStore, useLibraryStore, useDownloadStore, useNotificationsStore } from '@store';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { NotificationPaths, PlexLibraryPaths } from '@api/api-paths';
import { DownloadStatus, JobStatus, JobTypes, LibrarySyncJobStatus, LogSeverity, MessageTypes, NotificationLevel, PlexMediaType, type NotificationDTO, type ServerDownloadProgressDTO } from '@dto';
import { generateFailedResultDTO, generateJobStatusUpdate, generateLibrarySyncJobQueue, generateResultDTO } from '@mock';
import { flushPromises } from '@vue/test-utils';

type HubName = 'progress' | 'download' | 'notifications' | 'logs';

type ReconnectedHandler = () => void;

interface MockHub {
	state: HubConnectionState;
	handlers: Map<string, (data: unknown) => void>;
	on: (event: string, callback: (data: unknown) => void) => void;
	off: (event: string) => void;
	onreconnected: (callback: ReconnectedHandler) => void;
	onreconnecting: (callback: ReconnectedHandler) => void;
	reconnecting?: ReconnectedHandler;
	reconnected?: ReconnectedHandler;
	start: () => Promise<void>;
	stop: () => Promise<void>;
}
const hubConnections = testHubs as Map<HubName, MockHub>;

describe('SignalrStore connections', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		mock.onGet('/api/Download').reply(200, {
			isSuccess: true,
			errors: [],
			successes: [],
			statusCode: 200,
			value: { downloads: [], patchSequenceByServer: {} },
		});
		mock.onGet(NotificationPaths.getAllNotificationsEndpoint()).reply(200, generateResultDTO([]));
		setActivePinia(createPinia());
		hubConnections.clear();
		hubConnections.set('progress', createHub());
		hubConnections.set('download', createHub());
		hubConnections.set('notifications', createHub());
		hubConnections.set('logs', createHub());
	});

	test('Should start all hub connections when setup is run and hubs are disconnected', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const progressHub = hubConnections.get('progress')!;
		const downloadHub = hubConnections.get('download')!;
		const notificationsHub = hubConnections.get('notifications')!;

		// Act
		await subscribeSpyTo(signalrStore.setup()).onComplete();

		// Assert
		expect(progressHub.start).toHaveBeenCalledTimes(1);
		expect(downloadHub.start).toHaveBeenCalledTimes(1);
		expect(notificationsHub.start).toHaveBeenCalledTimes(1);
	});

	test('Should not start already connected hub connections when setup is run', async () => {
		// Arrange
		hubConnections.set('progress', createHub(HubConnectionState.Connected));
		hubConnections.set('download', createHub(HubConnectionState.Connected));
		hubConnections.set('notifications', createHub(HubConnectionState.Connected));
		const signalrStore = useSignalrStore();
		const progressHub = hubConnections.get('progress')!;
		const downloadHub = hubConnections.get('download')!;
		const notificationsHub = hubConnections.get('notifications')!;

		// Act
		await subscribeSpyTo(signalrStore.setup()).onComplete();

		// Assert
		expect(progressHub.start).toHaveBeenCalledTimes(0);
		expect(downloadHub.start).toHaveBeenCalledTimes(0);
		expect(notificationsHub.start).toHaveBeenCalledTimes(0);
	});

	test('repairs jobs and the persisted queue on progress reconnect only and ignores the old session', async () => {
		const signalr = useSignalrStore();
		const jobs = useBackgroundJobsStore();
		const library = useLibraryStore();
		const progress = hubConnections.get('progress')!;
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		const queuePath = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		const queue = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 1, status: LibrarySyncJobStatus.Processing });
		const job = generateJobStatusUpdate({ jobType: JobTypes.LibrarySyncJob, jobStatus: JobStatus.Started, data: {} });
		mock.onGet(path).reply(200, generateResultDTO([job]));
		mock.onGet(queuePath).reply(200, generateResultDTO([queue]));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		await subscribeSpyTo(signalr.setup()).onComplete();
		await subscribeSpyTo(jobs.setup()).onComplete();
		await subscribeSpyTo(library.setup()).onComplete();
		await subscribeSpyTo(library.setup()).onComplete();
		expect(jobs.running.has(job.id)).toBe(true);
		expect(library.getIsLibrarySyncing(11)).toBe(true);
		mock.onGet(path).reply(200, generateResultDTO([]));
		mock.onGet(queuePath).reply(200, generateResultDTO([{ ...queue, status: LibrarySyncJobStatus.Completed }]));
		mock.resetHistory();
		const oldHandler = progress.handlers.get(MessageTypes.JobStatusUpdate)!;
		progress.reconnected?.();
		await flushPromises();
		expect(jobs.running.size).toBe(0);
		expect(library.getLibrarySyncQueue(11)?.status).toBe(LibrarySyncJobStatus.Completed);
		expect(mock.history.get.filter((request) => request.url === path)).toHaveLength(1);
		expect(mock.history.get.filter((request) => request.url === queuePath)).toHaveLength(1);
		await signalr.resetSession();
		mock.resetHistory();
		oldHandler(job);
		progress.reconnected?.();
		await flushPromises();
		expect(jobs.running.size).toBe(0);
		expect(mock.history.get).toHaveLength(0);
	});

	test('defers queue recovery for overlapping reconnects and clears stale queue state', async () => {
		// Arrange
		const signalr = useSignalrStore();
		const library = useLibraryStore();
		const path = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		const staleQueue = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 1, status: LibrarySyncJobStatus.Processing });
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(path).reply(200, generateResultDTO([staleQueue]));
		await subscribeSpyTo(library.setup()).onComplete();
		await subscribeSpyTo(signalr.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		mock.resetHistory();
		const progress = hubConnections.get('progress')!;
		const notifications = hubConnections.get('notifications')!;

		// Act
		progress.reconnected!();
		await flushPromises();
		notifications.reconnected!();
		progress.reconnected!();
		await flushPromises();
		expect(library.syncQueues).toEqual([staleQueue]);
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(1);
		mock.onGet(path).reply(200, generateResultDTO([]));
		held.resolve([200, generateResultDTO([staleQueue])]);
		await flushPromises();

		// Assert
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(2);
		expect(library.syncQueues).toEqual([]);
		await signalr.resetSession();
	});
	test.each(['progress', 'notifications'] as const)('shares one queue read when %s reconnects first', async (first) => {
		const signalr = useSignalrStore();
		const library = useLibraryStore();
		const path = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		await subscribeSpyTo(library.setup()).onComplete();
		await subscribeSpyTo(signalr.setup()).onComplete();
		const queue = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 1, status: LibrarySyncJobStatus.Processing });
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		mock.resetHistory();
		const second = first === 'progress' ? 'notifications' : 'progress';
		hubConnections.get(first)!.reconnected?.();
		await flushPromises();
		hubConnections.get(second)!.reconnected?.();
		await flushPromises();
		expect(mock.history.get.filter((request) => request.url === path)).toHaveLength(1);
		held.resolve([200, generateResultDTO([queue])]);
		await flushPromises();
		expect(library.getLibrarySyncQueue(11)).toEqual(queue);

		mock.onGet(path).reply(200, generateResultDTO([]));
		hubConnections.get(second)!.reconnected?.();
		await flushPromises();
		expect(mock.history.get.filter((request) => request.url === path)).toHaveLength(2);
		expect(library.syncQueues).toEqual([]);
		await signalr.resetSession();
	});

	test('Should release a failed shared queue read without losing jobs, notifications or the last queue', async () => {
		// Arrange
		const signalr = useSignalrStore();
		const library = useLibraryStore();
		const jobs = useBackgroundJobsStore();
		const notifications = useNotificationsStore();
		const path = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		const previous = generateLibrarySyncJobQueue({ plexServerId: 2, plexLibraryId: 17, createdAt: '2026-02-01T12:00:00Z' });
		const job = generateJobStatusUpdate({
			jobType: JobTypes.LibrarySyncJob, jobStatus: JobStatus.Started, data: { libraryId: 17, serverId: 2 },
			partial: { id: 'library-fire', jobStartTime: '2026-02-01T12:01:00Z' },
		});
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(path).reply(200, generateResultDTO([previous]));
		await subscribeSpyTo(library.setup()).onComplete();
		await subscribeSpyTo(jobs.setup()).onComplete();
		await subscribeSpyTo(notifications.setup()).onComplete();
		await subscribeSpyTo(signalr.setup()).onComplete();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		mock.onGet(BackgroundJobsPaths.getAllBackgroundJobsEndpoint()).reply(200, generateResultDTO([job]));
		mock.onGet(NotificationPaths.getAllNotificationsEndpoint()).reply(200, generateResultDTO([notification(42)]));
		mock.resetHistory();

		// Act
		hubConnections.get('progress')!.reconnected!();
		hubConnections.get('notifications')!.reconnected!();
		await flushPromises();
		expect([...jobs.running.keys()]).toEqual(['library-fire']);
		expect(notifications.getNotifications).toEqual([notification(42)]);
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(1);
		held.resolve([503, generateFailedResultDTO({ statusCode: 503 })]);
		await flushPromises();
		expect(library.syncQueues).toEqual([previous]);
		const current = { ...previous, status: LibrarySyncJobStatus.Processing };
		mock.onGet(path).reply(200, generateResultDTO([current]));
		hubConnections.get('notifications')!.reconnected!();
		await flushPromises();

		// Assert
		expect(library.syncQueues).toEqual([current]);
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(2);
		expect(mock.history.get.filter(({ url }) => url === BackgroundJobsPaths.getAllBackgroundJobsEndpoint())).toHaveLength(1);
		await signalr.resetSession();
	});

	test('Should let a live completion supersede a shared recovery snapshot without replaying the old queue', async () => {
		// Arrange
		const signalr = useSignalrStore();
		const library = useLibraryStore();
		const path = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		const running = generateLibrarySyncJobQueue({
			plexServerId: 2, plexLibraryId: 17, status: LibrarySyncJobStatus.Processing, createdAt: '2026-02-01T12:00:00Z',
		});
		const completed = { ...running, status: LibrarySyncJobStatus.Completed, completedAt: '2026-02-01T12:05:00Z' };
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(path).reply(200, generateResultDTO([running]));
		await subscribeSpyTo(library.setup()).onComplete();
		await subscribeSpyTo(signalr.setup()).onComplete();
		const progress = hubConnections.get('progress')!;
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		mock.resetHistory();

		// Act
		hubConnections.get('notifications')!.reconnected!();
		progress.reconnected!();
		await flushPromises();
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(1);
		mock.onGet(path).reply(200, generateResultDTO([completed]));
		progress.handlers.get(MessageTypes.JobStatusUpdate)!(generateJobStatusUpdate({
			jobType: JobTypes.LibrarySyncJob, jobStatus: JobStatus.Completed, data: { libraryId: 17, serverId: 2 },
			partial: { id: 'finished', jobStartTime: running.createdAt },
		}));
		await flushPromises();
		expect(library.syncQueues).toEqual([completed]);
		held.resolve([200, generateResultDTO([running])]);
		await flushPromises();

		// Assert
		expect(library.syncQueues).toEqual([completed]);
		expect(library.getIsLibrarySyncing(17)).toBe(false);
		expect(mock.history.get.filter(({ url }) => url === path)).toHaveLength(2);
		await signalr.resetSession();
	});

	test('Should abort both pending snapshots on logout and ignore callbacks from replaced hubs', async () => {
		// Arrange
		const signalr = useSignalrStore();
		const jobs = useBackgroundJobsStore();
		const library = useLibraryStore();
		const queuePath = PlexLibraryPaths.getLibrarySyncStatusEndpoint();
		const jobsPath = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		const oldProgress = hubConnections.get('progress')!;
		const oldNotifications = hubConnections.get('notifications')!;
		await subscribeSpyTo(signalr.setup()).onComplete();
		const queueResponse = Promise.withResolvers<[number, unknown]>();
		const jobsResponse = Promise.withResolvers<[number, unknown]>();
		mock.onGet(queuePath).reply(() => queueResponse.promise);
		mock.onGet(jobsPath).reply(() => jobsResponse.promise);
		oldProgress.reconnected!();
		oldNotifications.reconnected!();
		await flushPromises();
		const requests = mock.history.get.filter(({ url }) => url === queuePath || url === jobsPath);
		expect(requests.map(({ url }) => url).sort()).toEqual([jobsPath, queuePath].sort());
		expect(requests.map(({ signal }) => signal?.aborted)).toEqual([false, false]);

		// Act
		await signalr.resetSession();
		expect(requests.map(({ signal }) => signal?.aborted)).toEqual([true, true]);
		for (const name of hubConnections.keys()) hubConnections.set(name, createHub());
		await subscribeSpyTo(signalr.setup()).onComplete();
		mock.resetHistory();
		oldProgress.state = oldNotifications.state = HubConnectionState.Connected;
		oldProgress.reconnected!();
		oldNotifications.reconnected!();
		await flushPromises();
		expect(mock.history.get).toEqual([]);
		const current = generateLibrarySyncJobQueue({ plexServerId: 7, plexLibraryId: 91, createdAt: '2026-02-02T00:00:00Z' });
		mock.onGet(queuePath).reply(200, generateResultDTO([current]));
		mock.onGet(jobsPath).reply(200, generateResultDTO([]));
		hubConnections.get('progress')!.reconnected!();
		await flushPromises();
		queueResponse.resolve([200, generateResultDTO([])]);
		jobsResponse.resolve([500, generateFailedResultDTO()]);
		await flushPromises();

		// Assert
		expect(library.syncQueues).toEqual([current]);
		expect(jobs.synchronized).toBe(true);
		expect(mock.history.get.map(({ url }) => url).sort()).toEqual([jobsPath, queuePath].sort());
		await signalr.resetSession();
	});

	test('Should refresh library sync status once after the notification hub reconnects', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const libraryStore = useLibraryStore();
		const notificationsHub = hubConnections.get('notifications')!;
		const queue = generateLibrarySyncJobQueue({ plexLibraryId: 11, plexServerId: 1, status: LibrarySyncJobStatus.Queued });
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([queue]));

		// Act
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		notificationsHub.reconnected?.();
		await flushPromises();

		// Assert
		expect(mock.history.get.filter((request) => request.url === PlexLibraryPaths.getLibrarySyncStatusEndpoint())).toHaveLength(1);
		expect(libraryStore.getLibrarySyncQueue(11)).toEqual(queue);
		expect(mock.history.get.some((request) => request.url === BackgroundJobsPaths.getAllBackgroundJobsEndpoint())).toBe(false);
	});

	test('Should recover notifications missed before the current notification hub reconnects', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const notificationsStore = useNotificationsStore();
		const current = notification(1);
		const missed = notification(2);
		const endpoint = NotificationPaths.getAllNotificationsEndpoint();
		mock.onGet(endpoint).reply(200, generateResultDTO([current]));
		await subscribeSpyTo(notificationsStore.setup()).onComplete();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		expect(notificationsStore.getNotifications).toEqual([current]);
		mock.onGet(endpoint).reply(200, generateResultDTO([current, missed]));
		mock.resetHistory();

		// Act
		hubConnections.get('notifications')!.reconnected?.();
		await flushPromises();

		// Assert
		expect(notificationsStore.getVisibleNotifications).toEqual([current, missed]);
		expect(mock.history.get.filter((request) => request.url === endpoint)).toHaveLength(1);
		await signalrStore.resetSession();
	});
	test('Should retain live notifications received during reconnect recovery', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const notificationsStore = useNotificationsStore();
		const current = notification(1);
		const missed = notification(2);
		const live = notification(3);
		const endpoint = NotificationPaths.getAllNotificationsEndpoint();
		mock.onGet(endpoint).reply(200, generateResultDTO([current]));
		await subscribeSpyTo(notificationsStore.setup()).onComplete();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.resetHandlers();
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([]));
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(endpoint).replyOnce(() => held.promise);
		const hub = hubConnections.get('notifications')!;

		// Act
		hub.reconnected?.();
		await flushPromises();
		hub.handlers.get(MessageTypes.Notification)?.(live);
		held.resolve([200, generateResultDTO([current, missed])]);
		await flushPromises();

		// Assert
		expect(notificationsStore.getVisibleNotifications).toEqual([current, missed, live]);
		await signalrStore.resetSession();
	});

	test('Should retain notification history after a failed reconnect fetch and recover on the next reconnect', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const notificationsStore = useNotificationsStore();
		const current = notification(1);
		const missed = notification(2);
		const endpoint = NotificationPaths.getAllNotificationsEndpoint();
		mock.onGet(endpoint).reply(200, generateResultDTO([current]));
		await subscribeSpyTo(notificationsStore.setup()).onComplete();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.onGet(endpoint).reply(500, generateFailedResultDTO({ statusCode: 500 }));
		mock.resetHistory();

		// Act
		const hub = hubConnections.get('notifications')!;
		hub.reconnected?.();
		await flushPromises();

		// Assert
		expect(notificationsStore.getVisibleNotifications).toEqual([current]);
		expect(mock.history.get.filter((request) => request.url === endpoint)).toHaveLength(1);
		mock.onGet(endpoint).reply(200, generateResultDTO([current, missed]));
		hub.reconnected?.();
		await flushPromises();
		expect(notificationsStore.getVisibleNotifications).toEqual([current, missed]);
		expect(mock.history.get.filter((request) => request.url === endpoint)).toHaveLength(2);
		await signalrStore.resetSession();
	});
	test('Should cancel pending notification recovery during session teardown', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const notificationsStore = useNotificationsStore();
		const current = notification(1);
		const endpoint = NotificationPaths.getAllNotificationsEndpoint();
		mock.onGet(endpoint).reply(200, generateResultDTO([current]));
		await subscribeSpyTo(notificationsStore.setup()).onComplete();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.resetHandlers();
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([]));
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(endpoint).replyOnce(() => held.promise);
		const hub = hubConnections.get('notifications')!;

		// Act
		hub.reconnected?.();
		await flushPromises();
		const recoveryRequest = mock.history.get.filter((request) => request.url === endpoint).at(-1)!;
		await signalrStore.resetSession();
		notificationsStore.$reset();
		held.resolve([200, generateResultDTO([notification(2)])]);
		await flushPromises();

		// Assert
		expect(recoveryRequest.signal?.aborted).toBe(true);
		expect(notificationsStore.getNotifications).toEqual([]);
	});

	test('Should restore the download queue on reconnect and ignore a replaced connection callback', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const downloadStore = useDownloadStore();
		const initial = downloadQueue(DownloadStatus.Downloading);
		mock.onGet('/api/Download').reply(200, generateResultDTO({ downloads: initial, patchSequenceByServer: {} }));
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		await subscribeSpyTo(downloadStore.setup()).onComplete();
		const measured = vi.spyOn(useNuxtApp().$telemetry, 'performanceMeasured').mockClear();
		const oldDownloadHub = hubConnections.get('download')!;
		mock.onGet('/api/Download').reply(200, generateResultDTO({ downloads: downloadQueue(DownloadStatus.Paused), patchSequenceByServer: {} }));
		mock.resetHistory();

		// Act
		oldDownloadHub.reconnecting?.();
		oldDownloadHub.reconnected?.();
		await flushPromises();

		// Assert
		expect(measured.mock.calls).toEqual([
			['download_reconnect', 'Succeeded', expect.any(Number)],
			['reconnect_snapshot', 'Succeeded', expect.any(Number), 0],
		]);
		expect(downloadStore.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Paused);
		expect(mock.history.get.filter((request) => request.url === '/api/Download')).toHaveLength(1);
		await signalrStore.resetSession();
		for (const name of hubConnections.keys()) hubConnections.set(name, createHub());
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.resetHistory();
		oldDownloadHub.reconnecting?.();
		oldDownloadHub.reconnected?.();
		await flushPromises();
		expect(measured).toHaveBeenCalledTimes(2);
		expect(mock.history.get.filter((request) => request.url === '/api/Download')).toHaveLength(0);
		expect(downloadStore.serverDownloads[0]!.downloads[0]!.status).toBe(DownloadStatus.Paused);
		await signalrStore.resetSession();
	});

	test('Should cancel an old reconnect lookup and reject its retained event handler after session teardown', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const downloadStore = useDownloadStore();
		mock.onGet('/api/Download').reply(200, generateResultDTO({ downloads: downloadQueue(DownloadStatus.Queued), patchSequenceByServer: {} }));
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		await subscribeSpyTo(downloadStore.setup()).onComplete();
		const oldHub = hubConnections.get('download')!;
		const oldPatchHandler = oldHub.handlers.get(MessageTypes.DownloadPatch)!;
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet('/api/Download').replyOnce(() => held.promise);
		oldHub.reconnected?.();
		await flushPromises();
		const oldSignal = mock.history.get.at(-1)!.signal;

		// Act
		await signalrStore.resetSession();
		downloadStore.$reset();
		for (const name of hubConnections.keys()) hubConnections.set(name, createHub());
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.onGet('/api/Download').reply(200, generateResultDTO({ downloads: downloadQueue(DownloadStatus.Paused), patchSequenceByServer: {} }));
		await subscribeSpyTo(downloadStore.fetchDownloadList()).onComplete();
		oldPatchHandler([7, 999, [], ['current']]);
		held.resolve([200, generateResultDTO({ downloads: [], patchSequenceByServer: {} })]);
		await flushPromises();

		// Assert
		expect(oldSignal?.aborted).toBe(true);
		expect(downloadStore.serverDownloads[0]!.downloads.map(({ id, status }) => ({ id, status }))).toEqual([
			{ id: 'current', status: DownloadStatus.Paused },
		]);
		expect(downloadStore.latestPatchSequenceByServer).toEqual({});
		await signalrStore.resetSession();
	});
	test('Should share one connection setup when setup is requested concurrently or repeatedly', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const downloadHub = hubConnections.get('download')!;
		let finishStart!: () => void;
		const starting = new Promise<void>((resolve) => {
			finishStart = resolve;
		});
		vi.mocked(downloadHub.start).mockImplementation(async () => {
			await starting;
			downloadHub.state = HubConnectionState.Connected;
		});

		// Act
		const first = subscribeSpyTo(signalrStore.setup());
		const second = subscribeSpyTo(signalrStore.setup());
		await flushPromises();
		finishStart();
		await Promise.all([first.onComplete(), second.onComplete()]);
		await subscribeSpyTo(signalrStore.setup()).onComplete();

		// Assert
		expect(first.getLastValue()?.isSuccess).toBe(true);
		expect(second.getLastValue()?.isSuccess).toBe(true);
		for (const hub of hubConnections.values()) {
			expect(hub.start).toHaveBeenCalledTimes(1);
			expect(hub.stop).not.toHaveBeenCalled();
			expect(hub.state).toBe(HubConnectionState.Connected);
		}
	});

	test('Should stop old hubs and deliver only new session events after reset and setup', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const notificationsStore = useNotificationsStore();
		await subscribeSpyTo(notificationsStore.setup()).onComplete();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		mock.resetHistory();
		const oldHubs = [...hubConnections.values()];
		const oldLogHub = hubConnections.get('logs')!;
		const oldNotificationHub = hubConnections.get('notifications')!;
		const oldEvents = subscribeSpyTo(signalrStore.getLogEvents());
		const event = { sequence: 1, timestamp: '2026-10-18T10:00:00Z', level: LogSeverity.Information, message: 'New session log' };
		const currentNotification = notification(3);

		// Act
		await signalrStore.resetSession();
		for (const name of hubConnections.keys()) {
			hubConnections.set(name, createHub());
		}
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		const currentEvents = subscribeSpyTo(signalrStore.getLogEvents());
		oldLogHub.handlers.get('LogEvent')?.(event);
		hubConnections.get('logs')!.handlers.get('LogEvent')?.(event);
		hubConnections.get('notifications')!.handlers.get(MessageTypes.Notification)?.(currentNotification);
		oldNotificationHub.reconnected?.();
		await flushPromises();

		// Assert
		expect(oldEvents.receivedComplete()).toBe(true);
		expect(oldEvents.getValues()).toEqual([]);
		expect(currentEvents.getValues()).toEqual([event]);
		expect(mock.history.get.filter((request) => request.url === PlexLibraryPaths.getLibrarySyncStatusEndpoint())).toHaveLength(0);
		expect(notificationsStore.getVisibleNotifications).toEqual([currentNotification]);
		expect(mock.history.get.filter((request) => request.url === NotificationPaths.getAllNotificationsEndpoint())).toHaveLength(0);
		for (const hub of oldHubs) {
			expect(hub.stop).toHaveBeenCalledTimes(1);
			expect(hub.state).toBe(HubConnectionState.Disconnected);
			expect(hub.handlers.size).toBe(0);
		}
		await signalrStore.resetSession();
	});

	test('Should stop a pending setup before creating connections for the next session', async () => {
		// Arrange
		const signalrStore = useSignalrStore();
		const oldHubs = [...hubConnections.values()];
		const downloadHub = hubConnections.get('download')!;
		let finishStart!: () => void;
		const starting = new Promise<void>((resolve) => {
			finishStart = resolve;
		});
		vi.mocked(downloadHub.start).mockImplementation(async () => {
			await starting;
			downloadHub.state = HubConnectionState.Connected;
		});
		const first = subscribeSpyTo(signalrStore.setup());
		await flushPromises();

		// Act
		const reset = signalrStore.resetSession();
		for (const name of hubConnections.keys()) {
			hubConnections.set(name, createHub());
		}
		const next = subscribeSpyTo(signalrStore.setup());
		finishStart();
		await Promise.all([first.onComplete(), reset, next.onComplete()]);

		// Assert
		expect(next.getLastValue()?.isSuccess).toBe(true);
		expect(oldHubs.map((hub) => hub.state)).toEqual(oldHubs.map(() => HubConnectionState.Disconnected));
		expect([...hubConnections.values()].map((hub) => hub.state)).toEqual(oldHubs.map(() => HubConnectionState.Connected));
		await signalrStore.resetSession();
	});
	test.each(['logs', 'download'] as const)('Should retry failed %s hub teardown before starting another session', async (hubName) => {
		// Arrange
		const signalrStore = useSignalrStore();
		await subscribeSpyTo(signalrStore.setup()).onComplete();
		const oldHub = hubConnections.get(hubName)!;
		vi.mocked(oldHub.stop).mockRejectedValueOnce(new Error('Hub stop failed'));

		// Act
		await expect(signalrStore.resetSession()).rejects.toThrow('Hub stop failed');
		for (const name of hubConnections.keys()) {
			hubConnections.set(name, createHub());
		}
		const result = subscribeSpyTo(signalrStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getLastValue()?.isSuccess).toBe(true);
		expect(oldHub.stop).toHaveBeenCalledTimes(2);
		expect(oldHub.state).toBe(HubConnectionState.Disconnected);
		expect(oldHub.handlers.size).toBe(0);
		await signalrStore.resetSession();
	});
});

function createHub(state = HubConnectionState.Disconnected): MockHub {
	const hub: MockHub = {
		state,
		handlers: new Map<string, (data: unknown) => void>(),
		on: vi.fn((event, callback) => { hub.handlers.set(event, callback); }),
		off: vi.fn((event) => { hub.handlers.delete(event); }),
		onreconnecting: (callback) => { hub.reconnecting = callback; },
		onreconnected: (callback) => {
			hub.reconnected = callback;
		},
		start: vi.fn(async () => { hub.state = HubConnectionState.Connected; }),
		stop: vi.fn(async () => { hub.state = HubConnectionState.Disconnected; }),
	};

	return hub;
}

function downloadQueue(status: DownloadStatus): ServerDownloadProgressDTO[] {
	return [{ id: 7, downloadableTasksCount: 1, downloads: [{
		id: 'current', title: 'Current movie', status, mediaType: PlexMediaType.Movie, children: [], percentage: 0,
		dataReceived: 0, dataTotal: 100, downloadSpeed: 0, timeRemaining: 0,
	}] }];
}

function notification(id: number): NotificationDTO {
	return {
		id, level: NotificationLevel.Information, createdAt: '2026-11-05T00:00:00Z', message: `Notification ${id}`, hidden: false,
	};
}
