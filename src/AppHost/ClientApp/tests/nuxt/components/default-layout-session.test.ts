import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { useAuthenticationStore, useDialogStore, useGlobalStore, useSettingsStore } from '@store';
import { SettingsPaths } from '@api-urls';
import { generateFailedResultDTO, generateResultDTO, generateSettingsModel } from '@mock';
import { DialogType } from '@enums';
import DefaultLayout from '@/layouts/default.vue';

describe('Default layout session callbacks', () => {
	let { mock } = baseVars();
	let pinia: Pinia;
	let wrapper: { unmount: () => void } | undefined;
	const removeHooks: Array<() => void> = [];

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		removeHooks.splice(0).forEach((remove) => remove());
		vi.clearAllTimers();
		vi.useRealTimers();
		vi.restoreAllMocks();
		mock.restore();
	});

	async function renderLayout() {
		const nuxtApp = useNuxtApp();
		const hook = vi.spyOn(nuxtApp, 'hook');
		const layout = await mountSuspended(DefaultLayout, {
			route: '/',
			global: { plugins: [pinia], stubs: { PageLoadOverlay: true, Background: true } },
		});
		wrapper = layout;
		hook.mock.calls.forEach(([name], index) => {
			const remove = hook.mock.results[index]?.value;
			if (name !== 'page:start' && name !== 'page:finish') return;
			if (typeof remove === 'function')
				removeHooks.push(() => remove());
		});
		hook.mockRestore();
		vi.useFakeTimers();
		const navigation = vi.spyOn(nuxtApp.$router, 'push').mockResolvedValue(undefined);
		const events = subscribeSpyTo(useDialogStore(pinia).getDialogState());
		const ready = useGlobalStore(pinia).pageReadyObservable;
		useAuthenticationStore(pinia).isLoggedIn = true;
		return { nuxtApp, layout, navigation, events, ready };
	}

	function serverSettings(firstTimeSetup: boolean, hasBeenInvitedToDiscord: boolean) {
		const settings = generateSettingsModel({ config: { seed: 42 } });
		settings.generalSettings.firstTimeSetup = firstTimeSetup;
		settings.generalSettings.hasBeenInvitedToDiscord = hasBeenInvitedToDiscord;
		return generateResultDTO(settings);
	}

	test('keeps a configured installation on its page when settings take longer than a second', async () => {
		const { nuxtApp, navigation, events, ready } = await renderLayout();
		const response = Promise.withResolvers<[number, unknown]>();
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(() => response.promise);
		const setup = subscribeSpyTo(useSettingsStore(pinia).setup());
		await nuxtApp.callHook('page:finish');
		await vi.advanceTimersByTimeAsync(2000);
		expect(navigation).not.toHaveBeenCalled();
		expect(events.getValues()).toEqual([]);

		response.resolve([200, serverSettings(false, true)]);
		await setup.onComplete();
		ready.next(true);
		await nextTick();
		expect(navigation).not.toHaveBeenCalled();
		expect(events.getValues()).toEqual([]);
	});

	test('ignores a failed settings load even when startup finishes, then honors a successful refresh', async () => {
		const { nuxtApp, navigation, events, ready } = await renderLayout();
		const settings = useSettingsStore(pinia);
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(500, generateFailedResultDTO());
		await subscribeSpyTo(settings.setup()).onComplete();
		ready.next(true);
		await nuxtApp.callHook('page:finish');
		await vi.advanceTimersByTimeAsync(2000);
		expect(navigation).not.toHaveBeenCalled();
		expect(events.getValues()).toEqual([]);

		mock.onGet(path).reply(200, serverSettings(true, false));
		await subscribeSpyTo(settings.refreshSettings()).onComplete();
		await nextTick();
		expect(navigation.mock.calls).toEqual([['/setup']]);
		expect(events.getValues()).toEqual([]);
	});

	test('discards the old session and waits for the new settings before inviting to Discord', async () => {
		const { nuxtApp, navigation, events, ready } = await renderLayout();
		const settings = useSettingsStore(pinia);
		const auth = useAuthenticationStore(pinia);
		const path = SettingsPaths.getUserSettingsEndpoint();
		mock.onGet(path).replyOnce(200, serverSettings(true, false));
		await subscribeSpyTo(settings.setup()).onComplete();
		await nuxtApp.callHook('page:finish');
		auth.$reset();
		settings.$reset();
		ready.next(true);
		auth.isLoggedIn = true;
		await nextTick();
		expect(navigation).not.toHaveBeenCalled();
		expect(events.getValues()).toEqual([]);

		ready.next(false);
		mock.onGet(path).reply(200, serverSettings(false, false));
		await subscribeSpyTo(settings.setup()).onComplete();
		await nextTick();
		expect(events.getValues()).toEqual([]);
		ready.next(true);
		await nextTick();
		expect(navigation).not.toHaveBeenCalled();
		expect(events.getValues()).toEqual([{
			name: DialogType.DiscordServerInviteDialog, state: true, data: {}, id: undefined,
		}]);
	});

	test('waits for page completion when settings arrive first and stops watching on disposal', async () => {
		const { nuxtApp, layout, navigation, events, ready } = await renderLayout();
		await nuxtApp.callHook('page:start');
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, serverSettings(true, false));
		await subscribeSpyTo(useSettingsStore(pinia).setup()).onComplete();
		ready.next(true);
		await nextTick();
		expect(navigation).not.toHaveBeenCalled();
		await nuxtApp.callHook('page:finish');
		await nextTick();
		expect(navigation.mock.calls).toEqual([['/setup']]);

		ready.next(false);
		await nextTick();
		layout.unmount();
		wrapper = undefined;
		ready.next(true);
		await nuxtApp.callHook('page:finish');
		await nextTick();
		expect(navigation.mock.calls).toEqual([['/setup']]);
		expect(events.getValues()).toEqual([]);
	});
});
