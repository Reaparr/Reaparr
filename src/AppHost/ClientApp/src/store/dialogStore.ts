import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { concat, defer, from, merge, type Observable, of, Subject } from 'rxjs';
import { filter, map, switchMap, tap } from 'rxjs/operators';
import { JobStatus, JobTypes } from '@dto';
import { useBackgroundJobsStore } from '@store';
import { DialogType } from '@enums';
import { StoreNames, type IAccountDialog, type IAlert, type IConnectionDialog, type IDialogState, type IHelp, type ISetupResult } from '@interfaces';
import type {
	CheckAllConnectionStatusUpdateDTO,
	DownloadMediaDTO,
	FolderPathDTO,
	PlexMediaSlimDTO,
	IntegrationSummary,
	RefreshPlexAccountAccessRapportDTO,
} from '@dto';
import { cloneDeep } from 'lodash-es';


interface IDialogStoreState {
	dialogUpdate: Subject<IDialogState>;
}

export const useDialogStore = defineStore(StoreNames.DialogStore, () => {
	const defaultState: IDialogStoreState = {
		dialogUpdate: new Subject<IDialogState>(),
	};

	const state = reactive<IDialogStoreState>(cloneDeep(defaultState));

	const actions = {
		setup(): Observable<ISetupResult> {
			return of({ name: StoreNames.DialogStore, isSuccess: true });
		},
		closeDialog(name: DialogType, id?: number): void {
			state.dialogUpdate.next({ name, state: false, data: {} as unknown, id });
		},
		openDialog(name: DialogType, id?: number): void {
			state.dialogUpdate.next({ name, state: true, data: {} as unknown, id });
		},
		openOnServerInspection(): Observable<number[]> {
			const jobs = useBackgroundJobsStore();
			const recovered = jobs.getReconciled().pipe(
				switchMap((previous) => from(jobs.running.values()).pipe(
					filter((job) => {
						const prior = previous.get(job.id);
						return !prior || prior.jobStartTime !== job.jobStartTime || !Array.isArray(prior.data?.plexServerIds);
					}),
				)),
			);
			return concat(
				defer(() => from(jobs.running.values())),
				merge(jobs.getInspectPlexServerJobUpdate(JobStatus.Started), recovered),
			).pipe(
				filter((job) => job.jobType === JobTypes.InspectPlexServerJob),
				filter(({ data }) => Array.isArray(data?.plexServerIds)),
				map(({ data }): number[] => data.plexServerIds),
				tap((ids) => actions.openCheckServerConnectionsDialog({
					plexServersWithConnectionIds: Object.fromEntries(ids.map((id) => [id, []])),
				})),
			);
		},
		openCheckServerConnectionsDialog(data: CheckAllConnectionStatusUpdateDTO): void {
			state.dialogUpdate.next({ name: DialogType.CheckServerConnectionDialogName, state: true, data });
		},
		openAccountDialog(data: IAccountDialog): void {
			state.dialogUpdate.next({ name: DialogType.AccountDialog, state: true, data });
		},
		openDirectoryBrowserDialog(data: FolderPathDTO): void {
			state.dialogUpdate.next({ name: DialogType.DirectoryBrowserDialog, state: true, data });
		},
		openIntegrationDialog(data: IntegrationSummary | null): void {
			state.dialogUpdate.next({ name: DialogType.IntegrationDialog, state: true, data });
		},
		openIntegrationSetupDialog(closeIntegrationDialogOnClose = false): void {
			state.dialogUpdate.next({ name: DialogType.IntegrationSetupDialog, state: true, data: closeIntegrationDialogOnClose });
		},
		openServerSettingsDialog(plexServerId: number): void {
			state.dialogUpdate.next({ name: DialogType.ServerSettingsDialog, state: true, data: plexServerId });
		},
		openSyncServerMediaDialog(plexServerId?: number): void {
			state.dialogUpdate.next({ name: DialogType.SyncServerMediaDialog, state: true, data: plexServerId });
		},
		openDownloadTaskDetailsDialog(downloadTaskId: string): void {
			state.dialogUpdate.next({ name: DialogType.DownloadDetailsDialog, state: true, data: downloadTaskId });
		},
		openMediaConfirmationDownloadDialog(data: DownloadMediaDTO[]): void {
			state.dialogUpdate.next({ name: DialogType.MediaDownloadConfirmationDialog, state: true, data });
		},
		openMediaComparisonDetailsDialog(data: PlexMediaSlimDTO): void {
			state.dialogUpdate.next({ name: DialogType.MediaComparisonDetailsDialog, state: true, data });
		},
		openAddConnectionDialog(data: IConnectionDialog): void {
			state.dialogUpdate.next({ name: DialogType.AddConnectionDialog, state: true, data });
		},
		openRefreshPlexAccountAccessDialog(data: RefreshPlexAccountAccessRapportDTO[]): void {
			state.dialogUpdate.next({ name: DialogType.RefreshAccountAccessDialog, state: true, data });
		},
		openHelpInfoDialog(data: IHelp): void {
			state.dialogUpdate.next({ name: DialogType.HelpInfoDialog, state: true, data });
		},
		openAlertInfoDialog(alert: IAlert): void {
			state.dialogUpdate.next({ name: `${DialogType.AlertInfoDialog}-${alert.id}`, state: true, data: alert });
		},
		$reset() {
			Object.assign(state, cloneDeep(defaultState));
		},
	};
	const getters = {
		getDialogState: (): Observable<IDialogState> => {
			return state.dialogUpdate.asObservable();
		},
	};
	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useDialogStore, import.meta.hot));
}
