import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { type Observable, of, Subject } from 'rxjs';
import type { AccessRefreshTarget } from '@store';
import { DialogType } from '@enums';
import { StoreNames, type IAccountDialog, type IAlert, type IConnectionDialog, type IDialogState, type IHelp, type ISetupResult } from '@interfaces';
import type {
	CheckAllConnectionStatusUpdateDTO,
	DownloadMediaDTO,
	FolderPathDTO,
	PlexMediaSlimDTO,
	IntegrationSummary,
} from '@dto';
import { cloneDeep } from 'lodash-es';
import type { DownloadOrigin } from '@composables/telemetry/ITelemetry';

export type ConnectionCheckScope = (CheckAllConnectionStatusUpdateDTO & { pendingJobIds?: string[]; failed?: boolean }) | { accountId: number };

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
		openCheckServerConnectionsDialog(data: ConnectionCheckScope): void {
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
		openMediaConfirmationDownloadDialog(downloadMedias: DownloadMediaDTO[], origin: DownloadOrigin): void {
			state.dialogUpdate.next({ name: DialogType.MediaDownloadConfirmationDialog, state: true, data: { downloadMedias, origin } });
		},
		openMediaComparisonDetailsDialog(data: PlexMediaSlimDTO): void {
			state.dialogUpdate.next({ name: DialogType.MediaComparisonDetailsDialog, state: true, data });
		},
		openAddConnectionDialog(data: IConnectionDialog): void {
			state.dialogUpdate.next({ name: DialogType.AddConnectionDialog, state: true, data });
		},
		openRefreshPlexAccountAccessDialog(data: AccessRefreshTarget | null): void {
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
