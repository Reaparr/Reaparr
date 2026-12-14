import { beforeAll, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateJobStatusUpdate } from '@factories';
import { JobStatus, JobTypes } from '@dto';
import { DialogType } from '@enums';
import { useBackgroundJobsStore, useDialogStore } from '@store';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { generateResultDTO } from '@mock';
import { flushPromises } from '@vue/test-utils';

describe('DialogStore.openOnServerInspection()', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());

	test('Should re-evaluate active inspections after reconnect without reopening existing jobs', async () => {
		// Arrange
		mock = getAxiosMock();
		setActivePinia(createPinia());
		const jobs = useBackgroundJobsStore();
		const dialogs = useDialogStore();
		const events = subscribeSpyTo(dialogs.getDialogState());
		const inspection = (plexServerIds: number[], id: string) => generateJobStatusUpdate({
			jobType: JobTypes.InspectPlexServerJob, jobStatus: JobStatus.Started, data: { plexServerIds }, partial: { id },
		});
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		const original = inspection([4], 'inspection');
		const recovered = inspection([7, 9], 'inspection-new');
		jobs.setStatusJobUpdate(original);
		const ids = subscribeSpyTo(dialogs.openOnServerInspection());
		const reconciliation = subscribeSpyTo(jobs.reconcileAfterReconnect());
		await flushPromises();
		expect(ids.getValues()).toEqual([[4]]);

		// Act
		held.resolve([200, generateResultDTO([original, recovered])]);
		await reconciliation.onComplete();
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();

		// Assert
		ids.unsubscribe();
		events.unsubscribe();
		expect(ids.getValues()).toEqual([[4], [7, 9]]);
		expect(events.getValues()).toEqual([
			{ name: DialogType.CheckServerConnectionDialogName, state: true, data: { plexServersWithConnectionIds: { 4: [] } } },
			{ name: DialogType.CheckServerConnectionDialogName, state: true, data: { plexServersWithConnectionIds: { 7: [], 9: [] } } },
		]);
	});
	test('Should open for replayed and live inspection starts only while subscribed', () => {
		// Arrange
		setActivePinia(createPinia());
		const jobs = useBackgroundJobsStore();
		const dialogs = useDialogStore();
		const events = subscribeSpyTo(dialogs.getDialogState());
		const inspection = (jobStatus: JobStatus, plexServerIds: number[]) => generateJobStatusUpdate({
			jobType: JobTypes.InspectPlexServerJob, jobStatus, data: { plexServerIds },
		});
		jobs.setStatusJobUpdate(inspection(JobStatus.Started, [4, 7]));

		// Act
		const ids = subscribeSpyTo(dialogs.openOnServerInspection());
		jobs.setStatusJobUpdate(inspection(JobStatus.Completed, [4]));
		jobs.setStatusJobUpdate(inspection(JobStatus.Started, [7, 9]));
		ids.unsubscribe();
		jobs.setStatusJobUpdate(inspection(JobStatus.Started, [10]));
		events.unsubscribe();

		// Assert
		expect(ids.getValues()).toEqual([[4, 7], [7, 9]]);
		expect(events.getValues()).toEqual([
			{ name: DialogType.CheckServerConnectionDialogName, state: true, data: { plexServersWithConnectionIds: { 4: [], 7: [] } } },
			{ name: DialogType.CheckServerConnectionDialogName, state: true, data: { plexServersWithConnectionIds: { 7: [], 9: [] } } },
		]);
	});
});
