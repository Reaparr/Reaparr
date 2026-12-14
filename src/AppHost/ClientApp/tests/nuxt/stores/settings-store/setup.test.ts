import { describe, beforeAll, beforeEach, afterEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { subscribeSpyTo, baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import { generateFailedResultDTO, generateResultDTO, generateSettingsModel } from '@mock';
import { StoreNames, type ISetupResult } from '@interfaces';
import { SettingsPaths } from '@api-urls';
import { useSettingsStore } from '@store';

describe('SettingsStore.setup()', () => {
	// eslint-disable-next-line prefer-const
	let { mock, config } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		vi.useFakeTimers();
	});

	afterEach(() => {
		vi.useRealTimers();
	});

	test('Should return success and complete when setup is run', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(generateSettingsModel({ config })));
		const setupResult: ISetupResult = {
			isSuccess: true,
			name: StoreNames.SettingsStore,
		};

		// Act

		const result = subscribeSpyTo(settingsStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
		expect(result.receivedComplete()).toEqual(true);
	});

	test('Should report failure when refreshing settings fails', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(500, generateFailedResultDTO());
		const setupResult: ISetupResult = {
			isSuccess: false,
			name: StoreNames.SettingsStore,
		};

		// Act
		const result = subscribeSpyTo(settingsStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
	});

	test('starts autosave when refresh recovers from a failed setup', async () => {
		const store = useSettingsStore();
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(500, generateFailedResultDTO());
		mock.onGet(path).reply(200, generateResultDTO(generateSettingsModel({ config })));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await subscribeSpyTo(store.setup()).onComplete();
		expect(store.hasLoadedSettings).toBe(false);
		await subscribeSpyTo(store.refreshSettings()).onComplete();
		expect(store.hasLoadedSettings).toBe(true);
		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toHaveLength(0);

		store.generalSettings.disableAnimatedBackground = false;
		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toHaveLength(1);
		expect(JSON.parse(mock.history.put[0]!.data).generalSettings.disableAnimatedBackground).toBe(false);
	});

	test('Should not initialize autosave when refreshing settings fails', async () => {
		// Arrange
		const settingsStore = useSettingsStore();
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(500, generateFailedResultDTO());
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(200, generateFailedResultDTO());
		await subscribeSpyTo(settingsStore.setup()).onComplete();

		// Act
		settingsStore.generalSettings.firstTimeSetup = false;
		await vi.advanceTimersByTimeAsync(600);

		// Assert
		expect(mock.history.put.filter((request) => request.url === SettingsPaths.updateUserSettingsEndpoint())).toHaveLength(0);
	});
});
