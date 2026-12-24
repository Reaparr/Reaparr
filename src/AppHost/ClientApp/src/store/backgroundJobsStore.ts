import Log from 'consola';
import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { defer, merge, type Observable, of, Subject } from 'rxjs';
import { catchError, filter, finalize, map, shareReplay, takeUntil } from 'rxjs/operators';
import { StoreNames, type ISetupResult } from '@interfaces';
import type {
	DeletePlexServerJobUpdateDTO,
	InspectPlexServerJobUpdateDTO,
	JobStatusUpdateDTO as ApiJobStatusUpdateDTO, LibraryComparisonCompletedDTO,
} from '@dto';
import {
	JobStatus,
	JobTypes,
} from '@dto';
import type { JobStatusUpdateDTO } from '@api';
import { backgroundJobsApi } from '@api';

interface IBackgroundJobsStore {
	running: Map<string, JobStatusUpdateDTO>;
	synchronized: boolean | null;
}

export const useBackgroundJobsStore = defineStore(StoreNames.BackgroundJobsStore, () => {
	const state = reactive<IBackgroundJobsStore>({ running: new Map(), synchronized: null });
	let live = new Subject<JobStatusUpdateDTO>();
	let reconnected = new Subject<void>();
	let reconciled = new Subject<ReadonlyMap<string, JobStatusUpdateDTO>>();
	const reset = new Subject<void>();
	const finished = new Set<string>();
	let pending: Observable<ISetupResult> | null = null;

	// Actions
	const actions = {
		setup(): Observable<ISetupResult> {
			return defer(() => pending ?? synchronize());
		},
		reconcileAfterReconnect(): Observable<ISetupResult> {
			return defer(() => {
				// A restarted scheduler can reuse fire IDs from a previous connection.
				finished.clear();
				// Feature snapshots can recover independently, even if the scheduler read fails.
				const request = synchronize();
				reconnected.next();
				return request;
			});
		},

		setStatusJobUpdate(update: ApiJobStatusUpdateDTO) {
			if (!update.id || finished.has(update.id)) return;
			const event = { ...update, data: parseJobUpdateData(update) };
			if (update.status === JobStatus.Started) {
				const current = state.running.get(update.id);
				// The connection check supplies its server IDs after the initial start.
				if (current && (update.jsonString === '{}' || current.jsonString === update.jsonString)) return;
				if (current && update.jobType === JobTypes.DeletePlexServerJob
					&& current.data?.deletedCount > ((event.data as DeletePlexServerJobUpdateDTO | null)?.deletedCount ?? 0)) return;
				state.running.set(update.id, event);
				if (current && (update.jobType !== JobTypes.DeletePlexServerJob || current.data?.plexServerId)) return;
			} else if (update.status === JobStatus.Completed || update.status === JobStatus.Cancelled || update.status === JobStatus.Failed) {
				state.running.delete(update.id);
				finished.add(update.id);
				if (finished.size > 512) finished.delete(finished.values().next().value!);
			} else {
				return;
			}
			live.next(event);
		},

		$reset() {
			reset.next();
			live.complete();
			reconnected.complete();
			reconciled.complete();
			live = new Subject<JobStatusUpdateDTO>();
			reconnected = new Subject<void>();
			reconciled = new Subject<ReadonlyMap<string, JobStatusUpdateDTO>>();
			state.running.clear();
			state.synchronized = null;
			finished.clear();
			pending = null;
		},
	};

	function synchronize(): Observable<ISetupResult> {
		const initial = new Map(state.running);
		const request: Observable<ISetupResult> = backgroundJobsApi.getAllBackgroundJobsEndpoint().pipe(
			takeUntil(reset),
			map(({ isSuccess, value }) => {
				if (pending !== request) return { name: StoreNames.BackgroundJobsStore, isSuccess: false };
				if (!isSuccess || !Array.isArray(value)) {
					state.synchronized = false;
					Log.warn('Could not refresh running background jobs');
					return { name: StoreNames.BackgroundJobsStore, isSuccess: false };
				}
				const running = new Map<string, JobStatusUpdateDTO>();
				for (const row of value) {
					if (!row.id || row.status !== JobStatus.Started || finished.has(row.id)) continue;
					const current = state.running.get(row.id);
					const data = parseJobUpdateData(row);
					const keepDetails = current && current.jobType === row.jobType && current.jobStartTime === row.jobStartTime
						&& (row.jsonString === '{}' || (row.jobType === JobTypes.DeletePlexServerJob
							&& current.data?.deletedCount > ((data as DeletePlexServerJobUpdateDTO | null)?.deletedCount ?? 0)));
					running.set(row.id, keepDetails ? current : { ...row, data });
				}
				// Keep starts and richer payloads received while the HTTP request was in flight.
				for (const [id, job] of state.running) {
					if (initial.get(id) !== job) running.set(id, job);
				}
				const previous = state.running;
				state.running = running;
				state.synchronized = true;
				reconciled.next(previous);
				return { name: StoreNames.BackgroundJobsStore, isSuccess: true };
			}),
			catchError((error) => {
				if (pending === request) state.synchronized = false;
				Log.error('Failed to refresh running background jobs', error);
				return of({ name: StoreNames.BackgroundJobsStore, isSuccess: false });
			}),
			finalize(() => {
				if (pending === request) pending = null;
			}),
			shareReplay({ bufferSize: 1, refCount: true }),
		);
		pending = request;
		return request;
	}

	function parseJobUpdateData(update: ApiJobStatusUpdateDTO): unknown {
		const jsonString = update.jsonString?.trim();
		if (!jsonString) {
			return null;
		}

		try {
			return JSON.parse(jsonString);
		} catch (e) {
			Log.warn('Invalid background job payload', update.id, e);
			return null;
		}
	}

	// Getters
	const getters = {
		getJobStatusUpdate: (jobType: JobTypes, status: JobStatus | null = null): Observable<JobStatusUpdateDTO> =>
			live.pipe(filter((x) => x.jobType === jobType && (status === null || x.status === status))),
		getJobInvalidation: (jobType: JobTypes) =>
			merge(reconnected, getters.getJobStatusUpdate(jobType, JobStatus.Completed)),
		getReconnect: () => reconnected.asObservable(),
		getReconciled: () => reconciled.asObservable(),
		getInspectPlexServerJobUpdate: (status: JobStatus | null = null): Observable<JobStatusUpdateDTO<InspectPlexServerJobUpdateDTO>> =>
			getters.getJobStatusUpdate(JobTypes.InspectPlexServerJob, status),

		getLibrarySyncJobUpdate: (status: JobStatus | null = null): Observable<JobStatusUpdateDTO<unknown>> =>
			getters.getJobStatusUpdate(JobTypes.LibrarySyncJob, status),
		getLibraryComparisonJobUpdate: (status: JobStatus | null = null): Observable<JobStatusUpdateDTO<LibraryComparisonCompletedDTO>> =>
			getters.getJobStatusUpdate(JobTypes.LibraryComparisonJob, status),
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useBackgroundJobsStore, import.meta.hot));
}
