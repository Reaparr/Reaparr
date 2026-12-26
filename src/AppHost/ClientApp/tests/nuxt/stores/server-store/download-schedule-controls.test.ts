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

	test('Should refresh at schedule transitions, reschedule and stop timers on reset', async () => {
		// Arrange
		vi.useFakeTimers({ now: new Date('2026-12-27T00:00:00.000Z') });
		const server = generatePlexServers({ config: { seed: 77911, plexServerCount: 1 } })[0]!;
		server.downloadScheduleStatus = {
			timeZone: 'America/New_York',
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
