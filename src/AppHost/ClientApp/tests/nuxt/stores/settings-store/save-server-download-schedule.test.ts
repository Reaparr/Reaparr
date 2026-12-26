import { describe, beforeAll, beforeEach, afterEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generateResultDTO, generateSettingsModel } from '@mock';
import { SettingsPaths } from '@api-urls';
import { useSettingsStore } from '@store';
import type { ServerDownloadSchedule, SettingsModelDTO } from '@dto';

describe('SettingsStore server download schedule saves', () => {
	let { mock } = baseVars();
	const { config: initialConfig } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		vi.useFakeTimers();
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	afterEach(() => {
		vi.useRealTimers();
		mock.restore();
	});

	const oldSchedule: ServerDownloadSchedule = {
		enabled: false,
		timeZone: 'Europe/Amsterdam',
		windows: [{ days: [1, 2, 3, 4, 5], fromMinute: 540, untilMinute: 1020 }],
	};

	const newSchedule: ServerDownloadSchedule = {
		enabled: true,
		timeZone: 'Europe/Paris',
		windows: [
			{ days: [1, 3, 5], fromMinute: 600, untilMinute: 1080 },
			{ days: [6, 7], fromMinute: 1320, untilMinute: 180 },
		],
	};

	function createSettings(): SettingsModelDTO {
		const settings = generateSettingsModel({ config: initialConfig });
		settings.serverSettings.data = [
			{
				machineIdentifier: 'server-1',
				plexServerName: 'Media',
				downloadSpeedLimit: 128,
				allowStreamDownloader: true,
				downloadSchedule: oldSchedule,
			},
			{
				machineIdentifier: 'server-2',
				plexServerName: 'Archive',
				downloadSpeedLimit: 64,
				allowStreamDownloader: false,
				downloadSchedule: {
					enabled: false,
					timeZone: null,
					windows: [],
				},
			},
		];
		return settings;
	}

	async function setupStore() {
		const store = useSettingsStore();
		const settings = createSettings();
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).replyOnce(200, generateResultDTO(settings));
		await subscribeSpyTo(store.setup()).onComplete();
		return { store, settings };
	}

	test('saves the schedule, preserves other settings and does not trigger a stale autosave', async () => {
		const path = SettingsPaths.updateUserSettingsEndpoint();
		mock.onPut(path).replyOnce((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		const { store, settings } = await setupStore();

		const save = subscribeSpyTo(store.saveServerDownloadSchedule('server-1', newSchedule));
		await save.onComplete();

		expect(save.getFirstValue()).toBe(true);
		expect(mock.history.put).toHaveLength(1);
		const submitted = JSON.parse(mock.history.put[0]!.data) as SettingsModelDTO;
		expect(submitted.serverSettings.data).toEqual([
			{ ...settings.serverSettings.data[0], downloadSchedule: newSchedule },
			settings.serverSettings.data[1],
		]);
		expect(submitted.dateTimeSettings).toEqual(settings.dateTimeSettings);
		expect(store.getServerSettings('server-1')?.downloadSchedule).toEqual(newSchedule);
		expect(store.getServerSettings('server-2')).toEqual(settings.serverSettings.data[1]);

		newSchedule.windows[0]!.fromMinute = 999;
		expect(store.getServerSettings('server-1')?.downloadSchedule?.windows[0]?.fromMinute).toBe(600);
		newSchedule.windows[0]!.fromMinute = 600;

		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toHaveLength(1);
	});

	test('keeps a failed draft out of store settings and refetched snapshots', async () => {
		const putPath = SettingsPaths.updateUserSettingsEndpoint();
		const getPath = SettingsPaths.getUserSettingsEndpoint();
		mock.onPut(putPath).replyOnce(500, generateFailedResultDTO());
		const { store, settings } = await setupStore();

		const save = subscribeSpyTo(store.saveServerDownloadSchedule('server-1', newSchedule));
		await save.onComplete();

		expect(save.getFirstValue()).toBe(false);
		expect(store.getServerSettings('server-1')?.downloadSchedule).toEqual(oldSchedule);
		expect(store.serverSettings.data).toEqual(settings.serverSettings.data);

		mock.onGet(getPath).replyOnce(200, generateResultDTO(settings));
		await subscribeSpyTo(store.refreshSettings()).onComplete();
		expect(store.getServerSettings('server-1')?.downloadSchedule).toEqual(oldSchedule);
		expect(mock.history.put).toHaveLength(1);
	});

	test('waits for an in-flight autosave before sending the schedule update', async () => {
		const putPath = SettingsPaths.updateUserSettingsEndpoint();
		const pendingAutosave = Promise.withResolvers<[number, unknown]>();
		mock.onPut(putPath).replyOnce(() => pendingAutosave.promise);
		const { store, settings } = await setupStore();

		store.generalSettings.disableAnimatedBackground = false;
		await vi.advanceTimersByTimeAsync(500);
		expect(mock.history.put).toHaveLength(1);
		const autosavePayload = JSON.parse(mock.history.put[0]!.data) as SettingsModelDTO;
		expect(autosavePayload.serverSettings.data[0]?.downloadSchedule).toEqual(oldSchedule);

		mock.onPut(putPath).replyOnce((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		const save = subscribeSpyTo(store.saveServerDownloadSchedule('server-1', newSchedule));
		await vi.advanceTimersByTimeAsync(0);
		expect(mock.history.put).toHaveLength(1);
		expect(save.getValues()).toEqual([]);

		pendingAutosave.resolve([200, generateResultDTO(autosavePayload)]);
		await save.onComplete();

		expect(save.getFirstValue()).toBe(true);
		expect(mock.history.put).toHaveLength(2);
		const saved = JSON.parse(mock.history.put[1]!.data) as SettingsModelDTO;
		expect(saved.serverSettings.data[0]?.downloadSchedule).toEqual(newSchedule);
		expect(saved.generalSettings.disableAnimatedBackground).toBe(false);
		expect(store.serverSettings.data).toEqual([
			{ ...settings.serverSettings.data[0], downloadSchedule: newSchedule },
			settings.serverSettings.data[1],
		]);
		expect(store.generalSettings.disableAnimatedBackground).toBe(false);
	});

	test('queues a debounced autosave behind an in-flight schedule save and includes the confirmed schedule', async () => {
		const putPath = SettingsPaths.updateUserSettingsEndpoint();
		const pendingSchedule = Promise.withResolvers<[number, unknown]>();
		mock.onPut(putPath).replyOnce(() => pendingSchedule.promise);
		const { store } = await setupStore();

		const save = subscribeSpyTo(store.saveServerDownloadSchedule('server-1', newSchedule));
		await vi.advanceTimersByTimeAsync(0);
		expect(mock.history.put).toHaveLength(1);
		const schedulePayload = JSON.parse(mock.history.put[0]!.data) as SettingsModelDTO;

		store.generalSettings.disableAnimatedBackground = false;
		await vi.advanceTimersByTimeAsync(500);
		expect(mock.history.put).toHaveLength(1);
		expect(save.getValues()).toEqual([]);

		mock.onPut(putPath).replyOnce((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		pendingSchedule.resolve([200, generateResultDTO(schedulePayload)]);
		await save.onComplete();
		await vi.advanceTimersByTimeAsync(600);

		expect(save.getFirstValue()).toBe(true);
		expect(mock.history.put).toHaveLength(2);
		const saved = JSON.parse(mock.history.put[1]!.data) as SettingsModelDTO;
		expect(saved.serverSettings.data[0]?.downloadSchedule).toEqual(newSchedule);
		expect(saved.generalSettings.disableAnimatedBackground).toBe(false);
		expect(store.getServerSettings('server-1')?.downloadSchedule).toEqual(newSchedule);
		expect(store.generalSettings.disableAnimatedBackground).toBe(false);
	});

	test('replays the confirmed schedule over a refresh snapshot that raced the save', async () => {
		const putPath = SettingsPaths.updateUserSettingsEndpoint();
		const getPath = SettingsPaths.getUserSettingsEndpoint();
		mock.onPut(putPath).replyOnce((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		const { store, settings } = await setupStore();

		const pendingRefresh = Promise.withResolvers<[number, unknown]>();
		mock.onGet(getPath).replyOnce(() => pendingRefresh.promise);
		const refresh = subscribeSpyTo(store.refreshSettings());
		const save = subscribeSpyTo(store.saveServerDownloadSchedule('server-1', newSchedule));
		await save.onComplete();
		expect(save.getFirstValue()).toBe(true);

		const remote = createSettings();
		remote.generalSettings.hideMediaFromOwnedServers = true;
		remote.serverSettings.data[0] = { ...remote.serverSettings.data[0]!, plexServerName: 'Remote Rename' };
		pendingRefresh.resolve([200, generateResultDTO(remote)]);
		await refresh.onComplete();

		expect(store.generalSettings.hideMediaFromOwnedServers).toBe(true);
		expect(store.getServerSettings('server-1')?.plexServerName).toBe('Remote Rename');
		expect(store.getServerSettings('server-1')?.downloadSchedule).toEqual(newSchedule);
		expect(store.getServerSettings('server-2')).toEqual(settings.serverSettings.data[1]);

		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toHaveLength(1);
	});
});
