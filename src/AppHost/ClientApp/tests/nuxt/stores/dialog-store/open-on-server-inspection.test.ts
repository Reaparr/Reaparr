import { beforeAll, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateJobStatusUpdate } from '@factories';
import { JobStatus, JobTypes } from '@dto';
import { useBackgroundJobsStore, useDialogStore } from '@store';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { generateResultDTO } from '@mock';
import { flushPromises } from '@vue/test-utils';

describe('Background server inspections', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());

	test('Should recover running jobs without opening a dialog on reconnect', async () => {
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
		const reconciliation = subscribeSpyTo(jobs.reconcileAfterReconnect());
		await flushPromises();

		// Act
		held.resolve([200, generateResultDTO([original, recovered])]);
		await reconciliation.onComplete();
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();

		// Assert
		events.unsubscribe();
		expect([...jobs.running.keys()]).toEqual(['inspection', 'inspection-new']);
		expect(events.getValues()).toEqual([]);
	});
});
