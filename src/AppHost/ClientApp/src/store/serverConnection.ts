import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, computed, toRefs } from 'vue';
import { merge, type Observable, of, type Subscription } from 'rxjs';
import { concatMap, finalize, map, switchMap, tap } from 'rxjs/operators';
import { get } from '@vueuse/core';
import type {
	CreatePlexServerConnectionEndpointRequest,
	PlexServerConnectionDTO,
	PlexServerStatusDTO,
	UpdatePlexServerConnectionEndpointRequest,
} from '@dto';
import { StoreNames, type ISetupResult } from '@interfaces';
import { plexServerApi, plexServerConnectionApi } from '@api';
import { JobTypes, RefreshDataType } from '@dto';
import { sortPlexServerConnections } from '@composables/common';
import { useBackgroundJobsStore, useServerStore, useSignalrStore } from '@store';
import { cloneDeep } from 'lodash-es';

interface IServerConnectionStoreState {
	serverConnections: PlexServerConnectionDTO[];
	connectionLoadingById: Record<number, boolean>;
}

export const useServerConnectionStore = defineStore(StoreNames.ServerConnectionStore, () => {
	const defaultState: IServerConnectionStoreState = {
		serverConnections: [],
		connectionLoadingById: {},
	};

	const state = reactive<IServerConnectionStoreState>(cloneDeep(defaultState));

	const signalRStore = useSignalrStore();
	const serverStore = useServerStore();
	let refreshSubscription: Subscription | undefined;

	const telemetry = useTelemetry();
	const actions = {
		setConnectionLoading(connectionId: number, isLoading: boolean) {
			state.connectionLoadingById[connectionId] = isLoading;
		},
		setConnectionsLoadingForServer(plexServerId: number, isLoading: boolean) {
			state.serverConnections
				.filter((connection) => connection.plexServerId === plexServerId)
				.forEach((connection) => {
					state.connectionLoadingById[connection.id] = isLoading;
				});
		},
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			refreshSubscription = merge(
				signalRStore.getRefreshNotification(RefreshDataType.PlexServerConnection),
				useBackgroundJobsStore().getJobInvalidation(JobTypes.CheckAllConnectionsStatusByPlexServerJob),
			).pipe(concatMap(() => actions.refreshPlexServerConnections())).subscribe();

			return fetchAndSetPlexServerConnections().pipe(
				switchMap((result) => of({
					name: StoreNames.ServerConnectionStore,
					isSuccess: !!result?.isSuccess,
				})),
			);
		},
		refreshPlexServerConnections(): Observable<PlexServerConnectionDTO[]> {
			return fetchAndSetPlexServerConnections().pipe(
				map(() => get(getters.getServerConnections)),
			);
		},
		checkServerConnection(plexServerConnectionId: number): Observable<PlexServerStatusDTO | null> {
			const connection = state.serverConnections.find((item) => item.id === plexServerConnectionId);
			telemetry.connectionTestRequested(plexServerConnectionId, connection);
			signalRStore.clearServerConnectionCheckStatusProgress(plexServerConnectionId);
			actions.setConnectionLoading(plexServerConnectionId, true);
			return plexServerConnectionApi.checkConnectionStatusByIdEndpoint(plexServerConnectionId).pipe(
				map((res) => {
					if (res.isSuccess && res.value) {
						const index = state.serverConnections.findIndex((x) => x.id === plexServerConnectionId);
						if (index === -1) {
							return res.value;
						}
						state.serverConnections[index]!.latestConnectionStatus = res.value;
					}
					return res?.value ?? null;
				}),
				finalize(() => actions.setConnectionLoading(plexServerConnectionId, false)),
			);
		},
		/**
     * Forces a recheck of all the server connections for the given server id
     * @param plexServerId
     */
		checkServerStatus(plexServerId: number) {
			telemetry.serverConnectionsTestRequested(plexServerId, state.serverConnections);
			for (const connection of state.serverConnections) {
				if (connection.plexServerId === plexServerId) signalRStore.clearServerConnectionCheckStatusProgress(connection.id);
			}
			actions.setConnectionsLoadingForServer(plexServerId, true);
			return plexServerConnectionApi.checkAllConnectionsStatusByPlexServerEndpoint(plexServerId).pipe(
				switchMap((response) => response.isSuccess ? actions.refreshPlexServerConnections() : of(response)),
				finalize(() => actions.setConnectionsLoadingForServer(plexServerId, false)),
			);
		},
		checkServerConnectionUrl: (connectionUrl: string) =>
			plexServerConnectionApi.validatePlexServerConnectionEndpoint({
				url: connectionUrl,
			}),
		createServerConnection: (data: CreatePlexServerConnectionEndpointRequest) => {
			telemetry.connectionCreateRequested(data);
			return plexServerConnectionApi.createPlexServerConnectionEndpoint(data).pipe(
				tap(({ isSuccess, value }) => {
					if (isSuccess && value && !serverStore.isDeleted(value.plexServerId)) {
						state.serverConnections.push(value);
					}
				}),
			);
		},
		updateServerConnection: (data: UpdatePlexServerConnectionEndpointRequest) => {
			telemetry.connectionUpdateRequested(data);
			return plexServerConnectionApi.updatePlexServerConnectionEndpoint(data).pipe(
				tap(({ isSuccess, value }) => {
					if (isSuccess && value) {
						const index = state.serverConnections.findIndex((x) => x.id === value.id);
						if (index !== -1 && value) {
							state.serverConnections.splice(index, 1, value);
						}
					}
				}),
			);
		},
		deleteServerConnection: (connectionId: number) => {
			const connection = state.serverConnections.find((item) => item.id === connectionId);
			telemetry.connectionDeleteRequested(connectionId, connection);
			return plexServerConnectionApi.deletePlexServerConnectionById(connectionId).pipe(
				tap(({ isSuccess }) => {
					if (isSuccess) {
						const index = state.serverConnections.findIndex((x) => x.id === connectionId);
						if (index !== -1) {
							state.serverConnections.splice(index, 1);
						}
					}
				}),
			);
		},
		setPreferredPlexServerConnection: (plexServerId: number, connectionId: number) => {
			telemetry.preferredConnectionChanged(plexServerId, connectionId);
			return plexServerApi
				.setPreferredPlexServerConnectionEndpoint(plexServerId, connectionId)
				.pipe(switchMap((response) => response.isSuccess ? serverStore.refreshPlexServer(plexServerId) : of(response)));
		},
		/**
     * Evicts a deleted server's connections and their loading state so stale connection
     * IDs are removed immediately instead of waiting for the next authoritative refresh.
     */
		removeServerConnections(plexServerId: number): void {
			const removedIds = state.serverConnections
				.filter((connection) => connection.plexServerId === plexServerId)
				.map((connection) => connection.id);
			if (removedIds.length === 0) return;
			state.serverConnections = state.serverConnections.filter((connection) => connection.plexServerId !== plexServerId);
			for (const id of removedIds) Reflect.deleteProperty(state.connectionLoadingById, id);
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function fetchAndSetPlexServerConnections() {
		return plexServerConnectionApi.getAllPlexServerConnectionsEndpoint().pipe(
			tap((serverConnections) => {
				if (serverConnections.isSuccess) {
					state.serverConnections = (serverConnections.value ?? []).filter((row) => !serverStore.isDeleted(row.plexServerId));
				}
			}),
		);
	}
	const getters = {
		getServerConnectionsByServerId: (plexServerId = 0): PlexServerConnectionDTO[] =>
			sortPlexServerConnections(
				state.serverConnections.filter((connection) => (plexServerId > 0 ? connection.plexServerId === plexServerId : false)),
			),
		getServerConnection: (connectionId: number) => state.serverConnections.find((x) => x.id === connectionId),
		getConnectionLoading: (connectionId: number) => state.connectionLoadingById[connectionId] ?? false,
		isAnyConnectionLoadingForServer: (plexServerId: number) =>
			state.serverConnections
				.filter((connection) => connection.plexServerId === plexServerId)
				.some((connection) => state.connectionLoadingById[connection.id] ?? false),
		isServerInspectionRunning: (plexServerId: number) => {
			for (const job of useBackgroundJobsStore().running.values()) {
				if (job.jobType === JobTypes.InspectPlexServerJob && job.data?.plexServerIds?.includes(plexServerId)) return true;
			}
			return false;
		},
		getServerConnections: computed((): PlexServerConnectionDTO[] => state.serverConnections),
		isServerConnected: (plexServerId = 0) =>
			state.serverConnections
				.filter((x) => x.plexServerId === plexServerId)
				.some((x) => x.latestConnectionStatus?.isSuccessful ?? false),
		IsUrlExisting: (
			url: string,
		): {
			plexServerId: number;
			connectionId: number;
		} => {
			const connection = state.serverConnections.find((x) => x.url === url);
			return connection
				? { plexServerId: connection.plexServerId, connectionId: connection.id }
				: {
						plexServerId: 0,
						connectionId: 0,
					};
		},
	};
	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useServerConnectionStore, import.meta.hot));
}
