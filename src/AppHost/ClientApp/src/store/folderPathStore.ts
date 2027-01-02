import { get } from '@vueuse/core';
import { defineStore, acceptHMRUpdate } from 'pinia';
import { reactive, computed, toRefs } from 'vue';
import { tap, map } from 'rxjs/operators';
import type { Observable } from 'rxjs';
import { defer, finalize, shareReplay, throwError } from 'rxjs';
import { type FolderPathDTO, FolderPathHealth, FolderType, PlexMediaType, SortDirection } from '@dto';
import { useAlertStore } from '@store';
import { StoreNames, type ISetupResult, type IFolderPathGroup, type ResultDTO } from '@interfaces';
import { folderPathApi } from '@api';
import { cloneDeep, orderBy } from 'lodash-es';
import { getSortOrder } from '@composables';

interface IFolderPathStoreState {
	folderPaths: FolderPathDTO[];
	savingFolderIds: Set<number>;
}

export const useFolderPathStore = defineStore(StoreNames.FolderPathStore, () => {
	const defaultState: IFolderPathStoreState = {
		folderPaths: [],
		savingFolderIds: new Set(),
	};

	const state = reactive<IFolderPathStoreState>(cloneDeep(defaultState));

	const alertStore = useAlertStore();
	const telemetry = useTelemetry();
	let refreshRevision = 0;

	// Actions
	const actions = {
		setup(): Observable<ISetupResult> {
			return actions.refreshFolderPaths().pipe(
				map((result) => ({
					name: StoreNames.FolderPathStore,
					isSuccess: result.isSuccess,
				})),
			);
		},
		refreshFolderPaths(recheck = false) {
			return defer(() => {
				const revision = ++refreshRevision;
				return folderPathApi.getAllFolderPathsEndpoint().pipe(
					tap((result) => {
						if (revision !== refreshRevision || !result.isSuccess || !result.value) return;
						const previous = get(getters.unhealthyFolderPaths);
						state.folderPaths = result.value;
						const problems = get(getters.unhealthyFolderPaths);
						if (!problems.length || recheck || problems.some((path) => !previous.some((old) =>
							old.id === path.id && old.directory === path.directory && old.health === path.health,
						))) {
							alertStore.setFolderHealthWarning(problems.length > 0);
						}
					}),
				);
			});
		},
		createFolderPath(folderPath: FolderPathDTO) {
			telemetry.folderCreateRequested(folderPath);
			const session = state.savingFolderIds;
			return folderPathApi.createFolderPathEndpoint(folderPath).pipe(
				tap((result) => {
					if (session === state.savingFolderIds && result?.isSuccess && result.value) {
						applySavedFolder(result.value, true);
					}
				}),
			);
		},
		setFolderPathDirectory(folderPathId: number, directory: string): Observable<ResultDTO<FolderPathDTO>> {
			telemetry.folderDirectoryChanged(folderPathId);
			return updateField(folderPathId, { directory });
		},
		setFolderPathDisplayName(folderPathId: number, displayName: string): Observable<ResultDTO<FolderPathDTO>> {
			telemetry.folderNameChanged(folderPathId);
			return updateField(folderPathId, { displayName });
		},
		updateFolderPath(folderPath: FolderPathDTO): Observable<ResultDTO<FolderPathDTO>> {
			return saveFolderPath(folderPath.id, () => folderPath);
		},
		deleteFolderPath(folderPathId: number) {
			telemetry.folderDeleteRequested(folderPathId);
			const session = state.savingFolderIds;
			return folderPathApi.deleteFolderPathEndpoint(folderPathId).pipe(
				tap((result) => {
					if (session !== state.savingFolderIds || !result.isSuccess) {
						return;
					}

					refreshRevision++;
					const i = state.folderPaths.findIndex((x) => x.id === folderPathId);
					if (i > -1) {
						state.folderPaths.splice(i, 1);
						if (!get(getters.unhealthyFolderPaths).length) alertStore.setFolderHealthWarning(false);
					}
				}),
			);
		},
		$reset() {
			refreshRevision++;
			alertStore.setFolderHealthWarning(false);
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function isUnhealthy(path: FolderPathDTO): boolean {
		return path.health == null ? !path.isValid : path.health !== FolderPathHealth.Writable;
	}

	function applySavedFolder(path: FolderPathDTO, created = false) {
		const index = state.folderPaths.findIndex((row) => row.id === path.id);
		if (index < 0 && !created) return;
		refreshRevision++;
		if (index < 0) state.folderPaths.push(path);
		else state.folderPaths.splice(index, 1, path);
		const unhealthy = isUnhealthy(path);
		if (unhealthy || !get(getters.unhealthyFolderPaths).length) {
			alertStore.setFolderHealthWarning(unhealthy);
		}
	}

	function updateField(id: number, change: Pick<FolderPathDTO, 'directory'> | Pick<FolderPathDTO, 'displayName'>) {
		return saveFolderPath(id, () => {
			const current = getters.getFolderPath(id);
			return current && { ...current, ...change };
		});
	}

	function saveFolderPath(id: number, getPayload: () => FolderPathDTO | undefined): Observable<ResultDTO<FolderPathDTO>> {
		// An accepted PUT outlives the component that submitted it.
		return defer(() => {
			const pending = state.savingFolderIds;
			if (pending.has(id)) return throwError(() => new Error('This folder already has an update in progress.'));
			const payload = getPayload();
			if (!payload) return throwError(() => 'Could not find folderPath with id: ' + id);
			pending.add(id);
			return folderPathApi.updateFolderPathEndpoint(payload).pipe(
				tap((result) => {
					if (pending === state.savingFolderIds && result.isSuccess && result.value) applySavedFolder(result.value);
				}),
				finalize(() => pending.delete(id)),
			);
		}).pipe(shareReplay({ bufferSize: 1, refCount: false }));
	}

	// Getters
	const getters = {
		isFolderPathUnhealthy: isUnhealthy,
		unhealthyFolderPaths: computed(() => state.folderPaths.filter(isUnhealthy)),
		isFolderPathSaving: (id: number): boolean => state.savingFolderIds.has(id),
		getFolderPaths: (): FolderPathDTO[] => state.folderPaths,
		getFolderPath: (id: number): FolderPathDTO | undefined =>
			state.folderPaths.find((x) => x.id === id),
		getFolderPathOptions: (type: PlexMediaType): FolderPathDTO[] => {
			if (type === PlexMediaType.Movie || type === PlexMediaType.TvShow || type === PlexMediaType.MusicArtist || type === PlexMediaType.PhotoAlbum || type === PlexMediaType.OtherVideos) {
				return state.folderPaths.filter((x) => x.mediaType === type);
			}

			return state.folderPaths;
		},
		getDefaultFolderPaths: computed(() =>
			state.folderPaths.filter((x) =>
				x.isDefault
				&& [
					FolderType.DownloadFolder,
					FolderType.MovieFolder,
					FolderType.TvShowFolder,
					FolderType.MusicFolder,
					FolderType.PhotosFolder,
					FolderType.OtherVideosFolder,
				].includes(x.folderType),
			),
		),
		areDefaultFolderPathsValid: computed(() =>
			state.folderPaths
				.filter((x) => x.isDefault && [FolderType.DownloadFolder, FolderType.MovieFolder, FolderType.TvShowFolder].includes(x.folderType))
				.every((x: FolderPathDTO) => x.isValid),
		),
		getFolderPathsGroups: (onlyDefaults: boolean, t: (key: string) => string): IFolderPathGroup[] => {
			const defaultFolderPathGroup: IFolderPathGroup = {
				header: t('components.folder-paths-overview.main.header'),
				paths: get(getters.getDefaultFolderPaths),
				mediaType: PlexMediaType.None,
				folderType: FolderType.None,
				isFolderDeletable: false,
				isFolderNameEditable: false,
				isFolderAddable: false,
			};

			if (onlyDefaults) {
				return [defaultFolderPathGroup];
			}

			const folderPathGroupDefinitions: Pick<IFolderPathGroup, 'header' | 'mediaType' | 'folderType'>[] = [
				{
					header: t('components.folder-paths-overview.download.header'),
					mediaType: PlexMediaType.None,
					folderType: FolderType.DownloadFolder,
				},
				{
					header: t('components.folder-paths-overview.movie.header'),
					mediaType: PlexMediaType.Movie,
					folderType: FolderType.MovieFolder,
				},
				{
					header: t('components.folder-paths-overview.tv-show.header'),
					mediaType: PlexMediaType.TvShow,
					folderType: FolderType.TvShowFolder,
				},
				{
					header: t('components.folder-paths-overview.music.header'),
					mediaType: PlexMediaType.MusicArtist,
					folderType: FolderType.MusicFolder,
				},
				{
					header: t('components.folder-paths-overview.photos.header'),
					mediaType: PlexMediaType.PhotoAlbum,
					folderType: FolderType.PhotosFolder,
				},
				{
					header: t('components.folder-paths-overview.other-videos.header'),
					mediaType: PlexMediaType.OtherVideos,
					folderType: FolderType.OtherVideosFolder,
				},
			];

			return folderPathGroupDefinitions.map((definition) => ({
				...definition,
				paths: orderBy(
					state.folderPaths.filter((x) => x.folderType === definition.folderType),
					['isDefault'],
					getSortOrder(SortDirection.Desc),
				),
				isFolderDeletable: true,
				isFolderNameEditable: true,
				isFolderAddable: true,
			}));
		},
	};

	return {
		...toRefs(state),
		...actions,
		...getters,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useFolderPathStore, import.meta.hot));
}
