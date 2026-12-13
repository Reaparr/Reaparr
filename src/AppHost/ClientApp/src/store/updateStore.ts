import { acceptHMRUpdate, defineStore } from 'pinia';
import { concatMap, defer, finalize, of, type Observable, switchMap, tap } from 'rxjs';
import { updateApi } from '@api';
import type { ReleaseNoteDTO } from '@api/generated/data-contracts';
import { RefreshDataType } from '@api/generated/data-contracts';
import { StoreNames, type ISetupResult } from '@interfaces';
import { cloneDeep } from 'lodash-es';
import { useSignalrStore } from '@store';

interface IUpdateStoreState {
	isChecking: boolean;
	updateCheckError: 'rate-limited' | 'unavailable' | null;
	hasUpdateAvailable: boolean;
	newestVersion: string;
	releaseNotes: ReleaseNoteDTO[];
	downloadProgress: number;
	isDownloading: boolean;
	isApplyingUpdate: boolean;
}

export const useUpdateStore = defineStore(StoreNames.UpdateStore, () => {
	const defaultState: IUpdateStoreState = {
		isChecking: false,
		updateCheckError: null,
		hasUpdateAvailable: false,
		newestVersion: '?',
		releaseNotes: [],
		downloadProgress: 0,
		isDownloading: false,
		isApplyingUpdate: false,
	};

	const state = reactive<IUpdateStoreState>(cloneDeep(defaultState));
	const signalrStore = useSignalrStore();
	let checkGeneration = 0;

	const actions = {
		setup(): Observable<ISetupResult> {
			signalrStore
				.getRefreshNotification(RefreshDataType.UpdateAvailable)
				.pipe(concatMap(() => actions.checkForUpdate()))
				.subscribe();

			signalrStore.getAppUpdateDownloadProgress().subscribe((data) => {
				state.downloadProgress = data.percentage;
			});

			return actions.checkForUpdate().pipe(switchMap(() => of({ name: StoreNames.UpdateStore, isSuccess: true })));
		},
		checkForUpdate() {
			return defer(() => {
				const generation = ++checkGeneration;
				state.isChecking = true;
				return updateApi.checkForUpdateEndpoint().pipe(
					tap(({ isSuccess, value, statusCode }) => {
						if (generation !== checkGeneration) return;
						if (!isSuccess || !value) {
							state.updateCheckError = statusCode === 429 ? 'rate-limited' : 'unavailable';
							return;
						}
						state.updateCheckError = null;
						state.hasUpdateAvailable = value.isUpdateAvailable;
						state.newestVersion = value.newestVersion;
						state.releaseNotes = value.releaseNotes;
					}),
					finalize(() => {
						if (generation === checkGeneration) state.isChecking = false;
					}),
				);
			});
		},
		downloadUpdate() {
			state.isDownloading = true;
			state.downloadProgress = 0;
			return updateApi.downloadUpdateEndpoint().pipe(
				finalize(() => {
					state.isDownloading = false;
				}),
			);
		},
		applyUpdate() {
			state.isApplyingUpdate = true;
			return updateApi.applyUpdateEndpoint().pipe(
				finalize(() => {
					state.isApplyingUpdate = false;
				}),
			);
		},
		downloadAndApplyUpdate() {
			state.isDownloading = true;
			state.isApplyingUpdate = false;
			state.downloadProgress = 0;
			return updateApi.downloadUpdateEndpoint().pipe(
				switchMap((downloadResult) => {
					if (!downloadResult.isSuccess) {
						return of(downloadResult);
					}
					state.isApplyingUpdate = true;
					return updateApi.applyUpdateEndpoint();
				}),
				finalize(() => {
					state.isDownloading = false;
					state.isApplyingUpdate = false;
				}),
			);
		},
		$reset() {
			checkGeneration++;
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	const getters = {
		isUpdateAvailable: computed(() => state.hasUpdateAvailable),
		releaseNotes: computed(() => state.releaseNotes),
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useUpdateStore, import.meta.hot));
}
