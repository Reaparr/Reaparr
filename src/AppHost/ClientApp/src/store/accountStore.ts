import { reactive, computed, toRefs } from 'vue';
import { acceptHMRUpdate, defineStore } from 'pinia';
import { defer, EMPTY, forkJoin, merge, type Observable, of, type Subscription } from 'rxjs';
import { catchError, concatMap, finalize, map, switchMap, tap } from 'rxjs/operators';
import type { CreatePlexAccountEndpointRequest, PlexAccountDTO } from '@dto';
import { JobTypes, RefreshDataType } from '@dto';
import { StoreNames, type ISetupResult, type ResultDTO } from '@interfaces';
import { plexAccountApi, plexServerApi } from '@api';
import { useBackgroundJobsStore, useLibraryStore, useServerStore, useSettingsStore, useSignalrStore } from '@store';
import { cloneDeep } from 'lodash-es';

export type AccessRefreshTarget = { scope: 'account' | 'server'; id: number };

interface IAccountStoreState {
	accounts: PlexAccountDTO[];
	accountsLoaded: boolean;
	pendingAccessRefresh: AccessRefreshTarget | null;
}

export const useAccountStore = defineStore(StoreNames.AccountStore, () => {
	const defaultState = {
		pendingAccessRefresh: null,
		accounts: [],
		accountsLoaded: false,
	};

	const state = reactive<IAccountStoreState>(cloneDeep(defaultState));

	const settingsStore = useSettingsStore();
	const serverStore = useServerStore();
	const libraryStore = useLibraryStore();
	const signalRStore = useSignalrStore();
	let refreshSubscription: Subscription | undefined;

	const telemetry = useTelemetry();
	const actions = {
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			refreshSubscription = merge(
				signalRStore.getRefreshNotification(RefreshDataType.PlexAccount),
				useBackgroundJobsStore().getJobInvalidation(JobTypes.InspectPlexServerJob),
			).pipe(concatMap(() => actions.refreshAccounts())).subscribe();

			return actions.refreshAccounts().pipe(
				map((result) => ({ name: StoreNames.AccountStore, isSuccess: result.isSuccess })),
			);
		},
		refreshAccounts() {
			return plexAccountApi.getAllPlexAccountsEndpoint().pipe(
				tap((result) => {
					if (result.isSuccess && result.value) {
						state.accounts = result.value;
						state.accountsLoaded = true;
					}
				}),
			);
		},
		updateAccountInStore(account: PlexAccountDTO) {
			const index = state.accounts.findIndex((x) => x.id === account.id);
			if (index !== -1) {
				state.accounts.splice(index, 1, account);
			}
		},
		refreshAccess(target: AccessRefreshTarget) {
			return defer(() => {
				if (state.pendingAccessRefresh) return EMPTY;

				state.pendingAccessRefresh = target;
				const pending = state.pendingAccessRefresh;
				return requestAccessRefresh(target).pipe(
					switchMap((result) => {
						if (!result.isSuccess && !result.value?.length) return of(result);

						return forkJoin([
							actions.refreshAccounts(),
							serverStore.refreshPlexServers(),
							libraryStore.refreshLibraries(),
						]).pipe(map(() => result));
					}),
					finalize(() => {
						if (state.pendingAccessRefresh === pending) state.pendingAccessRefresh = null;
					}),
				);
			});
		},
		/**
     * Creates a PlexAccount in the database, returns the new accountId and then also refreshes all the Plex Servers that are accessible
     * @param {PlexAccountDTO} account
     */
		createPlexAccount(account: CreatePlexAccountEndpointRequest): Observable<ResultDTO<PlexAccountDTO>> {
			return plexAccountApi.createPlexAccountEndpoint(account).pipe(
				switchMap((result) => {
					if (!result.isSuccess) {
						return of(result);
					}

					return forkJoin([actions.refreshAccounts(), serverStore.refreshPlexServers(), libraryStore.refreshLibraries()]).pipe(
						switchMap(() => of(result)),
					);
				}),
			);
		},
		updatePlexAccount(account: PlexAccountDTO): Observable<ResultDTO<PlexAccountDTO>> {
			return plexAccountApi
				.updatePlexAccountByIdEndpoint(account)
				.pipe(
					switchMap((result) => {
						if (!result.isSuccess) {
							return of(result);
						}

						return forkJoin([actions.refreshAccounts(), serverStore.refreshPlexServers(), libraryStore.refreshLibraries()]).pipe(
							switchMap(() => of(result)),
						);
					}),
				);
		},
		deleteAccount(accountId: number) {
			return plexAccountApi
				.deletePlexAccountByIdEndpoint(accountId)
				.pipe(switchMap((result) => {
					if (!result.isSuccess) return of(result);
					state.accounts = state.accounts.filter((account) => account.id !== accountId);
					return actions.refreshAccounts().pipe(
						map(() => result),
						catchError(() => of(result)),
					);
				}));
		},
		getAccount(id: number): PlexAccountDTO | undefined {
			return state.accounts.find((x) => x.id === id);
		},
		setActiveAccount(id: number) {
			settingsStore.generalSettings.activeAccountId = id;
		},
		getAccountDisplayName(id: number): string {
			const account = actions.getAccount(id);
			return settingsStore.displayName('account', id, account ? account.displayName || account.email : '**UNKNOWN**');
		},
		getAccountUserName(id: number): string {
			if (settingsStore.shouldMaskAccountNames) return settingsStore.debugSettings.aliasAccountNames ? '' : '**MASKED**';
			return actions.getAccount(id)?.username ?? '**UNKNOWN**';
		},
		/**
     * Checks if there is any enabled account that has access to the server
     * NOTE: This will only check enabled accounts
     * @param plexServerId
     */
		getHasAccountServerAccess(plexServerId: number): boolean {
			for (const account of state.accounts.filter((x) => x.isEnabled)) {
				if (account.plexServerAccess.includes(plexServerId)) {
					return true;
				}
			}

			return false;
		},
		/**
     * Checks if there is any enabled account that has access to the library.
     * @param plexLibraryId
     */
		getHasAccountLibraryAccess(plexLibraryId: number): boolean {
			for (const account of state.accounts.filter((x) => x.isEnabled)) {
				if (account.plexLibraryAccess.includes(plexLibraryId)) {
					return true;
				}
			}

			return false;
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function requestAccessRefresh({ scope, id }: AccessRefreshTarget) {
		if (scope === 'server') {
			telemetry.serverAccountsRefreshRequested(id);
			return plexServerApi.refreshPlexServerAccountsAccessEndpoint(id, { handleErrorsLocally: true });
		}

		telemetry.accountRefreshRequested(id);
		return plexAccountApi.refreshPlexAccountAccessEndpoint(id, { handleErrorsLocally: true });
	}

	// Getters
	const getters = {
		getAccounts: computed(() => state.accounts),
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useAccountStore, import.meta.hot));
}
