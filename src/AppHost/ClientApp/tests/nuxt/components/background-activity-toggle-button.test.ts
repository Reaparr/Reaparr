import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { Notify } from 'quasar';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent } from 'vue';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { generateFailedResultDTO, generateJobStatusUpdate, generateResultDTO } from '@mock';
import { JobStatus, JobTypes, PlexServerDeletionCategory } from '@dto';
import { useBackgroundJobsStore, useDialogStore, useServerStore, useSettingsStore } from '@store';
import { PlexServerPaths } from '@api/api-paths';
import BackgroundActivityToggleButton from '@/components/Buttons/BackgroundActivityToggleButton.vue';
import messages from '@/lang/en-US.json';

const notify = vi.fn();

const passthrough = defineComponent({
	inheritAttrs: false,
	template: '<div v-bind="$attrs"><slot /></div>',
});

const dropdownStub = defineComponent({
	inheritAttrs: false,
	template: '<div v-bind="$attrs"><slot name="label" /><slot /></div>',
});

const badgeStub = defineComponent({
	props: ['value'],
	template: '<div>{{ value }}</div>',
});

const itemSectionStub = defineComponent({
	emits: ['click'],
	template: '<button @click="$emit(\'click\')"><slot /></button>',
});

describe('BackgroundActivityToggleButton', () => {
	let { mock } = baseVars();
	let pinia: Pinia;
	let wrapper: VueWrapper | undefined;

	const create = Object.getOwnPropertyDescriptor(Notify, 'create');
	beforeAll(() => {
		baseSetup();
		// The Nuxt test environment doesn't install Quasar's client-side Notify plugin.
		Object.defineProperty(Notify, 'create', { configurable: true, value: notify });
	});
	afterAll(() => {
		if (create) Object.defineProperty(Notify, 'create', create);
		else Reflect.deleteProperty(Notify, 'create');
	});
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
		notify.mockClear();
	});

	async function render() {
		return mountSuspended(BackgroundActivityToggleButton, {
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: {
					'q-btn-dropdown': dropdownStub,
					'q-list': passthrough,
					'q-item': passthrough,
					'q-item-section': itemSectionStub,
					QGlowBadge: badgeStub,
					QIcon: passthrough,
					QSpinnerOval: passthrough,
				},
			},
		});
	}

	function publish(status: JobStatus, data: Record<string, number[]> = {}) {
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob,
			jobStatus: status,
			partial: { id: 'connection-check-fire' },
			data: { plexServersWithConnectionIds: data },
		}));
	}

	test('marks stale activity only after failure and clears it after a successful retry', async () => {
		const jobs = useBackgroundJobsStore();
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		wrapper = await render();
		const warning = '[data-cy="background-activity-sync-warning"]';
		expect(wrapper.find(warning).exists()).toBe(false);
		publish(JobStatus.Started);
		mock.onGet(path).reply(500, generateFailedResultDTO());
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		await wrapper.vm.$nextTick();
		expect(wrapper.find(warning).exists()).toBe(true);
		expect(wrapper.get('[data-cy="background-activity-button-badge"]').text()).toBe('1');
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(false);
		mock.onGet(path).reply(200, generateResultDTO([]));
		await wrapper.get('[data-cy="background-activity-retry"]').trigger('click');
		await flushPromises();
		expect(wrapper.find(warning).exists()).toBe(false);
		expect(wrapper.find('[data-cy="no-background-activity-button"]').exists()).toBe(true);
		expect(wrapper.find('[data-cy="background-activity-button-badge"]').exists()).toBe(false);
	});

	test('Should keep the warning through repeated clicks and a failed retry until reconnect restores live activity', async () => {
		// Arrange
		const jobs = useBackgroundJobsStore();
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		const warning = '[data-cy="background-activity-sync-warning"]';
		const retry = '[data-cy="background-activity-retry"]';
		const empty = '[data-cy="no-background-activity-button"]';
		wrapper = await render();
		mock.onGet(path).reply(503, generateFailedResultDTO({ statusCode: 503 }));
		await subscribeSpyTo(jobs.setup()).onComplete();
		await wrapper.vm.$nextTick();
		expect(wrapper.find(warning).exists()).toBe(true);
		expect(wrapper.find(empty).exists()).toBe(false);
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		mock.resetHistory();

		// Act
		await wrapper.get(retry).trigger('click');
		await wrapper.get(retry).trigger('click');
		await flushPromises();
		expect(mock.history.get.map(({ url }) => url)).toEqual([path]);
		expect(wrapper.find(warning).exists()).toBe(true);
		expect(wrapper.find(empty).exists()).toBe(false);
		held.resolve([200, generateFailedResultDTO()]);
		await flushPromises();
		expect(wrapper.find(retry).exists()).toBe(true);
		expect(wrapper.find(warning).exists()).toBe(true);
		expect(wrapper.find(empty).exists()).toBe(false);
		const running = generateJobStatusUpdate({
			jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob, jobStatus: JobStatus.Started,
			data: { plexServersWithConnectionIds: { 7: [11, 12] } },
			partial: { id: 'recovered-fire', jobStartTime: '2026-02-01T12:00:00Z' },
		});
		mock.onGet(path).reply(200, generateResultDTO([running]));
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		await wrapper.vm.$nextTick();

		// Assert
		expect(mock.history.get.map(({ url }) => url)).toEqual([path, path]);
		expect(wrapper.find(warning).exists()).toBe(false);
		expect(wrapper.find(retry).exists()).toBe(false);
		expect(wrapper.find(empty).exists()).toBe(false);
		expect(wrapper.get('[data-cy="background-activity-button-badge"]').text()).toBe('1');
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(true);
		const dialog = vi.spyOn(useDialogStore(), 'openCheckServerConnectionsDialog');
		await wrapper.findComponent(itemSectionStub).trigger('click');
		expect(dialog).toHaveBeenCalledExactlyOnceWith({ plexServersWithConnectionIds: { 7: [11, 12] }, pendingJobIds: [] });
	});

	test('shows overall activity for a startup update with unknown server ids', async () => {
		const backgroundJobsStore = useBackgroundJobsStore();
		backgroundJobsStore.setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob,
			jobStatus: JobStatus.Started,
			partial: { id: 'starting' },
			data: {},
		}));

		wrapper = await render();
		const openDialog = vi.spyOn(useDialogStore(), 'openCheckServerConnectionsDialog');

		expect(wrapper.find('[data-cy="background-activity-button-badge"]').text()).toBe('1');
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(true);
		expect(wrapper.find(`[data-cy="${JobTypes.CheckAllConnectionsStatusByPlexServerJob}activity-button"]`).exists()).toBe(true);
		await wrapper.findComponent(itemSectionStub).trigger('click');
		expect(openDialog).toHaveBeenCalledExactlyOnceWith({ plexServersWithConnectionIds: {}, pendingJobIds: ['starting'] });
	});

	test('opens the filtered dialog when live activity includes known server ids', async () => {
		wrapper = await render();
		const dialogStore = useDialogStore();
		const openDialog = vi.spyOn(dialogStore, 'openCheckServerConnectionsDialog');
		publish(JobStatus.Started, { 12: [34, 35] });
		await wrapper.vm.$nextTick();

		await wrapper.findComponent(itemSectionStub).trigger('click');

		expect(openDialog).toHaveBeenCalledExactlyOnceWith({
			plexServersWithConnectionIds: { 12: [34, 35] },
			pendingJobIds: [],
		});
	});

	test.each([JobStatus.Completed, JobStatus.Failed, JobStatus.Cancelled])('clears activity on %s', async (terminalStatus) => {
		wrapper = await render();
		publish(JobStatus.Started, { 12: [34] });
		await wrapper.vm.$nextTick();
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(true);

		publish(terminalStatus);
		await wrapper.vm.$nextTick();

		expect(wrapper.find('[data-cy="background-activity-button-badge"]').exists()).toBe(false);
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(false);
		expect(wrapper.find(`[data-cy="${JobTypes.CheckAllConnectionsStatusByPlexServerJob}activity-button"]`).exists()).toBe(false);
	});

	test('shows masked deletion progress across reconnect and removes it on failure', async () => {
		const jobs = useBackgroundJobsStore();
		const initial = generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Started,
			data: { plexServerId: 17, deletedCount: 0, totalCount: 0 },
		});
		useSettingsStore().debugSettings.maskServerNames = true;
		jobs.setStatusJobUpdate(initial);
		wrapper = await render();
		const item = '[data-cy="DeletePlexServerJobactivity-button-17"]';
		expect(wrapper.get(item).text()).toContain('Deleting Plex server **MASKED**');
		jobs.setStatusJobUpdate({ ...initial, jsonString: JSON.stringify({ plexServerId: 17, deletedCount: 250, totalCount: 610 }) });
		mock.onGet(BackgroundJobsPaths.getAllBackgroundJobsEndpoint()).reply(200, generateResultDTO([initial]));
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		await wrapper.vm.$nextTick();
		expect(wrapper.get(item).text()).toContain('250 / 610 (40%)');
		const newer = { ...initial, jsonString: JSON.stringify({ plexServerId: 17, deletedCount: 500, totalCount: 610, category: PlexServerDeletionCategory.Episodes }) };
		mock.onGet(BackgroundJobsPaths.getAllBackgroundJobsEndpoint()).reply(200, generateResultDTO([newer]));
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		expect(wrapper.get(item).text()).toContain('500 / 610 (81%)');
		expect(wrapper.get(item).text()).toContain('TV episodes');
		expect(wrapper.get(item).text()).toContain('Elapsed:');
		expect(wrapper.get('[data-cy="background-activity-button-badge"]').text()).toBe('1');
		jobs.setStatusJobUpdate({ ...initial, status: JobStatus.Failed });
		await wrapper.vm.$nextTick();
		expect(wrapper.find(item).exists()).toBe(false);
		expect(wrapper.find('[data-cy="background-activity-button-badge"]').exists()).toBe(false);
	});

	test('offers only deletion retry after reload and reports completion once', async () => {
		const server = { plexServerId: 17, serverName: 'Private' };
		const store = useServerStore();
		useSettingsStore().debugSettings.maskServerNames = true;
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexServerPaths.getPlexServerDeletionsEndpoint()).reply(200, generateResultDTO([server]));
		await subscribeSpyTo(store.setup()).onComplete();
		wrapper = await render();
		const failure = '[data-cy="server-deletion-failed-17"]';
		expect(wrapper.get(failure).text()).toContain('Could not finish deleting Plex server **MASKED**');
		expect(wrapper.get(failure).text()).not.toContain('Private');
		expect(wrapper.get(failure).findAll('[data-cy]')).toHaveLength(1);
		const response = Promise.withResolvers<[number, unknown]>();
		mock.onDelete(PlexServerPaths.deletePlexServerEndpoint(17)).reply(() => response.promise);
		const action = wrapper.get('[data-cy="retry-server-deletion-17"]');
		await action.trigger('click');
		await action.trigger('click');
		response.resolve([200, generateResultDTO({})]);
		await flushPromises();
		expect(mock.history.delete).toHaveLength(1);
		expect(wrapper.find(failure).exists()).toBe(false);
		const completed = generateJobStatusUpdate({
			jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Completed, data: server,
		});
		useBackgroundJobsStore().setStatusJobUpdate(completed);
		useBackgroundJobsStore().setStatusJobUpdate(completed);
		await wrapper.vm.$nextTick();
		expect(wrapper.find(failure).exists()).toBe(false);
		expect(notify).toHaveBeenCalledExactlyOnceWith({
			type: 'positive', message: 'Deleted Plex server **MASKED**',
		});
	});

	test('ignores unrelated job updates', async () => {
		wrapper = await render();
		useBackgroundJobsStore().setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.InspectPlexServerJob,
			jobStatus: JobStatus.Started,
			data: { plexServerIds: [12] },
		}));
		await wrapper.vm.$nextTick();

		expect(wrapper.find('[data-cy="background-activity-button-badge"]').exists()).toBe(false);
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(false);
		expect(wrapper.find('[data-cy="no-background-activity-button"]').exists()).toBe(true);
	});
});
