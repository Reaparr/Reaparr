import { defineStore, acceptHMRUpdate } from 'pinia';
import { reactive, computed, toRefs } from 'vue';
import { defer, merge, type Observable, of, type Subscription, throwError } from 'rxjs';
import { catchError, finalize, map, startWith, switchMap, tap } from 'rxjs/operators';
import type { DeletePlexServerJobUpdateDTO, PlexServerDTO, PlexServerDeletionDTO } from '@dto';
import { StoreNames, type ISetupResult } from '@interfaces';
import { plexServerApi } from '@api';
import { JobStatus, JobTypes, RefreshDataType, SortDirection } from '@dto';
import { cloneDeep, orderBy } from 'lodash-es';
import { useAccountStore, useAlertStore, useBackgroundJobsStore, useDownloadStore, useLibraryStore, useServerConnectionStore, useSettingsStore, useSignalrStore } from '@store';
import { getSortOrder } from '@composables';

interface IServerStoreState {
	servers: PlexServerDTO[];
	deletions: PlexServerDeletionDTO[];
	deletionSyncFailed: boolean;
}

export const useServerStore = defineStore(StoreNames.ServerStore, () => {
	const defaultState: IServerStoreState = {
		servers: [],
		deletions: [],
		deletionSyncFailed: false,
	};

	const state = reactive<IServerStoreState>(cloneDeep(defaultState));

	const serverConnectionStore = useServerConnectionStore();
	const settingsStore = useSettingsStore();
	const signalRStore = useSignalrStore();
	let refreshSubscription: Subscription | undefined;
	let deletionJobSubscription: Subscription | undefined;
	let restoreRefreshSubscription: Subscription | undefined;
	const deletedServers = new Set<number>();
	const missingServers = new Set<number>();
	const pendingDeletes = new Map<number, number>();
	let listRevision = 0;
	let appliedListRevision = 0;
	let changedDuringSnapshot: Set<number> | undefined;
	const scheduleTransitionTimers = new Map<number, ReturnType<typeof setTimeout>>();
	const maxTimeoutDelay = 2_147_483_647;

	// Actions
	const telemetry = useTelemetry();
	const actions = {
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			deletionJobSubscription?.unsubscribe();
			const backgroundJobsStore = useBackgroundJobsStore();

			refreshSubscription = merge(
				signalRStore.getRefreshNotification(RefreshDataType.PlexServer),
				backgroundJobsStore.getJobInvalidation(JobTypes.InspectPlexServerJob),
			).pipe(switchMap(() => fetchAndSetPlexServers())).subscribe();

			// Deletion activity must not hold up startup or fetch all servers on each job update.
			deletionJobSubscription = backgroundJobsStore.getJobStatusUpdate(JobTypes.DeletePlexServerJob)
				.subscribe(({ data, status }) => applyDeletion(data, status));

			// Global setup subscribes after SignalR connects. Listen for live events before then.
			return defer(() => {
				deletionJobSubscription?.add(backgroundJobsStore.getReconnect().pipe(
					startWith(undefined),
					switchMap(() => actions.refreshDeletions()),
				).subscribe());
				return fetchAndSetPlexServers();
			}).pipe(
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
							scheduleTransitionCheck(result.value);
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
		getServerLocation(serverId: number) {
			return plexServerApi.getPlexServerLocationEndpoint(serverId, { handleErrorsLocally: true });
		},
		getServerCapabilities(serverId: number, cachedOnly = false) {
			return plexServerApi.getPlexServerCapabilitiesEndpoint(serverId, { cachedOnly }, { handleErrorsLocally: true });
		},
		refreshDeletions() {
			const changed = new Set<number>();
			changedDuringSnapshot = changed;
			return plexServerApi.getPlexServerDeletionsEndpoint({ handleErrorsLocally: true }).pipe(
				tap((result) => {
					if (changedDuringSnapshot !== changed) return;
					changedDuringSnapshot = undefined;
					state.deletionSyncFailed = !result.isSuccess || !Array.isArray(result.value);
					if (!state.deletionSyncFailed && result.value) {
						state.deletions = [
							...result.value.filter((x) => !changed.has(x.plexServerId)),
							...state.deletions.filter((x) => changed.has(x.plexServerId)),
						];
						for (const deletion of state.deletions) removeDeletedServer(deletion.plexServerId);
					}
				}),
			);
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
								scheduleTransitionCheck(response.value);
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
								scheduleTransitionCheck(response.value);
							}
						}
					}),
				);
		},
		deleteServer(serverId: number) {
			telemetry.serverDeleteRequested(serverId);
			const failed = state.deletions.find((x) => x.plexServerId === serverId);
			return defer(() => {
				pendingDeletes.set(serverId, Infinity);
				return plexServerApi.deletePlexServerEndpoint(serverId, { handleErrorsLocally: true });
			}).pipe(
				finalize(() => {
					// A list started during scheduling can still omit a rolled-back server.
					if (pendingDeletes.has(serverId)) pendingDeletes.set(serverId, listRevision);
				}),
				tap((response) => {
					if (!response.isSuccess) return;
					removeDeletedServer(serverId);
					// An early failure event replaces the original entry before acceptance arrives.
					if (failed) {
						changedDuringSnapshot?.add(serverId);
						state.deletions = state.deletions.filter((x) => x !== failed);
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
				catchError((error) =>
					actions.refreshPlexServer(serverId).pipe(
						catchError(() => of(null)),
						switchMap(() => throwError(() => error)),
					),
				),
				switchMap((response) =>
					actions.refreshPlexServer(serverId).pipe(
						catchError(() => of(null)),
						map(() => response),
					),
				),
			);
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			deletionJobSubscription?.unsubscribe();
			restoreRefreshSubscription?.unsubscribe();
			restoreRefreshSubscription = undefined;
			deletedServers.clear();
			missingServers.clear();
			pendingDeletes.clear();
			clearScheduleTransitionTimers();
			appliedListRevision = ++listRevision;
			changedDuringSnapshot = undefined;
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function fetchAndSetPlexServers() {
		return defer(() => {
			const revision = ++listRevision;
			return plexServerApi.getAllPlexServersEndpoint().pipe(
				tap(({ isSuccess, value }) => {
					if (revision <= appliedListRevision || !isSuccess || !Array.isArray(value)) return;
					appliedListRevision = revision;
					const present = new Set(value.map((server) => server.id));
					const servers = deletedServers.size || pendingDeletes.size ? value.filter((server) => !deletedServers.has(server.id)) : value;
					for (const [id, through] of pendingDeletes) {
						if (revision > through) pendingDeletes.delete(id);
					}
					for (const server of state.servers) {
						if (present.has(server.id)) continue;
						if (pendingDeletes.has(server.id)) {
							servers.push(server);
							continue;
						}
						missingServers.add(server.id);
						evictServerData(server.id);
					}
					state.servers = servers;
					syncScheduleTransitionTimers(servers);

					// Another client's scheduling attempt may have rolled back after the last list.
					let restored = false;
					for (const id of missingServers) {
						if (!present.has(id)) continue;
						missingServers.delete(id);
						useLibraryStore().restoreServerLibraries(id);
						restored = true;
					}
					if (restored) {
						const libraries = useLibraryStore();
						restoreRefreshSubscription?.unsubscribe();
						restoreRefreshSubscription = merge(
							libraries.refreshLibraries(),
							libraries.refreshLibrarySyncStatus(),
							useAccountStore().refreshAccounts(),
							serverConnectionStore.refreshPlexServerConnections(),
							useDownloadStore().fetchDownloadList(),
						).pipe(finalize(() => {
							restoreRefreshSubscription = undefined;
						})).subscribe();
					}
				}),
			);
		});
	}

	function applyDeletion(data: DeletePlexServerJobUpdateDTO | null, status: JobStatus) {
		if (!data?.plexServerId || status === JobStatus.Cancelled) return;
		const { plexServerId, serverName } = data;
		changedDuringSnapshot?.add(plexServerId);
		state.deletions = state.deletions.filter((x) => x.plexServerId !== plexServerId);
		if (status === JobStatus.Failed) state.deletions.push({ plexServerId, serverName });
		removeDeletedServer(plexServerId);
	}

	function removeDeletedServer(serverId: number) {
		clearScheduleTransitionTimer(serverId);
		if (deletedServers.has(serverId)) return;
		deletedServers.add(serverId);
		pendingDeletes.delete(serverId);
		if (missingServers.delete(serverId)) return;
		evictServerData(serverId);
		const index = state.servers.findIndex((server) => server.id === serverId);
		if (index !== -1) state.servers.splice(index, 1);
	}

	function evictServerData(serverId: number) {
		clearScheduleTransitionTimer(serverId);
		useLibraryStore().removeServerLibraries(serverId);
		useAccountStore().removeDeletedAccess();
		serverConnectionStore.removeServerConnections(serverId);
		useDownloadStore().removeServerDownloads(serverId);
	}

	function clearScheduleTransitionTimer(serverId: number) {
		clearTimeout(scheduleTransitionTimers.get(serverId));
		scheduleTransitionTimers.delete(serverId);
	}

	function clearScheduleTransitionTimers() {
		for (const serverId of [...scheduleTransitionTimers.keys()]) clearScheduleTransitionTimer(serverId);
	}

	function syncScheduleTransitionTimers(servers: PlexServerDTO[]) {
		const present = new Set(servers.map((server) => server.id));
		for (const serverId of [...scheduleTransitionTimers.keys()]) {
			if (!present.has(serverId)) clearScheduleTransitionTimer(serverId);
		}
		for (const server of servers) scheduleTransitionCheck(server);
	}

	function scheduleTransitionCheck(server: PlexServerDTO) {
		clearScheduleTransitionTimer(server.id);
		const nextChangeAt = server.downloadScheduleStatus?.nextChangeAt;
		if (!nextChangeAt) return;
		const target = Date.parse(nextChangeAt);
		if (!Number.isFinite(target) || target <= Date.now()) return;

		const arm = () => {
			const remaining = target - Date.now();
			if (remaining > maxTimeoutDelay) {
				scheduleTransitionTimers.set(server.id, setTimeout(arm, maxTimeoutDelay));
				return;
			}
			scheduleTransitionTimers.set(server.id, setTimeout(() => {
				scheduleTransitionTimers.delete(server.id);
				actions.refreshPlexServer(server.id).subscribe({
					error: () => clearScheduleTransitionTimer(server.id),
				});
			}, Math.max(0, remaining)));
		};
		arm();
	}

	// Getters
	const getters = {
		isDeleted: (serverId: number): boolean => deletedServers.has(serverId) || missingServers.has(serverId),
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
