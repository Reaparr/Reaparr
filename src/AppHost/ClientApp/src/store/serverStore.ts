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
	const updatedServers = new Map<number, { revision: number; server: PlexServerDTO; ownedThrough?: number; enabledThrough?: number }>();
	const scheduleChanges = new Map<number, number>();
	let scheduleTimer: ReturnType<typeof setTimeout> | undefined;
	let nextTransitionAt = Infinity;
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
			return defer(() => {
				const revision = ++listRevision;
				const requestedAt = Date.now();
				return plexServerApi.getPlexServerByIdEndpoint(serverId).pipe(
					tap(({ isSuccess, value }) => {
						if (!isSuccess || !value || revision <= appliedListRevision) return;
						const index = state.servers.findIndex((x) => x.id === value.id);
						if (index === -1) return;
						state.servers.splice(index, 1, reconcileServer(value, revision, requestedAt));
						scheduleTransitionCheck();
					}),
				);
			});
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
			const session = refreshSubscription;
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
						if (response.isSuccess && response.value && session === refreshSubscription)
							applyServerChange(response.value, 'isEnabled');
					}),
				);
		},
		setServerOwned(serverId: number, owned: boolean) {
			telemetry.serverOwnershipChanged(serverId, owned);
			const session = refreshSubscription;
			return plexServerApi
				.setServerOwnedEndpoint(serverId, {
					isOwned: owned,
				})
				.pipe(
					tap((response) => {
						if (response.isSuccess && response.value && session === refreshSubscription)
							applyServerChange(response.value, 'owned');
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
						map((refresh) => {
							if (!response.isSuccess || refresh?.isSuccess) return response;
							return { ...refresh, isSuccess: false, refreshFailed: true };
						}),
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
			clearTimeout(scheduleTimer);
			scheduleChanges.clear();
			nextTransitionAt = Infinity;
			updatedServers.clear();
			appliedListRevision = ++listRevision;
			changedDuringSnapshot = undefined;
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	// A settings write only confirms its own field, not a simultaneous pause or schedule change.
	function applyServerChange(value: PlexServerDTO, field: 'owned' | 'isEnabled') {
		const server = state.servers.find((x) => x.id === value.id);
		if (!server) return;
		server[field] = value[field];
		const update = updatedServers.get(value.id) ?? { revision: appliedListRevision, server };
		if (field === 'owned') update.ownedThrough = listRevision;
		else update.enabledThrough = listRevision;
		updatedServers.set(value.id, update);
	}

	function reconcileServer(server: PlexServerDTO, revision: number, requestedAt: number) {
		const update = updatedServers.get(server.id);
		if (update && update.revision > revision) return update.server;
		// Preserve confirmed changes only for reads already in flight when the write finished.
		const ownedThrough = update?.ownedThrough ?? 0;
		const enabledThrough = update?.enabledThrough ?? 0;
		if (update && ownedThrough >= revision) server.owned = update.server.owned;
		if (update && enabledThrough >= revision) server.isEnabled = update.server.isEnabled;
		if (revision > appliedListRevision || ownedThrough >= revision || enabledThrough >= revision)
			updatedServers.set(server.id, { revision, server, ownedThrough, enabledThrough });
		else if (update) updatedServers.delete(server.id);

		const change = server.downloadScheduleStatus?.nextChangeAt;
		const at = change ? Date.parse(change) : NaN;
		if (at > requestedAt) scheduleChanges.set(server.id, at);
		else scheduleChanges.delete(server.id);
		return server;
	}

	function fetchAndSetPlexServers() {
		return defer(() => {
			const revision = ++listRevision;
			const requestedAt = Date.now();
			return plexServerApi.getAllPlexServersEndpoint().pipe(
				tap(({ isSuccess, value }) => {
					if (revision <= appliedListRevision || !isSuccess || !Array.isArray(value)) return;
					appliedListRevision = revision;
					const present = new Set<number>();
					const servers: PlexServerDTO[] = [];
					for (const server of value) {
						if (deletedServers.has(server.id)) continue;
						present.add(server.id);
						servers.push(reconcileServer(server, revision, requestedAt));
					}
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
					scheduleTransitionCheck();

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
		if (deletedServers.has(serverId)) return;
		deletedServers.add(serverId);
		pendingDeletes.delete(serverId);
		if (missingServers.delete(serverId)) return;
		evictServerData(serverId);
		const index = state.servers.findIndex((server) => server.id === serverId);
		if (index !== -1) {
			state.servers.splice(index, 1);
			scheduleTransitionCheck();
		}
	}

	function evictServerData(serverId: number) {
		updatedServers.delete(serverId);
		scheduleChanges.delete(serverId);
		useLibraryStore().removeServerLibraries(serverId);
		useAccountStore().removeDeletedAccess();
		serverConnectionStore.removeServerConnections(serverId);
		useDownloadStore().removeServerDownloads(serverId);
	}

	function scheduleTransitionCheck() {
		let target = Infinity;
		for (const at of scheduleChanges.values()) target = Math.min(target, at);
		const now = Date.now();
		if (target === nextTransitionAt && target > now) return;
		clearTimeout(scheduleTimer);
		nextTransitionAt = target;
		if (target !== Infinity)
			scheduleTimer = setTimeout(refreshDueServers, Math.min(target - now, maxTimeoutDelay));
	}

	function refreshDueServers() {
		nextTransitionAt = Infinity;
		const now = Date.now();
		let singleId: number | undefined;
		let multiple = false;
		for (const [id, at] of scheduleChanges) {
			if (at > now) continue;
			scheduleChanges.delete(id);
			if (singleId !== undefined) multiple = true;
			singleId = id;
		}
		// Keep independent deadlines armed even if the request fails or the tab slept.
		scheduleTransitionCheck();
		if (singleId === undefined) return;
		const request: Observable<unknown> = multiple ? fetchAndSetPlexServers() : actions.refreshPlexServer(singleId);
		refreshSubscription?.add(request.subscribe({ error: () => undefined }));
	}

	// Getters
	const getters = {
		isDeleted: (serverId: number): boolean => deletedServers.has(serverId) || missingServers.has(serverId),
		getServer: (serverId: number): PlexServerDTO | null => {
			return state.servers.find((x) => x.id === serverId) ?? null;
		},
		getServers: (serverIds: number[] = []): PlexServerDTO[] => {
			if (serverIds.length === 0) return [...state.servers];
			return serverIds.map((x) => getters.getServer(x)).filter((x) => !!x);
		},
		getVisibleServers: computed((): PlexServerDTO[] => {
			const servers = state.servers.filter((x) => x.isEnabled);
			return orderBy(servers, [(x) => x.owned, (x) => x.name.toLocaleLowerCase()], [
				getSortOrder(SortDirection.Desc),
				getSortOrder(SortDirection.Asc),
			]);
		}),
		getDisabledServers: computed((): PlexServerDTO[] => state.servers.filter((x) => !x.isEnabled)),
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
