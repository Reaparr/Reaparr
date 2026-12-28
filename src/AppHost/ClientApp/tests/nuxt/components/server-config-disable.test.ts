import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent, h } from 'vue';
import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useDialogStore, useServerStore, useSettingsStore } from '@store';
import { DialogType } from '@enums';
import { FrontendTelemetryAction, FrontendTelemetryEvent, FrontendTelemetrySettingsModule } from '@composables/telemetry/events';
import type { PlexServerDTO } from '@dto';
import ServerConfigTabContent from '@/components/Dialogs/ServerDialog/Tabs/ServerConfigTabContent.vue';
import messages from '@/lang/en-US.json';

const Confirmation = defineComponent({
	props: { confirmLoading: Boolean },
	emits: ['confirm'],
	setup(props, { emit }) {
		return () => h('button', {
			'data-cy': 'confirm-disable', disabled: props.confirmLoading, onClick: () => emit('confirm'),
		}, props.confirmLoading ? 'Disabling' : 'Confirm');
	},
});
const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});

describe('ServerConfigTabContent - disable recovery', () => {
	let { mock } = baseVars();
	let pinia: Pinia;
	let wrapper: VueWrapper | undefined;

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
		capture.mockClear();
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
		vi.restoreAllMocks();
	});

	async function render(server: PlexServerDTO) {
		wrapper = await mountSuspended(ServerConfigTabContent, {
			props: { plexServer: server },
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: {
					HelpRow: { template: '<div><slot /></div>' },
					ConfirmationDialog: Confirmation,
				},
			},
		});
		return wrapper;
	}

	test.each([true, false])('Should show progress while changing ownership from %s and ignore repeat clicks', async (owned) => {
		const server = generatePlexServers({ config: { seed: 55003, plexServerCount: 1 } })[0]!;
		server.owned = owned;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([server]));
		await subscribeSpyTo(useServerStore().setup()).onComplete();
		const result = generateResultDTO({ ...server, owned: !owned });
		const pending = Promise.withResolvers<[number, typeof result]>();
		mock.onPut(PlexServerPaths.setServerOwnedEndpoint(server.id)).reply(() => pending.promise);
		const rendered = await render(server);
		const toggle = rendered.get('[data-cy="server-owned-toggle"]');

		await toggle.trigger('click');
		expect(toggle.find('.q-spinner').exists()).toBe(true);
		expect(toggle.attributes('aria-disabled')).toBe('true');
		expect(toggle.attributes('aria-checked')).toBe(String(owned));
		await toggle.trigger('click');
		pending.resolve([200, result]);
		await flushPromises();

		expect(mock.history.put.map((request) => JSON.parse(request.data))).toEqual([{ isOwned: !owned }]);
		expect(toggle.find('.q-spinner').exists()).toBe(false);
		expect(toggle.attributes('aria-disabled')).toBeUndefined();
		expect(toggle.attributes('aria-checked')).toBe(String(!owned));
	});

	test('Should retain both dialogs after failed results and transport errors, then close only after retry succeeds', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 55001, plexServerCount: 1 } })[0]!;
		server.isEnabled = true;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([server]));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		const closeDialog = vi.spyOn(useDialogStore(), 'closeDialog');
		const endpoint = PlexServerPaths.setServerEnabledEndpoint(server.id);
		const success = generateResultDTO({ ...server, isEnabled: false });
		const retry = Promise.withResolvers<[number, typeof success]>();
		mock.onPut(endpoint).replyOnce(200, generateFailedResultDTO())
			.onPut(endpoint).networkErrorOnce()
			.onPut(endpoint).reply(() => retry.promise);
		const rendered = await render(server);
		const confirm = () => rendered.get('[data-cy="confirm-disable"]');
		const enabled = rendered.get('[data-cy="server-enabled-toggle"]');
		const openDialog = vi.spyOn(useDialogStore(), 'openDialog');
		await enabled.trigger('click');
		expect(openDialog).toHaveBeenCalledWith(DialogType.ServerHideConfirmationDialog);
		expect(enabled.find('.q-spinner').exists()).toBe(false);

		// Act: a normal failure emission must not close either dialog.
		await confirm().trigger('click');
		await flushPromises();

		// Assert
		expect(closeDialog).not.toHaveBeenCalled();
		expect(confirm().attributes('disabled')).toBeUndefined();
		expect(store.getServer(server.id)?.isEnabled).toBe(true);

		// Act: API transport errors are also converted into failed emissions.
		await confirm().trigger('click');
		await flushPromises();

		// Assert
		expect(closeDialog).not.toHaveBeenCalled();
		expect(confirm().attributes('disabled')).toBeUndefined();
		expect(store.getServer(server.id)?.isEnabled).toBe(true);

		// Act: leave the retry pending before delivering success.
		await confirm().trigger('click');

		// Assert
		expect(confirm().attributes('disabled')).toBeDefined();
		expect(enabled.find('.q-spinner').exists()).toBe(true);
		expect(enabled.attributes('aria-disabled')).toBe('true');
		expect(closeDialog).not.toHaveBeenCalled();
		retry.resolve([200, success]);
		await flushPromises();
		expect(confirm().attributes('disabled')).toBeUndefined();
		expect(store.getServer(server.id)?.isEnabled).toBe(false);
		expect(enabled.find('.q-spinner').exists()).toBe(false);
		expect(closeDialog.mock.calls).toEqual([
			[DialogType.ServerHideConfirmationDialog], [DialogType.ServerSettingsDialog],
		]);
		expect(mock.history.put.map((request) => [request.url, JSON.parse(request.data)])).toEqual([
			[endpoint, { isEnabled: false }], [endpoint, { isEnabled: false }], [endpoint, { isEnabled: false }],
		]);
	});
	test('Should toggle the manual server pause independently of a scheduled pause', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77921, plexServerCount: 1 } })[0]!;
		server.isDownloadsPausedByUser = false;
		server.downloadScheduleStatus = { isAllowed: false, isCustom: false, usesFallbackTimeZone: false, timeZone: 'UTC', nextChangeAt: null };
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([server]));
		const store = useServerStore();
		await subscribeSpyTo(store.setup()).onComplete();
		const pending = Promise.withResolvers<[number, unknown]>();
		const pause = PlexServerPaths.pausePlexServerDownloadsEndpoint(server.id);
		const resume = PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id);
		mock.onPut(pause).reply(() => pending.promise);
		mock.onPut(resume).reply(200, generateResultDTO({}));
		const refresh = PlexServerPaths.getPlexServerByIdEndpoint(server.id);
		mock.onGet(refresh).replyOnce(200, generateResultDTO({ ...server, isDownloadsPausedByUser: true }))
			.onGet(refresh).reply(200, generateResultDTO(server));
		const rendered = await render(server);
		const toggle = rendered.get('[data-cy="server-pause-downloads-toggle"]');
		expect(toggle.attributes('aria-label')).toBe('Pause downloads from this server');
		expect(toggle.attributes('aria-checked')).toBe('false');

		// Act: the server refresh, not the click, determines the switch position.
		await toggle.trigger('click');
		await toggle.trigger('click');
		expect(toggle.attributes('aria-disabled')).toBe('true');
		expect(toggle.attributes('aria-checked')).toBe('false');
		pending.resolve([200, generateResultDTO({})]);
		await flushPromises();
		await rendered.setProps({ plexServer: store.getServer(server.id) });
		expect(toggle.attributes('aria-checked')).toBe('true');
		await toggle.trigger('click');
		await flushPromises();
		await rendered.setProps({ plexServer: store.getServer(server.id) });

		// Assert
		expect(mock.history.put.map((request) => request.url)).toEqual([pause, resume]);
		expect(toggle.attributes('aria-checked')).toBe('false');
		expect(store.getServer(server.id)?.downloadScheduleStatus?.isAllowed).toBe(false);
	});

	test('Should capture one structured server intent when stream downloader is enabled', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 55002, plexServerCount: 1 } })[0]!;
		const serverStore = useServerStore();
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([server]));
		await subscribeSpyTo(serverStore.setup()).onComplete();
		const settingsStore = useSettingsStore();
		settingsStore.serverSettings.data.push({
			machineIdentifier: server.machineIdentifier,
			plexServerName: '',
			allowStreamDownloader: false,
		});
		const rendered = await render(server);

		// Act
		await rendered.get('[data-cy="server-stream-downloader-toggle"]').trigger('click');

		// Assert
		expect(settingsStore.getServerSettings(server.machineIdentifier)?.allowStreamDownloader).toBe(true);
		expect(capture).toHaveBeenCalledTimes(1);
		expect(capture).toHaveBeenCalledWith(FrontendTelemetryEvent.FrontendSettingsInteraction, {
			action: FrontendTelemetryAction.Update,
			settings_module: FrontendTelemetrySettingsModule.Server,
			server_id: server.id,
		});
	});
});
