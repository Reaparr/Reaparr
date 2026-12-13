import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent } from 'vue';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { generateFailedResultDTO, generateJobStatusUpdate, generateResultDTO } from '@mock';
import { JobStatus, JobTypes } from '@dto';
import { useBackgroundJobsStore, useDialogStore } from '@store';
import BackgroundActivityToggleButton from '@/components/Buttons/BackgroundActivityToggleButton.vue';
import messages from '@/lang/en-US.json';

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

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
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
		expect(dialog).toHaveBeenCalledExactlyOnceWith({ plexServersWithConnectionIds: { 7: [11, 12] } });
	});

	test('shows overall activity for a startup update with unknown server ids', async () => {
		const backgroundJobsStore = useBackgroundJobsStore();
		backgroundJobsStore.setStatusJobUpdate(generateJobStatusUpdate({
			jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob,
			jobStatus: JobStatus.Started,
			data: {},
		}));

		wrapper = await render();
		const openDialog = vi.spyOn(useDialogStore(), 'openCheckServerConnectionsDialog');

		expect(wrapper.find('[data-cy="background-activity-button-badge"]').text()).toBe('1');
		expect(wrapper.find('[data-cy="background-activity-button-loading"]').exists()).toBe(true);
		expect(wrapper.find(`[data-cy="${JobTypes.CheckAllConnectionsStatusByPlexServerJob}activity-button"]`).exists()).toBe(true);
		await wrapper.findComponent(itemSectionStub).trigger('click');
		expect(openDialog).toHaveBeenCalledExactlyOnceWith({ plexServersWithConnectionIds: {} });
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
