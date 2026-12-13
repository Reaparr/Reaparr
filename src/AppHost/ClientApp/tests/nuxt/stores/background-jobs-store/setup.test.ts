import { describe, beforeAll, test, expect, beforeEach } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { subscribeSpyTo, baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import { StoreNames, type ISetupResult } from '@interfaces';
import { useBackgroundJobsStore } from '@store';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { generateJobStatusUpdate } from '@factories';
import { JobStatus, JobTypes } from '@dto';
import { flushPromises } from '@vue/test-utils';

describe('BackgroundJobsStore.setup()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should return success and complete when setup is run', async () => {
		// Arrange
		const backgroundJobsStore = useBackgroundJobsStore();
		const setupResult: ISetupResult = {
			isSuccess: true,
			name: StoreNames.BackgroundJobsStore,
		};

		// Act
		const result = subscribeSpyTo(backgroundJobsStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
		expect(result.receivedComplete()).toEqual(true);
	});

	test('Should report failure when fetching background jobs fails', async () => {
		// Arrange
		const backgroundJobsStore = useBackgroundJobsStore();
		mock.onGet(BackgroundJobsPaths.getAllBackgroundJobsEndpoint()).reply(500, generateFailedResultDTO());
		const setupResult: ISetupResult = {
			isSuccess: false,
			name: StoreNames.BackgroundJobsStore,
		};

		// Act
		const result = subscribeSpyTo(backgroundJobsStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
		expect(result.receivedComplete()).toEqual(true);
	});

	const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
	const jobType = JobTypes.CheckAllConnectionsStatusByPlexServerJob;
	function update(id: string, jobStatus = JobStatus.Started, data = {}) {
		return generateJobStatusUpdate({ jobType, jobStatus, data, partial: { id } });
	}

	test('hydrates running fires silently and never replays completions to later subscribers', async () => {
		const jobs = useBackgroundJobsStore();
		const events = subscribeSpyTo(jobs.getJobStatusUpdate(jobType));
		mock.onGet(path).reply(200, generateResultDTO([update('a'), update('b'), update('past', JobStatus.Completed)]));
		await subscribeSpyTo(jobs.setup()).onComplete();
		expect([...jobs.running.keys()]).toEqual(['a', 'b']);
		expect(events.getValues()).toEqual([]);

		const completed = update('a', JobStatus.Completed);
		jobs.setStatusJobUpdate(completed);
		jobs.setStatusJobUpdate(completed);
		jobs.setStatusJobUpdate(update('a'));
		expect([...jobs.running.keys()]).toEqual(['b']);
		expect(events.getValues()).toEqual([completed]);
		expect(subscribeSpyTo(jobs.getJobStatusUpdate(jobType)).getValues()).toEqual([]);
	});

	test('merges starts, server details and terminal events received during a shared snapshot', async () => {
		const jobs = useBackgroundJobsStore();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		const first = subscribeSpyTo(jobs.setup());
		const second = subscribeSpyTo(jobs.setup());
		await flushPromises();
		expect(mock.history.get.filter((request) => request.url === path)).toHaveLength(1);
		jobs.setStatusJobUpdate(update('finished', JobStatus.Cancelled));
		jobs.setStatusJobUpdate(update('live'));
		const details = { plexServersWithConnectionIds: { 3: [8, 9] } };
		jobs.setStatusJobUpdate(update('live', JobStatus.Started, details));
		held.resolve([200, generateResultDTO([update('finished'), update('other')])]);
		await Promise.all([first.onComplete(), second.onComplete()]);
		expect([...jobs.running.keys()]).toEqual(['other', 'live']);
		expect(jobs.running.get('live')?.data).toEqual(details);
	});

	test('keeps state on failure but accepts an empty snapshot without manufacturing completion', async () => {
		const jobs = useBackgroundJobsStore();
		jobs.setStatusJobUpdate(update('running'));
		const events = subscribeSpyTo(jobs.getJobStatusUpdate(jobType));
		mock.onGet(path).reply(500, generateFailedResultDTO());
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		expect(jobs.synchronized).toBe(false);
		expect([...jobs.running.keys()]).toEqual(['running']);
		mock.onGet(path).reply(200, generateResultDTO([]));
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		expect(jobs.synchronized).toBe(true);
		expect(jobs.running.size).toBe(0);
		expect(events.getValues()).toEqual([]);
	});

	test.each([JobStatus.Completed, JobStatus.Failed, JobStatus.Cancelled])(
		'Should not resurrect a fire after a live %s during a retry', async (status) => {
			// Arrange
			const jobs = useBackgroundJobsStore();
			const first = update('first');
			const second = update('second');
			mock.onGet(path).reply(200, generateResultDTO([first, second]));
			await subscribeSpyTo(jobs.setup()).onComplete();
			const events = subscribeSpyTo(jobs.getJobStatusUpdate(jobType));
			mock.onGet(path).reply(200, generateResultDTO(null));
			await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
			expect(jobs.synchronized).toBe(false);
			expect([...jobs.running.values()]).toEqual([first, second]);
			const held = Promise.withResolvers<[number, unknown]>();
			mock.onGet(path).reply(() => held.promise);

			// Act
			const retry = subscribeSpyTo(jobs.setup());
			await flushPromises();
			const terminal = { ...first, status };
			jobs.setStatusJobUpdate(terminal);
			jobs.setStatusJobUpdate(terminal);
			jobs.setStatusJobUpdate(first);
			expect(jobs.synchronized).toBe(false);
			expect([...jobs.running.values()]).toEqual([second]);
			held.resolve([200, generateResultDTO([first, second])]);
			await retry.onComplete();

			// Assert
			expect(retry.getValues()).toEqual([{ name: StoreNames.BackgroundJobsStore, isSuccess: true }]);
			expect(jobs.synchronized).toBe(true);
			expect([...jobs.running.values()]).toEqual([second]);
			expect(events.getValues()).toEqual([terminal]);
			events.unsubscribe();
		},
	);

	test('Should not let a late failed startup overwrite a successful reconnect', async () => {
		// Arrange
		const jobs = useBackgroundJobsStore();
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		const startup = subscribeSpyTo(jobs.setup());
		await flushPromises();
		const current = update('current');
		mock.onGet(path).reply(200, generateResultDTO([current]));

		// Act
		const reconnect = subscribeSpyTo(jobs.reconcileAfterReconnect());
		await reconnect.onComplete();
		expect([...jobs.running.values()]).toEqual([current]);
		held.resolve([503, generateFailedResultDTO({ statusCode: 503 })]);
		await startup.onComplete();

		// Assert
		expect(mock.history.get.map(({ url }) => url)).toEqual([path, path]);
		expect(startup.getValues()).toEqual([{ name: StoreNames.BackgroundJobsStore, isSuccess: false }]);
		expect(reconnect.getValues()).toEqual([{ name: StoreNames.BackgroundJobsStore, isSuccess: true }]);
		expect(jobs.synchronized).toBe(true);
		expect([...jobs.running.values()]).toEqual([current]);
	});

	test('accepts a new scheduler firing even if the previous server used its ID', async () => {
		const jobs = useBackgroundJobsStore();
		jobs.setStatusJobUpdate(update('reused', JobStatus.Completed));
		mock.onGet(path).reply(200, generateResultDTO([update('reused')]));
		await subscribeSpyTo(jobs.reconcileAfterReconnect()).onComplete();
		expect(jobs.running.get('reused')?.status).toBe(JobStatus.Started);
	});

	test('discards an old session response and its completed IDs after reset', async () => {
		const jobs = useBackgroundJobsStore();
		jobs.setStatusJobUpdate(update('reused', JobStatus.Failed));
		const held = Promise.withResolvers<[number, unknown]>();
		mock.onGet(path).reply(() => held.promise);
		const old = subscribeSpyTo(jobs.setup());
		await flushPromises();
		jobs.$reset();
		mock.onGet(path).reply(200, generateResultDTO([update('reused')]));
		await subscribeSpyTo(jobs.setup()).onComplete();
		held.resolve([200, generateResultDTO([update('stale')])]);
		await old.onComplete();
		await flushPromises();
		expect([...jobs.running.keys()]).toEqual(['reused']);
	});
});
