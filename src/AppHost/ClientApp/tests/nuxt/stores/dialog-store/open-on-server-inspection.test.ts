import { beforeAll, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, subscribeSpyTo } from '@services-test-base';
import { generateJobStatusUpdate } from '@factories';
import { JobStatus, JobTypes } from '@dto';
import { DialogType } from '@enums';
import { useBackgroundJobsStore, useDialogStore } from '@store';

describe('DialogStore.openOnServerInspection()', () => {
	baseVars();
	beforeAll(() => baseSetup());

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
