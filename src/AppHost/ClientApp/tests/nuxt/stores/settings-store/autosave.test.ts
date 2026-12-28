import { describe, beforeAll, beforeEach, afterEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateResultDTO, generateSettingsModel } from '@mock';
import { SettingsPaths } from '@api-urls';
import { useBackgroundJobsStore, useSettingsStore } from '@store';

describe('SettingsStore autosave regressions', () => {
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
	});

	test('saves independent privacy modes and reproduces neutral aliases in a fresh client', async () => {
		const store = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		settings.debugSettings.maskAccountNames = true;
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		await subscribeSpyTo(store.setup()).onComplete();
		expect(store.getNameMode('account')).toBe('masked');
		store.setNameMode('library', 'alias');
		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toHaveLength(1);
		const saved = JSON.parse(mock.history.put[0]!.data);
		expect(saved.debugSettings).toMatchObject({
			maskAccountNames: true, aliasAccountNames: false, maskServerNames: false,
			aliasServerNames: false, maskLibraryNames: true, aliasLibraryNames: true,
		});
		const aliases = Array.from({ length: 1100 }, (_, i) => store.displayName('library', i + 1, 'Secret'));
		expect(new Set(aliases).size).toBe(aliases.length);
		expect(aliases.every((label) => /^[A-Za-z ]+$/.test(label) && !label.includes('Secret'))).toBe(true);
		setActivePinia(createPinia());
		const other = useSettingsStore();
		other.setSettingsState(saved);
		expect(other.displayName('library', 1049, 'Renamed')).toBe(aliases[1048]);
		expect(other.displayName('library', null, 'Secret')).toBe('**MASKED**');
	});

	test('refreshes changed backend settings on reconnect without writing them back', async () => {
		const store = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).reply(200, generateResultDTO(settings));
		await subscribeSpyTo(store.setup()).onComplete();
		const changed = { ...settings, generalSettings: { ...settings.generalSettings, firstTimeSetup: !settings.generalSettings.firstTimeSetup } };
		mock.onGet(path).reply(200, generateResultDTO(changed));
		await subscribeSpyTo(useBackgroundJobsStore().reconcileAfterReconnect()).onComplete();
		await vi.advanceTimersByTimeAsync(600);
		expect(store.generalSettings.firstTimeSetup).toBe(changed.generalSettings.firstTimeSetup);
		expect(mock.history.put).toHaveLength(0);
	});

	test.each([false, true])('uses the newer settings read without replaying older remote changes (newer first: %s)', async (newerFirst) => {
		const store = useSettingsStore();
		const initial = generateSettingsModel({ config: initialConfig });
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(200, generateResultDTO(initial));
		await subscribeSpyTo(store.setup()).onComplete();
		const older = Promise.withResolvers<[number, unknown]>();
		const newer = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).replyOnce(() => older.promise).onGet(path).replyOnce(() => newer.promise);
		const changes = subscribeSpyTo(store.getMediaQuerySettingsChanged());
		const first = subscribeSpyTo(store.refreshSettings());
		const second = subscribeSpyTo(store.refreshSettings());
		const oldSettings = generateSettingsModel({ config: initialConfig });
		oldSettings.generalSettings.hideMediaFromOwnedServers = true;
		if (newerFirst) {
			newer.resolve([200, generateResultDTO(initial)]);
			await second.onComplete();
		}
		older.resolve([200, generateResultDTO(oldSettings)]);
		await first.onComplete();
		if (!newerFirst) {
			expect(store.generalSettings.hideMediaFromOwnedServers).toBe(true);
			newer.resolve([200, generateResultDTO(initial)]);
			await second.onComplete();
		}
		await vi.advanceTimersByTimeAsync(600);
		expect(store.generalSettings.hideMediaFromOwnedServers).toBe(false);
		expect(changes.getValues()).toHaveLength(newerFirst ? 0 : 2);
		expect(mock.history.put).toHaveLength(0);
		changes.unsubscribe();
	});

	test.each([0, 600])('preserves local edits when a reconnect snapshot arrives after %i ms', async (delay) => {
		const store = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		const server = { machineIdentifier: 'original', plexServerName: 'Old', allowStreamDownloader: false };
		settings.serverSettings.data = [server];
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await subscribeSpyTo(store.setup()).onComplete();
		const response = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).replyOnce(() => response.promise);
		const refresh = subscribeSpyTo(store.refreshSettings());
		store.generalSettings.disableAnimatedBackground = false;
		store.updateAllowStreamDownloader('original', true);
		await vi.advanceTimersByTimeAsync(delay);
		const remote = generateSettingsModel({ config: initialConfig });
		remote.generalSettings.hideMediaFromOwnedServers = true;
		remote.serverSettings.data = [{ ...server, machineIdentifier: 'new' }, { ...server, plexServerName: 'Renamed' }];
		response.resolve([200, generateResultDTO(remote)]);
		await refresh.onComplete();
		await vi.advanceTimersByTimeAsync(600);

		expect(store.generalSettings).toEqual({ ...remote.generalSettings, disableAnimatedBackground: false });
		expect(store.serverSettings.data).toEqual([remote.serverSettings.data[0], { ...server, plexServerName: 'Renamed', allowStreamDownloader: true }]);
		expect(mock.history.put).toHaveLength(1);
		const saved = JSON.parse(mock.history.put[0]!.data);
		expect(saved.generalSettings.disableAnimatedBackground).toBe(false);
		expect(saved.serverSettings.data.at(-1).allowStreamDownloader).toBe(true);
		if (delay === 0) expect(saved.generalSettings.hideMediaFromOwnedServers).toBe(true);

		mock.onGet(path).replyOnce(200, generateResultDTO(remote));
		await subscribeSpyTo(store.refreshSettings()).onComplete();
		expect(store.generalSettings.disableAnimatedBackground).toBe(true);
		expect(store.getServerSettings('original')?.allowStreamDownloader).toBe(false);
	});

	test('keeps edits during an in-flight save without pinning fields changed only by the backend', async () => {
		const store = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(200, generateResultDTO(settings));
		const save = Promise.withResolvers<[number, unknown]>();
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).replyOnce(() => save.promise);
		await subscribeSpyTo(store.setup()).onComplete();
		store.generalSettings.disableAnimatedBackground = false;
		await vi.advanceTimersByTimeAsync(500);
		const remote = generateSettingsModel({ config: initialConfig });
		remote.generalSettings.hideMediaFromOwnedServers = true;
		mock.onGet(path).replyOnce(200, generateResultDTO(remote));
		await subscribeSpyTo(store.refreshSettings()).onComplete();
		expect(store.generalSettings.disableAnimatedBackground).toBe(false);
		expect(store.generalSettings.hideMediaFromOwnedServers).toBe(true);

		save.resolve([200, generateResultDTO(JSON.parse(mock.history.put[0]!.data))]);
		await vi.advanceTimersByTimeAsync(600);
		mock.onGet(path).replyOnce(200, generateResultDTO(settings));
		await subscribeSpyTo(store.refreshSettings()).onComplete();
		expect(store.generalSettings).toEqual(settings.generalSettings);
		expect(mock.history.put).toHaveLength(1);
	});

	test('Should only send one autosave request after setup is called twice', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await subscribeSpyTo(settingsStore.setup()).onComplete();
		await subscribeSpyTo(settingsStore.setup()).onComplete();

		// Act
		settingsStore.generalSettings.firstTimeSetup = !settingsStore.generalSettings.firstTimeSetup;
		await vi.advanceTimersByTimeAsync(600);

		// Assert
		expect(mock.history.put.filter((request) => request.url === SettingsPaths.updateUserSettingsEndpoint())).toHaveLength(1);
		expect(JSON.parse(mock.history.put[0]!.data).generalSettings.firstTimeSetup).toBe(!settings.generalSettings.firstTimeSetup);
		expect(settingsStore.generalSettings.firstTimeSetup).toBe(!settings.generalSettings.firstTimeSetup);
	});

	test.each(['schedule', 'stream'])('Should save a missing server starting with the %s preference without replacing other settings', async (first) => {
		// Arrange
		const settingsStore = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		const existing = { machineIdentifier: 'other', plexServerName: 'Archive', allowStreamDownloader: true };
		const downloadSchedule = { enabled: false, useReaparrTime: false, days: { Monday: { '09:00': 768 } } };
		settings.serverSettings.data.push(existing);
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		await subscribeSpyTo(settingsStore.setup()).onComplete();

		// Act
		if (first === 'schedule') await subscribeSpyTo(settingsStore.saveServerDownloadSchedule('new', downloadSchedule)).onComplete();
		else settingsStore.updateAllowStreamDownloader('new', true);
		await vi.advanceTimersByTimeAsync(600);
		if (first === 'schedule') settingsStore.updateAllowStreamDownloader('new', true);
		else await subscribeSpyTo(settingsStore.saveServerDownloadSchedule('new', downloadSchedule)).onComplete();
		await vi.advanceTimersByTimeAsync(600);
		settingsStore.updateAllowStreamDownloader('other', false);
		await vi.advanceTimersByTimeAsync(600);

		// Assert
		const added = { machineIdentifier: 'new', plexServerName: '', allowStreamDownloader: true };
		expect(mock.history.put.map((request) => JSON.parse(request.data).serverSettings.data)).toEqual([
			[existing, first === 'schedule' ? { ...added, allowStreamDownloader: false, downloadSchedule } : added],
			[existing, { ...added, downloadSchedule }],
			[{ ...existing, allowStreamDownloader: false }, { ...added, downloadSchedule }],
		]);
	});

	test('Should keep autosave working after reset', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await subscribeSpyTo(settingsStore.setup()).onComplete();
		settingsStore.$reset();

		// Act
		settingsStore.generalSettings.firstTimeSetup = false;
		await vi.advanceTimersByTimeAsync(600);

		// Assert
		expect(mock.history.put.filter((request) => request.url === SettingsPaths.updateUserSettingsEndpoint())).toHaveLength(1);
		expect(JSON.parse(mock.history.put[0]!.data).generalSettings.firstTimeSetup).toBe(false);
		expect(settingsStore.generalSettings.firstTimeSetup).toBe(false);
	});

	test('Should restore autosave after reset and setup are run again', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		const settings = generateSettingsModel({ config: initialConfig });
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await subscribeSpyTo(settingsStore.setup()).onComplete();
		settingsStore.$reset();
		await subscribeSpyTo(settingsStore.setup()).onComplete();

		// Act
		settingsStore.generalSettings.firstTimeSetup = !settingsStore.generalSettings.firstTimeSetup;
		await vi.advanceTimersByTimeAsync(600);

		// Assert
		expect(mock.history.put.filter((request) => request.url === SettingsPaths.updateUserSettingsEndpoint())).toHaveLength(1);
		expect(JSON.parse(mock.history.put[0]!.data).generalSettings.firstTimeSetup).toBe(!settings.generalSettings.firstTimeSetup);
		expect(settingsStore.generalSettings.firstTimeSetup).toBe(!settings.generalSettings.firstTimeSetup);
	});
});
