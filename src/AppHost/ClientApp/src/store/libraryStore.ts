import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { defer, forkJoin, merge, type Observable, of, type Subscription } from 'rxjs';
import { concatMap, map, switchMap, tap, catchError } from 'rxjs/operators';
import { get } from '@vueuse/core';
import {
	JobTypes,
	type LibrarySyncProgressDTO,
	type LibrarySyncJobQueueDTO,
	LibrarySyncJobStatus,
	type PlexLibraryDTO,
	PlexMediaType,
	type PlexServerDTO,
} from '@dto';
import { StoreNames, type IServerStats, type ISetupResult } from '@interfaces';
import { plexLibraryApi } from '@api';
import { RefreshDataType, SortDirection } from '@dto';
import { LibrarySyncWaitingReason } from '@enums';
import {
	useAccountStore,
	useAlertStore,
	useBackgroundJobsStore,
	useMediaOverviewStore,
	useServerConnectionStore,
	useServerStore,
	useSettingsStore,
	useSignalrStore,
} from '@store';
import { cloneDeep, orderBy } from 'lodash-es';
import Log from 'consola';
import { getSortOrder } from '@composables';

interface ILibraryStoreState {
	libraries: PlexLibraryDTO[];
	syncQueues: LibrarySyncJobQueueDTO[];
	progress: LibrarySyncProgressDTO[];
}

