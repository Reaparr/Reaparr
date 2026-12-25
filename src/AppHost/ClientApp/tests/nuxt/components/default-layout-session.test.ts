import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { useAuthenticationStore, useBackgroundJobsStore, useDialogStore, useGlobalStore, useHelpStore, useIntegrationStore, useServerConnectionStore, useServerStore, useSettingsStore, useSignalrStore } from '@store';
import { generateFailedResultDTO, generateJobStatusUpdate, generatePlexServer, generatePlexServerConnection, generateResultDTO, generateSettingsModel } from '@mock';
import { AuthenticationPaths, SettingsPaths } from '@api-urls';
import { IntegrationProvisioningState, IntegrationSetupProgressStage, IntegrationType, JobStatus, JobTypes, MessageTypes, TestConnectionStatus } from '@dto';
import { createI18n } from 'vue-i18n';
import { flushPromises } from '@vue/test-utils';
import messages from '@/lang/en-US.json';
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

	async function renderLayout(withDialogs = false) {
		const nuxtApp = useNuxtApp();
		const hook = vi.spyOn(nuxtApp, 'hook');
		const layout = await mountSuspended(DefaultLayout, {
			route: '/',
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: {
					PageLoadOverlay: withDialogs ? { template: '<div><slot /></div>' } : true,
					Background: true, AppBar: true, NavigationDrawer: true, NotificationsDrawer: true,
					SyncServerMediaDialog: true, DiscordInviteDialog: true,
				},
			},
		});
		wrapper = layout;
		hook.mock.calls.forEach(([name], index) => {
			const remove = hook.mock.results[index]?.value;
			if (name !== 'page:start' && name !== 'page:finish') return;
			if (typeof remove === 'function')
				removeHooks.push(() => remove());
		});
		hook.mockRestore();
		if (!withDialogs) vi.useFakeTimers();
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

	test('Should retain the startup job and working dialogs when a failed status check does not reset the session', async () => {
		// Arrange
		const auth = useAuthenticationStore();
		auth.isLoggedIn = true;
		useServerStore().servers = [generatePlexServer({ id: 8, partialData: { name: 'Startup source' } })];
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.InspectPlexServerJob, jobStatus: JobStatus.Started, data: { plexServerIds: [8] },
		}));
		await renderLayout(true);
		const progress = '[data-cy="check-server-connections-dialog-server-title-8"]';
		expect(document.querySelector('[data-cy="check-server-connection-dialog"]')).toBeNull();
		useDialogStore().openCheckServerConnectionsDialog({ plexServersWithConnectionIds: { 8: [] } });
		await expect.poll(() => document.querySelector(progress)?.textContent).toContain('Startup source');
		mock.onGet(AuthenticationPaths.authenticationStatusEndpoint()).reply(500, generateFailedResultDTO({ statusCode: 500 }));

		// Act
		await subscribeSpyTo(auth.status()).onComplete();
		await flushPromises();

		// Assert
		expect(auth.isLoggedIn).toBe(false);
		expect(document.querySelector(progress)?.textContent).toContain('Startup source');
		useDialogStore().closeDialog(DialogType.CheckServerConnectionDialogName);
		await expect.poll(() => document.querySelector(progress)).toBeNull();
		useHelpStore().openHelpDialog({ label: 'Options', title: 'Help still available', text: 'Current help' });
		await expect.poll(() => document.body.textContent).toContain('Help still available');
	});

	test.each([
		[MessageTypes.NoAccessiblePlexServers, 'no accessible servers'],
		[MessageTypes.PlexServerDiscoveryFailed, 'couldn’t retrieve its Plex servers'],
	] as const)('Should show early %s only in the creating session', async (outcome, message) => {
		useAuthenticationStore().isLoggedIn = true;
		await renderLayout(true);
		const signalr = useSignalrStore();
		signalr.accountDiscoveryResults.set(17, outcome);
		useDialogStore().openCheckServerConnectionsDialog({ accountId: 17 });
		const result = '[data-cy="check-server-connection-dialog-result"]';
		await expect.poll(() => document.querySelector(result)?.textContent).toContain(message);
		expect(document.querySelector('[data-cy="check-server-connection-dialog-progress"]')).toBeNull();

		await useGlobalStore().resetSession();
		useAuthenticationStore().isLoggedIn = true;
		await flushPromises();
		useDialogStore().openCheckServerConnectionsDialog({ accountId: 17 });
		await expect.poll(() => document.querySelector('[data-cy="check-server-connection-dialog-progress"]')).not.toBeNull();
		expect(document.querySelector(result)).toBeNull();
	});

	test('Should retain late connection details only for the selected activity after it finishes', async () => {
		const jobs = useBackgroundJobsStore();
		useAuthenticationStore().isLoggedIn = true;
		useServerStore().servers = [generatePlexServer({ id: 8 }), generatePlexServer({ id: 9 })];
		useServerConnectionStore().serverConnections = [11, 12].map((id) => generatePlexServerConnection({ id, plexServerId: 8 }));
		await renderLayout(true);
		const job = generateJobStatusUpdate({ jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob, jobStatus: JobStatus.Started, data: {} });
		jobs.setStatusJobUpdate(job);
		useDialogStore().openCheckServerConnectionsDialog({ plexServersWithConnectionIds: {}, pendingJobIds: [job.id] });
		await expect.poll(() => document.querySelector('[data-cy="check-server-connection-dialog"]')).not.toBeNull();

		jobs.setStatusJobUpdate({ ...job, id: 'other', jsonString: JSON.stringify({ plexServersWithConnectionIds: { 9: [] } }) });
		jobs.setStatusJobUpdate({ ...job, jsonString: JSON.stringify({ plexServersWithConnectionIds: { 8: [11] } }) });
		jobs.setStatusJobUpdate({ ...job, status: JobStatus.Completed });
		await expect.poll(() => document.querySelector('[data-cy="check-server-connections-dialog-connection-title-11"]')).not.toBeNull();
		expect(document.querySelector('[data-cy="check-server-connections-dialog-connection-title-12"]')).toBeNull();
		expect(document.querySelector('[data-cy="check-server-connections-dialog-server-title-9"]')).toBeNull();
	});

	test('Should close old payloads and handle Help and connection events once in each new session', async () => {
		// Arrange
		const auth = useAuthenticationStore();
		const dialogs = useDialogStore();
		const help = useHelpStore();
		const jobs = useBackgroundJobsStore();
		const signalr = useSignalrStore();
		const forwardHelp = vi.spyOn(dialogs, 'openHelpInfoDialog');
		auth.isLoggedIn = true;
		await renderLayout(true);
		help.openHelpDialog({ label: 'Previous', title: 'Private help', text: 'Previous session' });
		await expect.poll(() => document.body.textContent).toContain('Private help');

		for (const id of [1, 2]) {
			const oldHelp = help.helpDialogObservable;
			const oldDialogs = dialogs.dialogUpdate;
			// Act
			await useGlobalStore().resetSession();
			await flushPromises();
			expect(document.body.textContent).not.toContain('Private help');
			expect(document.querySelector('[data-cy="check-server-connection-dialog"]')).toBeNull();
			auth.isLoggedIn = true;
			useServerStore().servers = [generatePlexServer({ id, partialData: { name: `Source ${id}` } })];
			useServerConnectionStore().serverConnections = [generatePlexServerConnection({ id: 100 + id, plexServerId: id })];
			await flushPromises();
			oldHelp.next({ label: 'Previous', title: 'Late help', text: 'Stale content' });
			oldDialogs.next({ name: DialogType.UpdateAvailableDialog, state: true, data: {} });
			await flushPromises();

			// Assert
			expect(document.querySelector('[data-cy="updatedialog-cy"]')).toBeNull();
			expect(document.body.textContent).not.toContain('Late help');
			const current = { label: 'Help', title: `Current help ${id}`, text: `Session ${id}` };
			help.openHelpDialog(current);
			await expect.poll(() => document.body.textContent).toContain(current.title);
			expect(forwardHelp).toHaveBeenCalledTimes(id + 1);
			dialogs.closeDialog(DialogType.HelpInfoDialog);
			await expect.poll(() => document.body.textContent).not.toContain(current.title);

			const opened = subscribeSpyTo(dialogs.getDialogState());
			jobs.setStatusJobUpdate(generateJobStatusUpdate({ jobType: JobTypes.InspectPlexServerJob, jobStatus: JobStatus.Started, data: { plexServerIds: [id] } }));
			await flushPromises();
			expect(document.querySelector('[data-cy="check-server-connection-dialog"]')).toBeNull();
			dialogs.openCheckServerConnectionsDialog({ plexServersWithConnectionIds: { [id]: [100 + id] } });
			await expect.poll(() => document.querySelector(`[data-cy="check-server-connections-dialog-server-title-${id}"]`)?.textContent).toContain(`Source ${id}`);
			expect(opened.getValues().filter((event) => event.name === DialogType.CheckServerConnectionDialogName && event.state)).toHaveLength(1);
			opened.unsubscribe();
			expect(document.querySelector('[data-cy="check-server-connection-dialog-progress"]')?.getAttribute('data-completed')).toBe('false');
			signalr.serverConnectionCheckStatusProgress = [{
				plexServerId: id, plexServerConnectionId: 100 + id, completed: true, connectionSuccessful: true,
				message: 'Connected', statusCode: 200, retryAttemptCount: 0, retryAttemptIndex: 0, timeToNextRetry: 0,
			}];
			await expect.poll(() => document.querySelector('[data-cy="check-server-connection-dialog-progress"]')?.getAttribute('data-completed')).toBe('true');
			expect(document.querySelectorAll(`[data-cy="check-server-connections-dialog-result-text-success-${id}"]`)).toHaveLength(1);
		}
	});

	test('Should advance setup only from the current session’s integration progress', async () => {
		// Arrange
		const auth = useAuthenticationStore();
		auth.isLoggedIn = true;
		await renderLayout(true);
		const signalr = useSignalrStore();
		const oldProgress = signalr.integrationSetupProgressSubject;
		await useGlobalStore().resetSession();
		auth.isLoggedIn = true;
		const integrationId = 'c0931af3-dc17-41db-bb43-669102cdb91a';
		useIntegrationStore().detail = {
			id: integrationId, type: IntegrationType.Sonarr, name: 'Local Sonarr', apiKey: '', url: 'http://localhost:8989',
			category: 'series', downloadFolderId: 1, provisioningState: IntegrationProvisioningState.Unconfigured, lastConnectionTestStatus: TestConnectionStatus.Unknown,
		};
		await flushPromises();
		useDialogStore().openIntegrationSetupDialog();
		await expect.poll(() => document.querySelector('[data-cy="integration-setup-dialog"]')).not.toBeNull();
		const connection = { integrationId, stage: IntegrationSetupProgressStage.Connecting, isRunning: true, isSuccess: false };

		// Act
		signalr.integrationSetupProgressSubject.next(connection);
		await expect.poll(() => document.body.textContent).toContain('Connecting to Sonarr...');
		oldProgress.next({ ...connection, isRunning: false, error: 'Stale failure' });
		await flushPromises();
		expect(document.body.textContent).toContain('Connecting to Sonarr...');
		signalr.integrationSetupProgressSubject.next({ ...connection, isRunning: false, isSuccess: true });

		// Assert
		await expect.poll(() => document.body.textContent).toContain('Connected.');
		expect(document.body.textContent).not.toContain('Stale failure');
	});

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
