import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { flushPromises } from '@vue/test-utils';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useServerStore } from '@store';

describe('ServerStore download schedule controls', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		vi.useRealTimers();
		vi.restoreAllMocks();
	});

	afterEach(() => {
		vi.useRealTimers();
		mock.restore();
	});

	test('Should preserve the pause request failure when refresh also fails', async () => {
		const server = generatePlexServers({ config: { seed: 77912, plexServerCount: 1 } })[0]!;
		const failure = generateFailedResultDTO({ statusCode: 500 });
		mock.onPut(PlexServerPaths.pausePlexServerDownloadsEndpoint(server.id)).reply(500, failure);
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).networkError();

		const result = subscribeSpyTo(useServerStore().setServerPaused(server.id, true));
		await result.onComplete();

		expect(result.getLastValue()).toMatchObject(failure);
		expect(result.getLastValue()).not.toHaveProperty('refreshFailed');
	});

	test('Should propagate a failed refresh after a successful resume request', async () => {
		const server = generatePlexServers({ config: { seed: 77911, plexServerCount: 1 } })[0]!;
		mock.onPut(PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id)).reply(200, generateResultDTO(null));
		const failure = generateFailedResultDTO({ statusCode: 503 });
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(503, failure);

		const result = subscribeSpyTo(useServerStore().setServerPaused(server.id, false));
		await result.onComplete();

		expect(result.getLastValue()).toMatchObject({ ...failure, refreshFailed: true });
	});

	test('Should refresh the latest server state after a failed pause response', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77910, plexServerCount: 1 } })[0]!;
		server.isDownloadsPausedByUser = false;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([server]));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		const failure = generateFailedResultDTO({ statusCode: 500 });
		const refreshed = {
			...server,
			isDownloadsPausedByUser: true,
			downloadScheduleStatus: {
				timeZone: 'UTC',
				isAllowed: false,
				nextChangeAt: null,
			},
		};
		mock.onPut(PlexServerPaths.pausePlexServerDownloadsEndpoint(server.id)).reply(200, failure);
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(200, generateResultDTO(refreshed));

		// Act
		const result = subscribeSpyTo(store.setServerPaused(server.id, true));
		await result.onComplete();

		// Assert: even a reported failure refreshes authoritative server state.
		expect(result.getLastValue()).toMatchObject({ isSuccess: false, statusCode: 500 });
		expect(mock.history.get.map((request) => request.url)).toContain(
			PlexServerPaths.getPlexServerByIdEndpoint(server.id),
		);
		expect(store.getServer(server.id)?.isDownloadsPausedByUser).toBe(true);
	});

	test('Should refresh 17 simultaneous transitions with one list and keep the next custom transition independent', async () => {
		// Arrange
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00Z') });
		const servers = generatePlexServers({ config: { seed: 77912, plexServerCount: 18 } });
		const custom = servers[17]!;
		for (const server of servers) {
			server.downloadScheduleStatus = {
				isCustom: server === custom, usesFallbackTimeZone: false, isAllowed: true,
				timeZone: server === custom ? 'Asia/Kathmandu' : 'UTC',
				nextChangeAt: server === custom ? '2026-12-27T00:15:00Z' : '2026-12-27T00:01:00Z',
			};
		}
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		const detail = PlexServerPaths.getPlexServerByIdEndpoint(custom.id);
		const paused = servers.map((server) => {
			if (server === custom) return server;
			return { ...server, downloadScheduleStatus: { ...server.downloadScheduleStatus!, isAllowed: false, nextChangeAt: null } };
		});
		mock.onGet(list).replyOnce(200, generateResultDTO(servers)).onGet(list).replyOnce(200, generateResultDTO(paused));
		mock.onGet(detail).replyOnce(200, generateResultDTO({
			...custom, downloadScheduleStatus: { ...custom.downloadScheduleStatus!, isAllowed: false, nextChangeAt: null },
		}));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		mock.resetHistory();

		// Act
		await vi.advanceTimersByTimeAsync(60_000);
		await flushPromises();

		// Assert
		expect(mock.history.get.map((request) => request.url)).toEqual([list]);
		expect(store.servers.filter((server) => server.downloadScheduleStatus?.isAllowed).map((server) => server.id)).toEqual([custom.id]);
		await vi.advanceTimersByTimeAsync(14 * 60_000);
		await flushPromises();
		expect(mock.history.get.map((request) => request.url)).toEqual([list, detail]);
		expect(store.getServer(custom.id)?.downloadScheduleStatus?.isAllowed).toBe(false);
		store.$reset();
	});

	test('Should not lose an overdue transition when another server refreshes before the timer runs', async () => {
		// Arrange
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00Z') });
		const servers = generatePlexServers({ config: { seed: 77915, plexServerCount: 2 } });
		const due = servers[0]!;
		const other = servers[1]!;
		due.downloadScheduleStatus = {
			isCustom: true, usesFallbackTimeZone: false, isAllowed: false, timeZone: 'UTC', nextChangeAt: '2026-12-27T00:01:00Z',
		};
		const detail = PlexServerPaths.getPlexServerByIdEndpoint(due.id);
		const otherDetail = PlexServerPaths.getPlexServerByIdEndpoint(other.id);
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(200, generateResultDTO(servers));
		mock.onGet(otherDetail).replyOnce(200, generateResultDTO(other));
		mock.onGet(detail).replyOnce(200, generateResultDTO({
			...due, downloadScheduleStatus: { ...due.downloadScheduleStatus, isAllowed: true, nextChangeAt: null },
		}));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		mock.resetHistory();

		// Act: a suspended tab wakes and processes the unrelated request before its timer.
		vi.setSystemTime(new Date('2026-12-27T00:02:00Z'));
		await subscribeSpyTo(store.refreshPlexServer(other.id)).onComplete();
		await vi.advanceTimersByTimeAsync(1);
		await flushPromises();

		// Assert
		expect(mock.history.get.map((request) => request.url)).toEqual([otherDetail, detail]);
		expect(store.getServer(due.id)?.downloadScheduleStatus?.isAllowed).toBe(true);
		store.$reset();
	});

	test.each([true, false])('Should retain both the schedule transition and confirmed ownership when the write finishes first: %s', async (writeFirst) => {
		// Arrange
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00Z') });
		const server = generatePlexServers({ config: { seed: 77916, plexServerCount: 1 } })[0]!;
		server.downloadScheduleStatus = {
			isCustom: false, usesFallbackTimeZone: false, isAllowed: true, timeZone: 'UTC', nextChangeAt: '2026-12-27T00:01:00Z',
		};
		const read = Promise.withResolvers<[number, unknown]>();
		const write = Promise.withResolvers<[number, unknown]>();
		const detail = PlexServerPaths.getPlexServerByIdEndpoint(server.id);
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(200, generateResultDTO([server]));
		mock.onGet(detail).replyOnce(() => read.promise);
		mock.onPut(PlexServerPaths.setServerOwnedEndpoint(server.id)).replyOnce(() => write.promise);
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		const owned = { ...server, owned: !server.owned };
		const paused = {
			...server, isDownloadsPausedByUser: true,
			downloadScheduleStatus: { ...server.downloadScheduleStatus, isAllowed: false, nextChangeAt: null },
		};

		// Act: neither response includes the other request's changes.
		const save = subscribeSpyTo(store.setServerOwned(server.id, owned.owned));
		await vi.advanceTimersByTimeAsync(60_000);
		expect(mock.history.get.filter((request) => request.url === detail)).toHaveLength(1);
		if (writeFirst) {
			write.resolve([200, generateResultDTO(owned)]);
			await save.onComplete();
			read.resolve([200, generateResultDTO(paused)]);
		} else {
			read.resolve([200, generateResultDTO(paused)]);
			await flushPromises();
			write.resolve([200, generateResultDTO(owned)]);
		}
		await save.onComplete();
		await flushPromises();

		// Assert: the next fresh read may legitimately change ownership again.
		expect(store.getServer(server.id)).toEqual({ ...paused, owned: owned.owned });
		mock.onGet(detail).replyOnce(200, generateResultDTO(paused));
		await subscribeSpyTo(store.refreshPlexServer(server.id)).onComplete();
		expect(store.getServer(server.id)).toEqual(paused);
		store.$reset();
	});

	test('Should not undo a manual pause when an older transition snapshot arrives late', async () => {
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00Z') });
		const servers = generatePlexServers({ config: { seed: 77913, plexServerCount: 2 } });
		for (const server of servers) {
			server.isDownloadsPausedByUser = false;
			server.downloadScheduleStatus = {
				isCustom: false, usesFallbackTimeZone: false, isAllowed: false, timeZone: 'UTC', nextChangeAt: '2026-12-27T00:01:00Z',
			};
		}
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		const pending = Promise.withResolvers<[number, unknown]>();
		mock.onGet(list).replyOnce(200, generateResultDTO(servers)).onGet(list).replyOnce(() => pending.promise);
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		const opened = servers.map((server) => ({
			...server, downloadScheduleStatus: { ...server.downloadScheduleStatus!, isAllowed: true, nextChangeAt: null },
		}));
		const target = opened[0]!;
		mock.onPut(PlexServerPaths.pausePlexServerDownloadsEndpoint(target.id)).replyOnce(200, generateResultDTO({}));
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(target.id)).replyOnce(200, generateResultDTO({ ...target, isDownloadsPausedByUser: true }));

		await vi.advanceTimersByTimeAsync(60_000);
		expect(mock.history.get.filter((request) => request.url === list)).toHaveLength(2);
		await subscribeSpyTo(store.setServerPaused(target.id, true)).onComplete();
		pending.resolve([200, generateResultDTO(opened)]);
		await flushPromises();

		expect(store.getServer(target.id)?.isDownloadsPausedByUser).toBe(true);
		expect(store.getServer(opened[1]!.id)?.downloadScheduleStatus?.isAllowed).toBe(true);
		store.$reset();
	});

	test('Should ignore an old single-server transition after a newer list or a session reset', async () => {
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00Z') });
		const server = generatePlexServers({ config: { seed: 77914, plexServerCount: 1 } })[0]!;
		server.downloadScheduleStatus = {
			isCustom: true, usesFallbackTimeZone: false, isAllowed: true, timeZone: 'UTC', nextChangeAt: '2026-12-27T00:01:00Z',
		};
		const pending = Promise.withResolvers<[number, unknown]>();
		const list = PlexServerPaths.getAllPlexServersEndpoint();
		const detail = PlexServerPaths.getPlexServerByIdEndpoint(server.id);
		mock.onGet(list).replyOnce(200, generateResultDTO([server]));
		mock.onGet(detail).replyOnce(() => pending.promise);
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		await vi.advanceTimersByTimeAsync(60_000);
		expect(mock.history.get.filter((request) => request.url === detail)).toHaveLength(1);
		mock.onGet(list).replyOnce(200, generateResultDTO([{ ...server, downloadScheduleStatus: null }]));
		await subscribeSpyTo(store.refreshPlexServers()).onComplete();
		pending.resolve([200, generateResultDTO({ ...server, downloadScheduleStatus: { ...server.downloadScheduleStatus, isAllowed: false } })]);
		await flushPromises();
		expect(store.getServer(server.id)?.downloadScheduleStatus).toBeNull();

		const beforeReset = Promise.withResolvers<[number, unknown]>();
		mock.onGet(detail).replyOnce(() => beforeReset.promise);
		const old = subscribeSpyTo(store.refreshPlexServer(server.id));
		store.$reset();
		mock.onGet(list).replyOnce(200, generateResultDTO([{ ...server, name: 'New session', downloadScheduleStatus: null }]));
		await subscribeSpyTo(store.setup()).onComplete();
		beforeReset.resolve([200, generateResultDTO(server)]);
		await old.onComplete();
		expect(store.getServer(server.id)?.name).toBe('New session');
		store.$reset();
	});

	test('Should refresh at schedule transitions, reschedule and stop timers on reset', async () => {
		// Arrange
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00.000Z') });
		const server = generatePlexServers({ config: { seed: 77911, plexServerCount: 1 } })[0]!;
		server.downloadScheduleStatus = {
			timeZone: 'America/New_York',
			isCustom: true,
			usesFallbackTimeZone: false,
			isAllowed: true,
			nextChangeAt: '2026-12-27T00:01:00.000Z',
		};
		const refreshed = {
			...server,
			downloadScheduleStatus: {
				timeZone: 'America/New_York',
				isAllowed: false,
				nextChangeAt: '2026-12-27T00:03:00.000Z',
			},
		};
		const getByIdPath = PlexServerPaths.getPlexServerByIdEndpoint(server.id);
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).replyOnce(200, generateResultDTO([server]));
		mock.onGet(getByIdPath).replyOnce(200, generateResultDTO(refreshed));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		expect(mock.history.get.filter((request) => request.url === getByIdPath)).toHaveLength(0);

		// Act: crossing the next transition refreshes authoritative schedule status.
		await vi.advanceTimersByTimeAsync(60_000);
		await flushPromises();

		// Assert
		expect(mock.history.get.filter((request) => request.url === getByIdPath)).toHaveLength(1);
		expect(store.getServer(server.id)?.downloadScheduleStatus?.isAllowed).toBe(false);

		// Act: reset clears the rescheduled transition timer.
		store.$reset();
		await vi.advanceTimersByTimeAsync(5 * 60_000);
		await flushPromises();

		// Assert
		expect(mock.history.get.filter((request) => request.url === getByIdPath)).toHaveLength(1);
	});
});
