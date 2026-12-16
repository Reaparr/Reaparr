import { defineStore, acceptHMRUpdate } from 'pinia';
import { reactive, computed, toRefs } from 'vue';
import { merge, type Observable, of, type Subscription } from 'rxjs';
import { catchError, concatMap, map, switchMap, tap } from 'rxjs/operators';
import type { PlexServerDTO } from '@dto';
import { StoreNames, type ISetupResult } from '@interfaces';
import { plexServerApi } from '@api';
import { JobTypes, RefreshDataType, SortDirection } from '@dto';
import { cloneDeep, orderBy } from 'lodash-es';
import { useAlertStore, useBackgroundJobsStore, useServerConnectionStore, useSettingsStore, useSignalrStore } from '@store';
import { getSortOrder } from '@composables';

interface IServerStoreState {
	servers: PlexServerDTO[];
}

export const useServerStore = defineStore(StoreNames.ServerStore, () => {
	const defaultState: IServerStoreState = {
		servers: [],
	};

	const state = reactive<IServerStoreState>(cloneDeep(defaultState));

	const serverConnectionStore = useServerConnectionStore();
	const settingsStore = useSettingsStore();
	const signalRStore = useSignalrStore();
	let refreshSubscription: Subscription | undefined;

	// Actions
	const telemetry = useTelemetry();
	const actions = {
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			refreshSubscription = merge(
				signalRStore.getRefreshNotification(RefreshDataType.PlexServer),
				useBackgroundJobsStore().getJobInvalidation(JobTypes.InspectPlexServerJob),
			).pipe(concatMap(() => actions.refreshPlexServers())).subscribe();

			return fetchAndSetPlexServers().pipe(
				map((result) => ({
					name: StoreNames.ServerStore,
					isSuccess: !!result?.isSuccess,
				})),
				catchError(() => of({ name: StoreNames.ServerStore, isSuccess: false })),
			);
		},
		refreshPlexServer(serverId: number) {
			return plexServerApi.getPlexServerByIdEndpoint(serverId).pipe(
				tap((result) => {
					if (result.isSuccess && result.value) {
						const i = state.servers.findIndex((x) => x.id === serverId);
						if (i > -1) {
							state.servers.splice(i, 1, result.value);
						}
					}
				}),
			);
		},
		/**
     * Forces a refresh of all the PlexServers currently in store by fetching it from the API.
     */
		refreshPlexServers() {
			return fetchAndSetPlexServers().pipe(map(() => [...state.servers]));
		},
		setServerAlias(serverId: number, serverAlias: string) {
			telemetry.serverAliasChanged(serverId);
			return plexServerApi
				.setServerAlias(serverId, {
					serverAlias,
				})
				.pipe(switchMap((response) => response.isSuccess ? settingsStore.refreshSettings() : of(response)));
		},
		setServerEnabled(serverId: number, isEnabled: boolean) {
			telemetry.serverEnabledChanged(serverId, isEnabled);
			return plexServerApi
				.setServerEnabledEndpoint(serverId, { isEnabled }, { handleErrorsLocally: true })
				.pipe(
					tap((response) => {
						if (!response.isSuccess) {
							useAlertStore().showAlert({
								id: 0,
								title: 'Unable to change server availability',
								text: response.errors.map((error) => error.message).join('\n'),
							});
						}
						if (response.isSuccess && response.value) {
							const i = state.servers.findIndex((x) => x.id === serverId);
							if (i > -1) {
								state.servers.splice(i, 1, response.value);
							}
						}
					}),
				);
		},
		setServerOwned(serverId: number, owned: boolean) {
			telemetry.serverOwnershipChanged(serverId, owned);
			return plexServerApi
				.setServerOwnedEndpoint(serverId, {
					isOwned: owned,
				})
				.pipe(
					tap((response) => {
						if (response.isSuccess && response.value) {
							const i = state.servers.findIndex((x) => x.id === serverId);
							if (i > -1) {
								state.servers.splice(i, 1, response.value);
							}
						}
					}),
				);
		},
		deleteServer(serverId: number) {
			telemetry.serverDeleteRequested(serverId);
			return plexServerApi.deletePlexServerEndpoint(serverId).pipe(
				tap((response) => {
					if (response.isSuccess) {
						state.servers = state.servers.filter((x) => x.id !== serverId);
					}
				}),
			);
		},
		setServerPaused(serverId: number, paused: boolean) {
			telemetry.serverPausedChanged(serverId, paused);
			const request$ = paused
				? plexServerApi.pausePlexServerDownloadsEndpoint(serverId)
				: plexServerApi.resumePlexServerDownloadsEndpoint(serverId);

			return request$.pipe(
				switchMap((response) => response.isSuccess ? actions.refreshPlexServer(serverId) : of(response)),
			);
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function fetchAndSetPlexServers() {
		return plexServerApi.getAllPlexServersEndpoint().pipe(
			tap((plexServers) => {
				if (plexServers.isSuccess) {
					state.servers = plexServers?.value ?? [];
				}
			}),
		);
	}

	// Getters
	const getters = {
		getServer: (serverId: number): PlexServerDTO | null => {
			return state.servers.find((x) => x.id === serverId) ?? null;
		},
		getServers: (serverIds: number[] = []): PlexServerDTO[] => {
			if (serverIds.length === 0) {
				return state.servers.map((x) => getters.getServer(x.id)).filter((x) => !!x) ?? [];
			}
			return serverIds.map((x) => getters.getServer(x)).filter((x) => !!x) ?? [];
		},
		getVisibleServers: computed((): PlexServerDTO[] => {
			const servers = getters.getServers().filter((x) => x.isEnabled);
			return orderBy(servers, [(x) => x.owned, (x) => x.name.toLocaleLowerCase()], [
				getSortOrder(SortDirection.Desc),
				getSortOrder(SortDirection.Asc),
			]);
		}),
		getDisabledServers: computed((): PlexServerDTO[] => getters.getServers().filter((x) => !x.isEnabled)),
		getServerName: (serverId: number): string => {
			const server = getters.getServer(serverId);
			const name = server ? settingsStore.getServerSettings(server.machineIdentifier)?.plexServerName || server.name : '**UNKNOWN**';
			return settingsStore.displayName('server', serverId, name);
		},
		getServerStatus: (plexServerId: number): boolean | null => {
			const connections = serverConnectionStore.getServerConnectionsByServerId(plexServerId);
			if (connections.some((connection) => connection.latestConnectionStatus?.isSuccessful)) return true;
			if (connections.length > 0 && connections.every((connection) => connection.latestConnectionStatus != null)) return false;
			return null;
		},
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useServerStore, import.meta.hot));
}