export const useLibraryStore = defineStore(StoreNames.LibraryStore, () => {
	const defaultState: ILibraryStoreState = {
		libraries: [], syncQueues: [], progress: [],
	};

	const state = reactive<ILibraryStoreState>(cloneDeep(defaultState));

	const serverStore = useServerStore();
	const settingsStore = useSettingsStore();
	const signalRStore = useSignalrStore();
	const serverConnectionStore = useServerConnectionStore();
	const backgroundJobsStore = useBackgroundJobsStore();
	let refreshSubscription: Subscription | undefined;

	const telemetry = useTelemetry();
	let syncQueueRevision = 0;
	let appliedSyncQueueRevision = 0;
	const localSyncQueueRevisions = new Map<number, number>();
	const deletedLibraries = new Map<number, number>();
	const actions = {
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			refreshSubscription = merge(
				merge(
					signalRStore.getRefreshNotification(RefreshDataType.PlexLibrary),
					backgroundJobsStore.getJobInvalidation(JobTypes.InspectPlexServerJob),
				).pipe(concatMap(() => actions.refreshLibraries())),
				signalRStore.getRefreshNotification(RefreshDataType.PlexLibrarySyncStatus)
					.pipe(concatMap(() => actions.refreshLibrarySyncStatus())),
				backgroundJobsStore.getLibrarySyncJobUpdate()
					.pipe(switchMap(() => actions.refreshLibrarySyncStatus())),
			).subscribe();

			return forkJoin([fetchLibraries(), actions.refreshLibrarySyncStatus()]).pipe(map(([result]) => ({
				name: StoreNames.LibraryStore, isSuccess: result.isSuccess,
			})));
		},
		updateSyncQueue(queue: LibrarySyncJobQueueDTO): void {
			if (serverStore.isDeleted(queue.plexServerId)) return;
			const revision = ++syncQueueRevision;
			localSyncQueueRevisions.set(queue.plexLibraryId, revision);
			// A local update protects only its library; other snapshot rows may still advance.
			const index = state.syncQueues.findIndex((x) => x.plexLibraryId === queue.plexLibraryId);
			if (index > -1) {
				state.syncQueues.splice(index, 1, queue);
			} else {
				state.syncQueues.push(queue);
			}
		},
		updateLibraryProgress(progress: LibrarySyncProgressDTO): void {
			if (deletedLibraries.has(progress.plexLibraryId)) return;
			const index = state.progress.findIndex((x) => x.plexLibraryId === progress.plexLibraryId);
			if (index > -1) {
				state.progress.splice(index, 1, progress);
			} else {
				state.progress.push(progress);
			}
		},
		refreshLibraries(): Observable<PlexLibraryDTO[]> {
			return fetchLibraries().pipe(map(() => get(getters.getLibraries())));
		},
		refreshLibrary(libraryId: number) {
			return plexLibraryApi.getPlexLibraryByIdEndpoint(libraryId).pipe(map(({ isSuccess, value }) => {
				if (isSuccess && value) {
					return value;
				}
				return null;
			}), tap((library) => actions.updateLibrary(library)));
		},
		refreshLibrarySyncStatus(): Observable<LibrarySyncJobQueueDTO[]> {
			return defer(() => {
				const revision = ++syncQueueRevision;
				return plexLibraryApi.getLibrarySyncStatusEndpoint().pipe(
					map(({ isSuccess, value }) => {
						if (isSuccess && revision > appliedSyncQueueRevision) {
							appliedSyncQueueRevision = revision;
							const snapshot = value ?? [];
							const newerLocalLibraryIds = new Set<number>();
							for (const [libraryId, localRevision] of localSyncQueueRevisions) {
								if (localRevision > revision)
									newerLocalLibraryIds.add(libraryId);
							}
							state.syncQueues = [
								...snapshot.filter((queue) => !serverStore.isDeleted(queue.plexServerId) && !newerLocalLibraryIds.has(queue.plexLibraryId)),
								...state.syncQueues.filter((queue) => newerLocalLibraryIds.has(queue.plexLibraryId)),
							];
							for (const [libraryId, localRevision] of localSyncQueueRevisions) {
								if (localRevision <= revision)
									localSyncQueueRevisions.delete(libraryId);
							}
						}
						return [...state.syncQueues];
					}),
					catchError((error) => {
						Log.error('Failed to refresh library sync status', error);
						return of([...state.syncQueues]);
					}),
				);
			});
		},
		/**
     * Re-syncs a library by re-requesting all media from the Plex server.
     * @param libraryId
     * @param forceMediaRefresh Whether to replace all stored media entries before rebuilding the library.
     */
		reSyncLibrary(libraryId: number, forceMediaRefresh = false): Observable<LibrarySyncJobQueueDTO | null> {
			telemetry.libraryRefreshRequested(libraryId, forceMediaRefresh);
			return plexLibraryApi.refreshLibraryMediaEndpoint(libraryId, {
				forceLibrarySync: true,
				forceMediaRefresh,
			}).pipe(
				tap(({ isSuccess, value }) => {
					if (isSuccess && value) {
						actions.updateSyncQueue(value);
					}
				}),
				map(({ isSuccess, value }) => isSuccess && value ? value : null),
			);
		},
		cancelLibrarySync(libraryId: number) {
			telemetry.librarySyncCancelRequested(libraryId);
			return plexLibraryApi.cancelLibrarySyncEndpoint(libraryId).pipe(
				tap(({ isSuccess }) => {
					const queue = isSuccess ? getters.getLibrarySyncQueue(libraryId) : null;
					if (queue?.status === LibrarySyncJobStatus.Queued) {
						actions.updateSyncQueue({ ...queue, status: LibrarySyncJobStatus.Cancelled });
					}
				}),
				switchMap((response) =>
					response.isSuccess
						? actions.refreshLibrarySyncStatus().pipe(map(() => response))
						: of(response),
				),
			);
		},
		updateDefaultDestination(libraryId: number, folderPathId: number): void {
			telemetry.libraryDestinationChanged(libraryId, folderPathId);
			plexLibraryApi.setPlexLibraryDefaultDestinationByIdEndpoint(libraryId, folderPathId).subscribe((result) => {
				if (result.isSuccess) {
					const index = state.libraries.findIndex((x) => x.id === libraryId);
					if (index > -1) {
						const updated = {
							...(state.libraries[index] as PlexLibraryDTO), defaultDestinationId: folderPathId,
						} as PlexLibraryDTO;
						state.libraries.splice(index, 1, updated);
					}
				}
			});
		},
		setLibraryEnabled(libraryId: number, isEnabled: boolean): Observable<PlexLibraryDTO | null> {
			telemetry.libraryEnabledChanged(libraryId, isEnabled);
			return plexLibraryApi.setLibraryEnabledEndpoint(libraryId, { isEnabled }, { handleErrorsLocally: true }).pipe(
				switchMap((response) => {
					if (!response.isSuccess) {
						useAlertStore().showAlert({
							id: 0,
							title: 'Unable to change library availability',
							text: response.errors.map((error) => error.message).join('\n'),
						});
					}
					if (response.isSuccess && response.value) {
						const mediaOverviewStore = useMediaOverviewStore();
						const library = response.value;
						actions.updateLibrary(library);

						if (!isEnabled && mediaOverviewStore.libraryId === library.id && !mediaOverviewStore.isDetailView) {
							mediaOverviewStore.clearLibraryMediaData(library.id);
						}

						return actions.refreshLibrarySyncStatus().pipe(
							switchMap(() => {
								if (isEnabled && mediaOverviewStore.libraryId === library.id && !getters.getIsLibrarySyncing(library.id)) {
									return mediaOverviewStore.initializeLibrary(library.id).pipe(map(() => library));
								}

								return of(library);
							}),
						);
					}
					return of(null);
				}),
			);
		},
		updateLibrary(library?: PlexLibraryDTO | null): void {
			if (!library) {
				Log.error('Library was invalid, cannot update store.', library);
				return;
			}
			if (serverStore.isDeleted(library.plexServerId)) return;
			const i = state.libraries.findIndex((x) => x.id === library.id);
			if (i > -1) {
				// We freeze library here as it doesn't have to be Vue reactive.
				state.libraries.splice(i, 1, Object.freeze(library));
				return;
			}
			state.libraries.push(Object.freeze(library));
		},
		/**
     * Evicts a deleted server's libraries and their sync state so stale library IDs are
     * removed immediately instead of waiting for the next authoritative refresh.
     */
		removeServerLibraries(serverId: number): void {
			for (const library of state.libraries) {
				if (library.plexServerId === serverId) deletedLibraries.set(library.id, serverId);
			}
			for (const queue of state.syncQueues) {
				if (queue.plexServerId === serverId) deletedLibraries.set(queue.plexLibraryId, serverId);
			}
			state.libraries = state.libraries.filter((library) => library.plexServerId !== serverId);
			state.syncQueues = state.syncQueues.filter((queue) => queue.plexServerId !== serverId);
			state.progress = state.progress.filter((progress) => !deletedLibraries.has(progress.plexLibraryId));
			for (const libraryId of deletedLibraries.keys()) localSyncQueueRevisions.delete(libraryId);
		},
		restoreServerLibraries(serverId: number): void {
			for (const [libraryId, owner] of deletedLibraries) {
				if (owner === serverId) deletedLibraries.delete(libraryId);
			}
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			appliedSyncQueueRevision = ++syncQueueRevision;
			localSyncQueueRevisions.clear();
			deletedLibraries.clear();
			Object.assign(state, cloneDeep(defaultState));
		},
	};
	function getServerConnectivity(plexServerId: number): boolean | null {
		if (serverStore.getServerStatus(plexServerId)) {
			return true;
		}

		const connections = serverConnectionStore.getServerConnectionsByServerId(plexServerId);
		if (connections.length === 0 || connections.some((connection) => {
			const status = connection.latestConnectionStatus;
			return typeof status?.isSuccessful !== 'boolean';
		})) {
			return null;
		}

		return false;
	}

	function fetchLibraries() {
		return plexLibraryApi.getAllPlexLibrariesEndpoint().pipe(tap(({ isSuccess, value }) => {
			if (!isSuccess) return;
			const previousCount = deletedLibraries.size;
			state.libraries = (value ?? []).filter((library) => {
				if (!serverStore.isDeleted(library.plexServerId)) return true;
				deletedLibraries.set(library.id, library.plexServerId);
				return false;
			});
			if (deletedLibraries.size !== previousCount) useAccountStore().removeDeletedAccess();
		}));
	}

	const getters = {
		/**
     * Get a queue item for a library.
     */
		getLibrarySyncQueue: (libraryId: number): LibrarySyncJobQueueDTO | null =>
			state.syncQueues.find((x) => x.plexLibraryId === libraryId) ?? null,
		/**
     * Get the currently processing queue item for a server.
     */
		getProcessingLibrarySyncQueue: (plexServerId: number): LibrarySyncJobQueueDTO | null =>
			state.syncQueues.find((x) => x.plexServerId === plexServerId && x.status === LibrarySyncJobStatus.Processing) ?? null,
		/**
     * Explain why a queued library is waiting.
     */
		getLibrarySyncWaitingReason: (libraryId: number): LibrarySyncWaitingReason => {
			const queue = getters.getLibrarySyncQueue(libraryId);
			if (!queue || queue.status !== LibrarySyncJobStatus.Queued) {
				return LibrarySyncWaitingReason.Waiting;
			}

			const serverConnectivity = getServerConnectivity(queue.plexServerId);
			if (serverConnectivity === false) {
				return LibrarySyncWaitingReason.Offline;
			}

			if (getters.getProcessingLibrarySyncQueue(queue.plexServerId)) {
				return LibrarySyncWaitingReason.Busy;
			}

			return LibrarySyncWaitingReason.Waiting;
		},
		/**
     * Get the enabled Plex libraries
     * @param plexServerId
     */
		getLibrariesByServerId: (plexServerId: number) =>
			state.libraries.filter((y) => y.plexServerId === plexServerId && y.isEnabled),
		/**
     * Gets all the Plex libraries regardless of enabled/disabled state
     * @param plexServerId
     */
		getAllLibrariesByServerId: (plexServerId: number) =>
			state.libraries.filter((y) => y.plexServerId === plexServerId),
		getServerStats: (plexServerId: number): IServerStats => {
			const mediaTypes = [PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.PhotoAlbum, PlexMediaType.MusicArtist, PlexMediaType.OtherVideos];
			const libraries = orderBy(
				state.libraries.filter((library) =>
					library.plexServerId === plexServerId
					&& mediaTypes.includes(library.type)),
				[(library) => mediaTypes.indexOf(library.type), (library) => library.title.toLocaleLowerCase()],
				getSortOrder(SortDirection.Asc),
			);
			let mediaSize = 0;
			let movieCount = 0;
			let tvShowCount = 0;
			let seasonCount = 0;
			let episodeCount = 0;
			let photoCount = 0;
			let musicTrackCount = 0;
			let otherVideoCount = 0;
			let enabledLibraryCount = 0;
			let hasIndexedData = false;
			let hasUnindexedEnabledLibraries = false;

			// Negative metadata sentinels must not subtract from known inventory totals.
			for (const library of libraries) {
				if (library.type === PlexMediaType.Movie || library.type === PlexMediaType.TvShow) {
					mediaSize += Math.max(0, library.mediaSize);
				}
				hasIndexedData ||= !!library.syncedAt;
				if (library.isEnabled) {
					enabledLibraryCount++;
					hasUnindexedEnabledLibraries ||= !library.syncedAt;
				}

				if (library.type === PlexMediaType.Movie) {
					movieCount += Math.max(0, library.count);
				} else if (library.type === PlexMediaType.TvShow) {
					tvShowCount += Math.max(0, library.count);
					seasonCount += Math.max(0, library.seasonCount);
					episodeCount += Math.max(0, library.episodeCount);
				} else if (library.type === PlexMediaType.PhotoAlbum) {
					photoCount += Math.max(0, library.photoImageCount);
				} else if (library.type === PlexMediaType.MusicArtist) {
					musicTrackCount += Math.max(0, library.musicTrackCount);
				} else if (library.type === PlexMediaType.OtherVideos) {
					otherVideoCount += Math.max(0, library.otherVideoCount);
				}
			}

			return {
				libraries,
				mediaSize,
				movieCount,
				tvShowCount,
				seasonCount,
				episodeCount,
				photoCount,
				musicTrackCount,
				otherVideoCount,
				hasIndexedData,
				status: enabledLibraryCount === 0
					? 'no-enabled-libraries'
					: hasUnindexedEnabledLibraries
						? hasIndexedData ? 'partial' : 'not-indexed'
						: 'complete',
			};
		},
		isDeleted: (libraryId: number): boolean => deletedLibraries.has(libraryId),
		getLibrary: (libraryId: number): PlexLibraryDTO | null => state.libraries.find((x) => x.id === libraryId) ?? null,
		getLibraries: (libraryIds: number[] = []): PlexLibraryDTO[] => {
			if (libraryIds.length === 0) {
				return state.libraries.map((x) => getters.getLibrary(x.id)).filter((x) => !!x);
			}
			return libraryIds.map((x) => getters.getLibrary(x)).filter((x) => !!x);
		},
		getServerByLibraryId: (libraryId: number): PlexServerDTO | null => {
			const library = state.libraries.find((x) => x.id === libraryId) ?? null;
			if (library) {
				return serverStore.getServer(library.plexServerId);
			}
			return null;
		},
		getLibraryName: (libraryId: number): string => settingsStore.displayName('library', libraryId, getters.getLibrary(libraryId)?.title ?? ''),
		getLibraryProgress: (libraryId: number): LibrarySyncProgressDTO | null => {
			return state.progress.find((x) => x.plexLibraryId === libraryId) ?? null;
		},
		getIsLibrarySyncing: (libraryId: number): boolean => {
			return state.syncQueues.some((x) => x.plexLibraryId === libraryId && x.status === LibrarySyncJobStatus.Processing);
		},
		getLibrarySyncQueueGrouped: (plexServerId?: number, terminalCutoff?: Date): ILibrarySyncProgress[] => {
			return state.syncQueues
				.filter((queue) => plexServerId === undefined || queue.plexServerId === plexServerId)
				.filter((queue) => {
					const isTerminal = [LibrarySyncJobStatus.Completed, LibrarySyncJobStatus.Failed, LibrarySyncJobStatus.Cancelled].includes(queue.status);
					return !isTerminal || terminalCutoff === undefined || (!!queue.completedAt && Date.parse(queue.completedAt) >= terminalCutoff.getTime());
				})
				.reduce<ILibrarySyncProgress[]>((acc, queue) => {
					const progress = state.progress.find((p) => p.plexLibraryId === queue.plexLibraryId);
					const isTerminal = [LibrarySyncJobStatus.Completed, LibrarySyncJobStatus.Failed, LibrarySyncJobStatus.Cancelled].includes(queue.status);
					const queueWithProgress: LibrarySyncJobQueueDTO & Partial<LibrarySyncProgressDTO> = queue.status === LibrarySyncJobStatus.Queued
						? {
								...queue,
								percentage: undefined,
								isComplete: false,
								timeRemaining: undefined,
							}
						: {
								...queue,
								...progress,
								percentage: isTerminal ? 100 : progress?.percentage,
								isComplete: isTerminal || progress?.isComplete,
							};
					const existing = acc.find((x) => x.serverId === queue.plexServerId);
					if (existing) {
						existing.progress.push(queueWithProgress);
					} else {
						acc.push({
							serverId: queue.plexServerId, progress: [queueWithProgress],
						});
					}
					return acc;
				}, []);
		},
	};
	return {
		...toRefs(state), ...actions, ...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useLibraryStore, import.meta.hot));
}

interface ILibrarySyncProgress {
	serverId: number;
	progress: (LibrarySyncJobQueueDTO & Partial<LibrarySyncProgressDTO>)[];
}
