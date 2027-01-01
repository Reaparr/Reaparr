import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { Subject } from 'rxjs';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO, generateSettingsModel } from '@mock';
import {
	DownloadPaths,
	FolderPathPaths,
	NotificationPaths,
	PlexAccountPaths,
	PlexLibraryPaths,
	PlexServerConnectionPaths,
	PlexServerPaths,
	SettingsPaths,
} from '@api/api-paths';
import { useAuthenticationStore, useBackgroundJobsStore, useDownloadStore, useGlobalStore, useServerStore, useSignalrStore } from '@store';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { IntegrationPaths } from '@api/generated/Integration';
import { DebugPaths } from '@api-urls';
import { generateJobStatusUpdate } from '@factories';
import { JobStatus, JobTypes } from '@dto';
import { StoreNames, type ISetupResult } from '@interfaces';
import { flushPromises } from '@vue/test-utils';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '~~/tests/_base/base';

describe('GlobalService.setup()', () => {
	let { appConfig, mock, config } = baseVars();

	const backgroundJobsPath = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
	const runningJob = () => generateJobStatusUpdate({
		jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob,
		jobStatus: JobStatus.Started,
		data: {},
	});

	beforeAll(() => {
		const result = baseSetup();
		appConfig = result.appConfig;
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	function mockDependencyEndpoints() {
		mock.onGet(IntegrationPaths.getIntegrationsEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(200, generateResultDTO({ downloads: [], patchSequenceByServer: {} }));
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(FolderPathPaths.getAllFolderPathsEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(NotificationPaths.getAllNotificationsEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO(generatePlexServers({ config })));
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(generateSettingsModel({ config })));
		mock.onGet(PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint()).reply(200, generateResultDTO([]));
	}

	test('Should keep the page usable without publishing incomplete feature eligibility', async () => {
		const measured = vi.spyOn(useNuxtApp().$telemetry, 'performanceMeasured').mockClear();
		mockDependencyEndpoints();
		mock.onGet(IntegrationPaths.getIntegrationsEndpoint()).reply(200, generateFailedResultDTO());
		const globalStore = useGlobalStore();
		const ready = subscribeSpyTo(globalStore.getPageSetupReady);
		await subscribeSpyTo(globalStore.setupServices({ config: appConfig })).onComplete();
		expect(ready.getLastValue()).toBe(true);
		expect(globalStore.featureProfileReady).toBe(false);
		expect(measured).toHaveBeenCalledExactlyOnceWith('authenticated_setup', 'Partial', expect.any(Number));
		ready.unsubscribe();
	});

	test('Should keep the page ready when a stale authentication setup resolves after a session reset', async () => {
		// Arrange
		const measured = vi.spyOn(useNuxtApp().$telemetry, 'performanceMeasured').mockClear();
		const authSetup = new Subject<ISetupResult>();
		vi.spyOn(useAuthenticationStore(), 'setup').mockReturnValue(authSetup);
		const globalStore = useGlobalStore();
		const ready = subscribeSpyTo(globalStore.getPageSetupReady);

		// Act
		const setupResult = subscribeSpyTo(globalStore.setupServices({ config: appConfig }));
		await globalStore.resetSession();
		expect(ready.getLastValue()).toBe(true);
		authSetup.next({ name: StoreNames.AuthenticationStore, isSuccess: true });
		authSetup.complete();
		await setupResult.onComplete();

		// Assert
		expect(ready.getLastValue()).toBe(true);
		expect(globalStore.featureProfileReady).toBe(false);
		expect(mock.history.get).toHaveLength(0);
		expect(measured).not.toHaveBeenCalled();
		ready.unsubscribe();
	});

	test('Should complete bootstrap while the running jobs request is pending and reconcile the late result', async () => {
		// Arrange
		config = { plexServerCount: 3 };
		const globalStore = useGlobalStore();
		const running = runningJob();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(backgroundJobsPath).reply(() => held.promise);
		mockDependencyEndpoints();

		// Act
		const setupResult = subscribeSpyTo(globalStore.setupServices({ config: appConfig }));
		await setupResult.onComplete();

		// Assert
		expect(setupResult.receivedComplete()).toEqual(true);
		expect(mock.history.get.some(({ url }) => url === DebugPaths.getAllLogsEndpoint())).toBe(false);
		const jobs = useBackgroundJobsStore();
		expect(mock.history.get.filter(({ url }) => url === backgroundJobsPath)).toHaveLength(1);
		expect(jobs.synchronized).toBeNull();
		expect(jobs.running.size).toBe(0);

		held.resolve([200, generateResultDTO([running])]);
		await flushPromises();
		expect(jobs.synchronized).toBe(true);
		expect([...jobs.running.keys()]).toEqual([running.id]);
	});

	test('Should make the page usable before the download queue arrives and apply the late snapshot', async () => {
		// Arrange
		config = { plexServerCount: 3 };
		const globalStore = useGlobalStore();
		const held = Promise.withResolvers<[number, unknown]>();
		mockDependencyEndpoints();
		mock.onGet(backgroundJobsPath).reply(200, generateResultDTO([]));
		mock.onGet(DownloadPaths.getAllDownloadTasksEndpoint()).reply(() => held.promise);
		const ready = subscribeSpyTo(globalStore.getPageSetupReady);

		// Act
		await subscribeSpyTo(globalStore.setupServices({ config: appConfig })).onComplete();

		// Assert
		expect(ready.getLastValue()).toBe(true);
		expect(globalStore.featureProfileReady).toBe(true);
		expect(useDownloadStore().initialSnapshot).toBe('loading');
		expect(useDownloadStore().latestPatchSequenceByServer).toEqual({});
		held.resolve([200, generateResultDTO({ downloads: [], patchSequenceByServer: { 7: 12 } })]);
		await flushPromises();
		expect(useDownloadStore().latestPatchSequenceByServer[7]).toBe(12);
		expect(useDownloadStore().initialSnapshot).toBe('ready');
		ready.unsubscribe();
	});

	test('Should complete bootstrap when the running jobs request fails and leave the store retryable', async () => {
		// Arrange
		config = { plexServerCount: 3 };
		const globalStore = useGlobalStore();
		const running = runningJob();
		mock.onGet(backgroundJobsPath).reply(500, generateFailedResultDTO());
		mockDependencyEndpoints();

		// Act
		const setupResult = subscribeSpyTo(globalStore.setupServices({ config: appConfig }));
		await setupResult.onComplete();

		// Assert
		expect(setupResult.receivedComplete()).toEqual(true);
		const jobs = useBackgroundJobsStore();
		await vi.waitFor(() => expect(jobs.synchronized).toBe(false));
		expect(jobs.running.size).toBe(0);

		mock.onGet(backgroundJobsPath).reply(200, generateResultDTO([running]));
		await subscribeSpyTo(jobs.setup()).onComplete();
		expect(jobs.synchronized).toBe(true);
		expect([...jobs.running.keys()]).toEqual([running.id]);
	});

	test('Should discard a late running jobs snapshot after a session reset', async () => {
		// Arrange
		config = { plexServerCount: 3 };
		const globalStore = useGlobalStore();
		const stale = runningJob();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(backgroundJobsPath).reply(() => held.promise);
		mockDependencyEndpoints();

		// Act
		await subscribeSpyTo(globalStore.setupServices({ config: appConfig })).onComplete();
		await globalStore.resetSession();
		expect(globalStore.featureProfileReady).toBe(false);
		held.resolve([200, generateResultDTO([stale])]);
		await flushPromises();

		// Assert
		const jobs = useBackgroundJobsStore();
		expect(jobs.synchronized).toBeNull();
		expect(jobs.running.size).toBe(0);
	});

	test('Should start running jobs and failed deletion snapshots only after SignalR subscriptions are established', async () => {
		// Arrange
		config = { plexServerCount: 3 };
		const globalStore = useGlobalStore();
		const signalrSetup = new Subject<ISetupResult>();
		vi.spyOn(useSignalrStore(), 'setup').mockReturnValue(signalrSetup);
		mockDependencyEndpoints();
		const deletions = PlexServerPaths.getPlexServerDeletionsEndpoint();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(deletions).reply(() => held.promise);

		// Act
		const setupResult = subscribeSpyTo(globalStore.setupServices({ config: appConfig }));
		await flushPromises();
		expect(mock.history.get.filter(({ url }) => url === backgroundJobsPath)).toHaveLength(0);
		expect(mock.history.get.some(({ url }) => url === deletions)).toBe(false);
		signalrSetup.next({ name: StoreNames.SignalrStore, isSuccess: true });
		signalrSetup.complete();
		await setupResult.onComplete();

		// Assert
		expect(setupResult.receivedComplete()).toEqual(true);
		expect(mock.history.get.filter(({ url }) => url === backgroundJobsPath)).toHaveLength(1);
		expect(mock.history.get.filter(({ url }) => url === deletions)).toHaveLength(1);
		const failed = { plexServerId: 99, serverName: 'Failed during connection' };
		held.resolve([200, generateResultDTO([failed])]);
		await flushPromises();
		expect(useServerStore().deletions).toEqual([failed]);
	});
});
