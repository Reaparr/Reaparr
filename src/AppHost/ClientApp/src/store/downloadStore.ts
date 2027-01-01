import Log from 'consola';
import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, computed, toRefs } from 'vue';
import { concatMap, finalize, map, switchMap, tap } from 'rxjs/operators';
import type { Observable, Subscription } from 'rxjs';
import { defer, of } from 'rxjs';
import { clone, cloneDeep, keyBy, merge, sum, values } from 'lodash-es';
import { StoreNames, type IDownloadsSelection, type IPTreeTableSelectionKeys, type ISetupResult } from '@interfaces';
import type {
	BaseResultDTO,
	CreateDownloadTasksRequest,
	DownloadPreviewContainerDTO,
	DownloadPreviewRequest,
	DownloadPatchMessagePackDTO,
	DownloadProgressDTO,
	DownloadSnapshotDTO,
	PlexServerDTO,
	ServerDownloadProgressDTO,
} from '@dto';
import { DownloadActions, DownloadStatus, RefreshDataType } from '@dto';
import { downloadApi } from '@api';
import { translateDownloadNotification } from '@composables';
import { useServerStore, useSettingsStore, useSignalrStore } from '@store';
import type { DownloadOrigin } from '@composables/telemetry/ITelemetry';

interface IDownloadsStoreState {
	initialSnapshot: 'loading' | 'failed' | 'ready';
	serverDownloads: ServerDownloadProgressDTO[];
	selected: IDownloadsSelection[];
	latestPatchSequenceByServer: Record<number, number>;
}

interface PendingDownloadPatch {
	patch: DownloadPatchMessagePackDTO;
	wasApplied: boolean;
}

interface PendingDownloadSnapshot {
	patches: PendingDownloadPatch[];
}

type FileProgress = Pick<DownloadProgressDTO, 'id' | 'status' | 'dataReceived' | 'dataTotal' | 'downloadSpeed'>;

interface ServerQueueProgress {
	received: number;
	total: number;
	activeId: string | null;
	speeds: number[];
}

const EMPTY_SELECTION_KEYS: IPTreeTableSelectionKeys = Object.freeze({});

export const useDownloadStore = defineStore(StoreNames.DownloadStore, () => {
	const defaultState: IDownloadsStoreState = {
		initialSnapshot: 'loading',
		serverDownloads: [], selected: [], latestPatchSequenceByServer: {},
	};

	const state = reactive<IDownloadsStoreState>(cloneDeep(defaultState));
	let pendingSnapshot: PendingDownloadSnapshot | null = null;
	let refreshSubscription: Subscription | undefined;
	const queueProgress = reactive(new Map<number, ServerQueueProgress>());

	const signalRStore = useSignalrStore();
	const serverStore = useServerStore();

	const telemetry = useTelemetry();
	// Actions
	const actions = {
		setup(): Observable<ISetupResult> {
			refreshSubscription?.unsubscribe();
			refreshSubscription = signalRStore
				.getRefreshNotification(RefreshDataType.DownloadTasks)
				.pipe(concatMap(() => actions.fetchDownloadList()))
				.subscribe();

			return actions.fetchDownloadList().pipe(map((result) => ({
				name: StoreNames.DownloadStore,
				isSuccess: result.isSuccess && !!result.value,
			})));
		},
		/**
         * Fetch the download list from the API.
         */
		fetchDownloadList(recovery?: 'reconnect_snapshot' | 'missing_node_snapshot') {
			return defer(() => {
				const started = recovery ? performance.now() : 0;
				const snapshot: PendingDownloadSnapshot = { patches: pendingSnapshot?.patches ?? [] };
				pendingSnapshot = snapshot;
				if (state.initialSnapshot === 'failed') state.initialSnapshot = 'loading';
				return downloadApi.getAllDownloadTasksEndpoint({ handleErrorsLocally: state.initialSnapshot === 'loading' }).pipe(
					tap((result) => {
						if (pendingSnapshot !== snapshot) return;
						const downloads = result.isSuccess ? result.value ?? null : null;
						const missingNodes = finishSnapshot(snapshot, downloads);
						if (recovery) telemetry.performanceMeasured(recovery, !downloads ? 'Failed' : missingNodes ? 'Partial' : 'Succeeded', performance.now() - started, snapshot.patches.length);
					}),
					finalize(() => finishSnapshot(snapshot, null)),
				);
			});
		},
		reconcileAfterReconnect() {
			return defer(() => {
				// Sequence numbers belong to the server process that produced this connection.
				pendingSnapshot = null;
				state.latestPatchSequenceByServer = {};
				return actions.fetchDownloadList('reconnect_snapshot');
			});
		},
		executeDownloadCommand(action: DownloadActions, downloadTaskIds: string[], plexServerId?: number): Observable<BaseResultDTO> {
			if (downloadTaskIds.length === 0 && action !== DownloadActions.Clear) {
				Log.error(`No downloadTaskIds provided for action: ${action}`);
				return of({
					errors: [], isSuccess: false, statusCode: 400, successes: [],
				} as BaseResultDTO);
			}

			const downloadTaskId = downloadTaskIds[0];
			if (!downloadTaskId && action !== DownloadActions.Clear && action !== DownloadActions.Delete) {
				Log.error(`No downloadTaskId provided for action: ${action}`);
				return of({
					errors: [], isSuccess: false, statusCode: 400, successes: [],
				} as BaseResultDTO);
			}
			const id = downloadTaskId as string;
			telemetry.downloadCommandRequested(action, plexServerId, downloadTaskIds);
			// SignalR patches update task status. Only clear and delete need a fresh queue snapshot.
			switch (action) {
				case DownloadActions.Pause:
					return downloadApi.pauseDownloadTaskEndpoint(id);
				case DownloadActions.Clear: {
					if (downloadTaskIds.length > 0) {
						return downloadApi
							.clearCompletedDownloadTasksByDownloadTaskIdEndpoint(downloadTaskIds)
							.pipe(switchMap(refreshAfterSuccessfulCommand));
					}

					return downloadApi
						.clearCompletedDownloadTasksByServerIdEndpoint(plexServerId!)
						.pipe(switchMap(refreshAfterSuccessfulCommand));
				}
				case DownloadActions.Delete:
					return downloadApi
						.deleteDownloadTaskEndpoint(downloadTaskIds)
						.pipe(switchMap(refreshAfterSuccessfulCommand));
				case DownloadActions.Stop:
					return downloadApi.stopDownloadTaskEndpoint(id);
				case DownloadActions.Restart:
					return downloadApi.restartDownloadTaskEndpoint(id);
				case DownloadActions.Start:
					return downloadApi.startDownloadTaskEndpoint(id);
				default:
					Log.error(`Action: ${action} does not have a assigned command with payload: ${downloadTaskIds}`);
					return of();
			}
		},
		updateServerDownloadProgress(serverDownloadProgress: ServerDownloadProgressDTO | null): void {
			if (!serverDownloadProgress) {
				Log.warn('Received null server download progress update');
				return;
			}

			if (serverStore.isDeleted(serverDownloadProgress.id)) return;
			const i = state.serverDownloads.findIndex((x) => x.id === serverDownloadProgress.id);
			if (i === -1) {
				state.serverDownloads.push(serverDownloadProgress);
				rebuildQueueProgress(serverDownloadProgress);
				actions.setupSelection(serverDownloadProgress.id);
				return;
			}

			const existing = state.serverDownloads[i]!;
			const downloads = existing.downloads ?? [];
			const existingById = keyBy(downloads, 'id');
			merge(existingById, keyBy(serverDownloadProgress.downloads ?? [], 'id'));
			downloads.splice(0, downloads.length, ...values(existingById));
			existing.downloads = downloads;
			downloadNodeIndexCache.delete(downloads);
			rebuildQueueProgress(existing);
		},
		updateDownloadPatch(patch: DownloadPatchMessagePackDTO): void {
			if (!patch || serverStore.isDeleted(patch.serverId)) return;
			const latest = state.latestPatchSequenceByServer[patch.serverId] ?? 0;
			if (patch.sequence <= latest) return;
			state.latestPatchSequenceByServer[patch.serverId] = patch.sequence;
			const wasApplied = applyDownloadPatch(patch);
			pendingSnapshot?.patches.push({ patch, wasApplied });
			if (!wasApplied && !pendingSnapshot) actions.fetchDownloadList('missing_node_snapshot').subscribe();
		},
		previewDownload(request: DownloadPreviewRequest): Observable<DownloadPreviewContainerDTO | null> {
			return downloadApi.getDownloadPreviewEndpoint(request).pipe(map((response) => {
				if (response && response.isSuccess) {
					return response.value ?? null;
				}
				return null;
			}));
		},
		downloadMedia(request: CreateDownloadTasksRequest, origin: DownloadOrigin): void {
			telemetry.downloadRequested(request, origin);
			const headers = useSettingsStore().isTelemetryEnabled ? { 'X-Reaparr-Download-Origin': origin } : undefined;

			downloadApi
				.createDownloadTasksEndpoint(request, { headers })
				.pipe(tap((result) => {
					const message = translateDownloadNotification(result, request);
					if (message === null) {
						return;
					}

					Notify.create({
						type: 'positive',
						message: message,
						progress: true,
						timeout: 3500,
						icon: 'mdi-download',
						position: 'top',
						actions: [{
							icon: 'mdi-close', color: 'white', round: true, handler: () => {
							},
						}],
					});
				}), switchMap(() => actions.fetchDownloadList()))
				.subscribe();
		},
		setupSelection(serverId: number): void {
			const downloads = getters.getDownloadsByServerId(serverId);
			const allSelection: IPTreeTableSelectionKeys = {};
			const collectAll = (items: DownloadProgressDTO[]): void => {
				for (const item of items) {
					allSelection[item.id] = { checked: true, partialChecked: false };
					if (item.children?.length) {
						collectAll(item.children);
					}
				}
			};
			collectAll(downloads);
			state.selected.push({
				plexServerId: serverId,
				allSelection,
				maxSelectionCount: Object.keys(allSelection).length,
				selection: {},
			});
		},
		setAllSelectedDownloadTasks(serverId: number, value: boolean): void {
			let i = state.selected.findIndex((x) => x.plexServerId === serverId);
			if (i === -1) {
				actions.setupSelection(serverId);
				i = state.selected.length - 1;
			}
			const current = state.selected[i]!;
			state.selected.splice(i, 1, {
				...current, selection: value ? clone(current.allSelection) : {},
			});
		},
		updateSelectedDownloadTasks(serverId: number, selection: IPTreeTableSelectionKeys): void {
			let i = state.selected.findIndex((x) => x.plexServerId === serverId);
			if (i === -1) {
				actions.setupSelection(serverId);
				i = state.selected.length - 1;
			}
			const current = state.selected[i]!;
			state.selected.splice(i, 1, {
				plexServerId: serverId,
				allSelection: current.allSelection,
				maxSelectionCount: current.maxSelectionCount,
				selection,
			});
		},
		deleteSelectedDownloads(serverId: number, confirmedIds: string[]): Observable<BaseResultDTO> {
			// A queue refresh while the dialog is open must never expand the confirmed selection.
			const confirmed = new Set(confirmedIds);
			const ids = getters.getSelectedDownloadTaskIds(serverId).filter((id) => confirmed.has(id));
			return actions.executeDownloadCommand(DownloadActions.Delete, ids, serverId).pipe(
				tap((result) => {
					if (result.isSuccess) state.selected = state.selected.filter((item) => item.plexServerId !== serverId);
				}),
			);
		},
		removeServerDownloads(serverId: number) {
			state.serverDownloads = state.serverDownloads.filter((row) => row.id !== serverId);
			state.selected = state.selected.filter((row) => row.plexServerId !== serverId);
			Reflect.deleteProperty(state.latestPatchSequenceByServer, serverId);
			queueProgress.delete(serverId);
		},
		$reset() {
			refreshSubscription?.unsubscribe();
			pendingSnapshot = null;
			queueProgress.clear();
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	const downloadNodeIndexCache = new WeakMap<DownloadProgressDTO[], Map<string, DownloadProgressDTO>>();

	function refreshAfterSuccessfulCommand(result: BaseResultDTO): Observable<BaseResultDTO> {
		return result.isSuccess ? actions.fetchDownloadList() : of(result);
	}

	function replaySnapshotPatches(patches: PendingDownloadPatch[], watermarks: DownloadSnapshotDTO['patchSequenceByServer'] | undefined): boolean {
		let missingNodes = false;
		// Ingress sequencing already includes these packets; replay compares with the response watermark.
		for (const { patch, wasApplied } of patches) {
			if (!watermarks && wasApplied) continue;
			if (serverStore.isDeleted(patch.serverId) || patch.sequence <= (watermarks?.[patch.serverId] ?? 0)) continue;
			if (!applyDownloadPatch(patch, !wasApplied)) missingNodes = true;
		}
		return missingNodes;
	}

	function finishSnapshot(snapshot: PendingDownloadSnapshot, downloads: DownloadSnapshotDTO | null) {
		if (pendingSnapshot !== snapshot) return;
		pendingSnapshot = null;
		if (state.initialSnapshot !== 'ready') state.initialSnapshot = downloads ? 'ready' : 'failed';
		if (downloads !== null) {
			// An older snapshot must not add a sample behind a rate already recorded live.
			const replayServerIds = new Set<number>();
			for (const { patch, wasApplied } of snapshot.patches) {
				if (wasApplied && patch.sequence > (downloads.patchSequenceByServer[patch.serverId] ?? 0)) replayServerIds.add(patch.serverId);
			}
			state.serverDownloads = downloads.downloads.filter((row) => !serverStore.isDeleted(row.id));
			const serverIds = new Set(state.serverDownloads.map((server) => server.id));
			for (const id of queueProgress.keys()) {
				if (!serverIds.has(id)) queueProgress.delete(id);
			}
			for (const server of state.serverDownloads) rebuildQueueProgress(server, replayServerIds.has(server.id));
			for (const [serverId, sequence] of Object.entries(downloads.patchSequenceByServer)) {
				const id = Number(serverId);
				if (serverStore.isDeleted(id)) continue;
				state.latestPatchSequenceByServer[id] = Math.max(state.latestPatchSequenceByServer[id] ?? 0, sequence);
			}
		}
		const missingNodes = replaySnapshotPatches(snapshot.patches, downloads?.patchSequenceByServer);
		// Preserve the existing unknown-node refresh, but never retry a failed/cancelled snapshot.
		if (missingNodes && downloads !== null) actions.fetchDownloadList('missing_node_snapshot').subscribe();
		return missingNodes;
	}

	// File moves report disk speed and their own percentage, not work remaining on Plex.
	function downloadedBytes(file: FileProgress): number {
		switch (file.status) {
			case DownloadStatus.DownloadFinished:
			case DownloadStatus.Moving:
			case DownloadStatus.MovePaused:
			case DownloadStatus.AutoMovePaused:
			case DownloadStatus.MoveError:
			case DownloadStatus.MoveFinished:
			case DownloadStatus.Completed:
				return file.dataTotal;
			default:
				return Math.min(file.dataReceived, file.dataTotal);
		}
	}

	function sampleSpeed(progress: ServerQueueProgress, file: FileProgress): void {
		if (file.status !== DownloadStatus.Downloading || file.downloadSpeed <= 0 || file.dataReceived >= file.dataTotal) {
			if (progress.activeId === file.id) progress.activeId = null;
			// A paused or failed file may retain its Plex speed in the initial snapshot.
			if (!progress.speeds.length && file.downloadSpeed > 0 && file.dataReceived > 0 && downloadedBytes(file) < file.dataTotal) {
				progress.speeds.push(file.downloadSpeed);
			}
			return;
		}
		if (progress.activeId !== file.id) {
			progress.activeId = file.id;
			progress.speeds = [];
		}
		// The dispatcher coalesces progress roughly once per second.
		progress.speeds.push(file.downloadSpeed);
		if (progress.speeds.length > 5) progress.speeds.shift();
	}

	function rebuildQueueProgress(server: ServerDownloadProgressDTO, preserveSpeedHistory = false): void {
		const previous = queueProgress.get(server.id);
		const progress: ServerQueueProgress = { received: 0, total: 0, activeId: preserveSpeedHistory ? previous?.activeId ?? null : null, speeds: previous?.speeds ?? [] };
		function visit(rows: DownloadProgressDTO[]): void {
			for (const file of rows) {
				if (file.children.length) {
					visit(file.children);
					continue;
				}
				progress.total += file.dataTotal;
				progress.received += downloadedBytes(file);
				if (preserveSpeedHistory || file.downloadSpeed <= 0) continue;
				if (previous?.activeId === file.id && file.status === DownloadStatus.Downloading && file.dataReceived < file.dataTotal) {
					progress.activeId = file.id;
					if (progress.speeds.at(-1) === file.downloadSpeed) continue;
				}
				sampleSpeed(progress, file);
			}
		}
		visit(server.downloads);
		queueProgress.set(server.id, progress);
	}

	function applyDownloadPatch(patch: DownloadPatchMessagePackDTO, sampleSpeeds = true): boolean {
		const server = state.serverDownloads.find((item) => item.id === patch.serverId);
		if (!server) return false;
		const downloads = server.downloads ?? [];
		if (patch.upserts.length === 0) {
			if (patch.deletedIds.length > 0) {
				removeDeletedInPlace(downloads, new Set(patch.deletedIds));
				rebuildQueueProgress(server, !sampleSpeeds);
			}
			downloadNodeIndexCache.delete(downloads);
			return true;
		}
		const nodeIndex = getDownloadNodeIndex(downloads);
		const deletedNodeIds = getDeletedNodeIds(nodeIndex, patch.deletedIds);
		if (patch.upserts.some((upsert) => !nodeIndex.has(upsert.id) || deletedNodeIds.has(upsert.id))) return false;
		if (deletedNodeIds.size > 0) {
			removeDeletedInPlace(downloads, deletedNodeIds);
			for (const id of deletedNodeIds) nodeIndex.delete(id);
		}
		// Only structural changes require a full walk. Ordinary ticks adjust the changed leaves.
		const progress = deletedNodeIds.size ? undefined : queueProgress.get(server.id);
		for (const upsert of patch.upserts) {
			const existing = nodeIndex.get(upsert.id);
			if (!existing) continue;
			if (progress && !existing.children.length) {
				progress.total += upsert.dataTotal - existing.dataTotal;
				progress.received += downloadedBytes(upsert) - downloadedBytes(existing);
				if (sampleSpeeds) sampleSpeed(progress, upsert);
			}
			if (existing.status !== upsert.status) existing.status = upsert.status;
			if (existing.percentage !== upsert.percentage) existing.percentage = upsert.percentage;
			if (existing.dataReceived !== upsert.dataReceived) existing.dataReceived = upsert.dataReceived;
			if (existing.dataTotal !== upsert.dataTotal) existing.dataTotal = upsert.dataTotal;
			if (existing.downloadSpeed !== upsert.downloadSpeed) existing.downloadSpeed = upsert.downloadSpeed;
			if (existing.timeRemaining !== upsert.timeRemaining) existing.timeRemaining = upsert.timeRemaining;
		}
		if (!progress) rebuildQueueProgress(server, !sampleSpeeds);
		return true;
	}

	function findNodeById(nodes: DownloadProgressDTO[], id: string): DownloadProgressDTO | null {
		for (const node of nodes) {
			if (node.id === id) return node;

			const childNode = findNodeById(node.children ?? [], id);
			if (childNode) return childNode;
		}

		return null;
	}

	function getDownloadNodeIndex(nodes: DownloadProgressDTO[]): Map<string, DownloadProgressDTO> {
		const cached = downloadNodeIndexCache.get(nodes);
		if (cached) return cached;

		const nodeIndex = new Map<string, DownloadProgressDTO>();
		function visit(items: DownloadProgressDTO[]): void {
			for (const item of items) {
				nodeIndex.set(item.id, item);
				visit(item.children ?? []);
			}
		}

		visit(nodes);
		downloadNodeIndexCache.set(nodes, nodeIndex);
		return nodeIndex;
	}

	function getDeletedNodeIds(nodeIndex: Map<string, DownloadProgressDTO>, deletedIds: string[]): Set<string> {
		const deletedNodeIds = new Set(deletedIds);

		function collectDescendantIds(node: DownloadProgressDTO): void {
			for (const child of node.children ?? []) {
				if (deletedNodeIds.has(child.id)) continue;
				deletedNodeIds.add(child.id);
				collectDescendantIds(child);
			}
		}

		for (const deletedId of deletedIds) {
			const node = nodeIndex.get(deletedId);
			if (node) collectDescendantIds(node);
		}

		return deletedNodeIds;
	}

	function removeDeletedInPlace(nodes: DownloadProgressDTO[], deletedNodeIds: Set<string>): void {
		for (let index = nodes.length - 1; index >= 0; index--) {
			const node = nodes[index]!;
			if (deletedNodeIds.has(node.id)) {
				nodes.splice(index, 1);
				continue;
			}

			if (!node.children?.length) continue;

			removeDeletedInPlace(node.children, deletedNodeIds);
			if (node.children.length === 0) {
				deletedNodeIds.add(node.id);
				nodes.splice(index, 1);
			}
		}
	}

	// Getters
	const getters = {
		getServerQueueSummary(serverId: number) {
			const progress = queueProgress.get(serverId);
			if (!progress) return null;
			const { received, total, activeId, speeds } = progress;
			const speed = activeId === null ? speeds.at(-1) ?? 0 : sum(speeds) / speeds.length;
			return {
				received, total,
				seconds: speed > 0 ? Math.ceil((total - received) / speed) : null,
				ifResumed: activeId === null,
			};
		},
		getDownloadsByServerId: (serverId = 0): DownloadProgressDTO[] => {
			if (serverId === 0) {
				return state.serverDownloads.flatMap((x) => x.downloads);
			}
			return state.serverDownloads.find((server) => server.id === serverId)?.downloads ?? [];
		},
		getDownloadTaskById(downloadTaskId: string): DownloadProgressDTO | null {
			return findNodeById(state.serverDownloads.flatMap((x) => x.downloads), downloadTaskId);
		},
		getServersWithDownloads: computed((): { plexServer: PlexServerDTO; downloads: DownloadProgressDTO[] }[] => {
			const serverIds = state.serverDownloads.map((x) => x.id);
			const plexServersWithDownloads = serverStore.servers.filter((x) => serverIds.includes(x.id));

			return plexServersWithDownloads.map((x) => {
				return {
					plexServer: x, downloads: getters.getDownloadsByServerId(x.id),
				};
			}).filter((x) => x.downloads.length > 0);
		}),
		getActiveDownloadList(serverId = 0): DownloadProgressDTO[] {
			const active: DownloadProgressDTO[] = [];
			function collectActiveLeaves(node: DownloadProgressDTO): void {
				if (node.children?.length) {
					for (const child of node.children)
						collectActiveLeaves(child);
				} else if (node.status !== DownloadStatus.Completed && node.status !== DownloadStatus.Error) {
					active.push(node);
				}
			}
			for (const root of getters.getDownloadsByServerId(serverId))
				collectActiveLeaves(root);
			return active;
		},
		/**
         * Get the total number of download tasks that are downloadable in the download list.
         */
		getTotalDownloadsCount: computed((): number => {
			return sum(state.serverDownloads.flatMap((x) => x.downloadableTasksCount));
		}),
		getSelectedDownloadTaskIds(serverId: number): string[] {
			const selection = getters.getDownloadSelection(serverId)?.selection;
			if (!selection) return [];

			let hasChecked = false;
			for (const key in selection) {
				if (selection[key]?.checked) {
					hasChecked = true;
					break;
				}
			}
			if (!hasChecked) return [];

			const ids: string[] = [];
			// Only leaves are deletion targets. A parent can gain unchecked children after a refresh.
			function collectCheckedTasks(tasks: DownloadProgressDTO[]): void {
				for (const task of tasks) {
					if (task.children.length) collectCheckedTasks(task.children);
					else if (selection?.[task.id]?.checked) ids.push(task.id);
				}
			}
			collectCheckedTasks(getters.getDownloadsByServerId(serverId));
			return ids;
		},
		getSelectedDownloadTasks(serverId: number): IPTreeTableSelectionKeys {
			return getters.getDownloadSelection(serverId)?.selection ?? EMPTY_SELECTION_KEYS;
		},
		getDownloadSelection(serverId: number): IDownloadsSelection | null {
			return state.selected.find((x) => x.plexServerId === serverId) ?? null;
		},
		getHeaderSelection(serverId: number): boolean | null {
			const downloadSelection = getters.getDownloadSelection(serverId);
			const selectionLength = Object.keys(downloadSelection?.selection ?? {}).length;
			if (selectionLength === 0) {
				return false;
			}

			return downloadSelection?.maxSelectionCount === selectionLength ? true : null;
		},
	};

	return {
		...toRefs(state), ...actions, ...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useDownloadStore, import.meta.hot));
}
