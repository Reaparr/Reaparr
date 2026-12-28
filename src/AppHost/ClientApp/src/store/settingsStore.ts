import Log from 'consola';
import { defineStore, acceptHMRUpdate } from 'pinia';
import { defer, from, of, Subject, type Observable, type Subscription } from 'rxjs';
import { debounceTime, finalize, switchMap, tap, map, catchError } from 'rxjs/operators';
import { reactive, computed, ref, toRefs } from 'vue';
import { get, set } from '@vueuse/core';
import { type DownloadScheduleDTO, JobTypes, PlexMediaType, type PlexServerSettingItemModule, type ServerDownloadSchedule, type SettingsModelDTO, ViewMode } from '@dto';
import { useBackgroundJobsStore } from '@store';
import { StoreNames, type ISetupResult } from '@interfaces';
import { settingsApi } from '@api';
import { cloneDeep, isEqual, keyBy } from 'lodash-es';

const nameFields = {
	account: ['maskAccountNames', 'aliasAccountNames'],
	server: ['maskServerNames', 'aliasServerNames'],
	library: ['maskLibraryNames', 'aliasLibraryNames'],
} as const;
export type NameCategory = keyof typeof nameFields;
export type NameMode = 'real' | 'masked' | 'alias';

// Keep these lists in order: changing an entry changes existing aliases on every client.
const names = {
	account: 'Cedar Willow Maple Birch Aspen Laurel Juniper Elm Oak Spruce Hazel Alder Rowan Clover Cypress Pine Iris Dahlia Violet Jasmine Olive Sage Fern Poppy Linden Ash Moss Ivy Reed Lotus Rose Magnolia'.split(' '),
	server: 'Atlas Orion Vega Nova Lyra Apollo Comet Aurora Eclipse Zenith Luna Polaris Gemini Solstice Sirius Cosmo Titan Neptune Mercury Saturn Jupiter Mars Venus Andromeda Neptunea Phoenix Opal Pluto Halley Equinox Stellar Nebula'.split(' '),
	library: 'Horizon Meadow Summit Valley Harbor Cove Grove Prairie Ridge Delta Rain Glacier Canyon Breeze Creek Alpine Dune Coral Ocean Lagoon Cascade Oasis Brook Island Forest Willowbrook Peak Fjord Lake River Bay Coast'.split(' '),
};
const modifiers = 'Silver Golden Blue Amber Green Red White Misty Quiet Sunny Clear Deep Bright Wild Hidden Soft North South East West High Little Grand Pale Warm Cool Crystal Velvet Autumn Spring Summer Winter'.split(' ');

function nameAlias(category: NameCategory, id: number): string {
	const words = names[category];
	// An odd stride permutes each 32-word block without collisions or stored assignments.
	let index = id - 1;
	let name = words[(index * 13) % words.length]!;
	while (index >= words.length) {
		index = Math.floor(index / words.length) - 1;
		name = `${modifiers[(index * 19) % modifiers.length]} ${name}`;
	}
	return name;
}

export const useSettingsStore = defineStore(StoreNames.SettingsStore, () => {
	// State
	const defaultState: SettingsModelDTO = {
		generalSettings: {
			activeAccountId: 0, firstTimeSetup: true, disableAnimatedBackground: false,
			shareUsageAndErrorReports: true, telemetryDisabledByEnvironment: false,
			hideMediaFromOfflineServers: false, hideMediaFromOwnedServers: false,
			useLowQualityPosterImages: false, hasBeenInvitedToDiscord: false, hasAgreedToDisclaimer: false,
		},
		debugSettings: {
			debugModeEnabled: false,
			aliasAccountNames: false,
			aliasServerNames: false,
			aliasLibraryNames: false,
			maskLibraryNames: false,
			maskServerNames: false,
			maskAccountNames: false,
		},
		confirmationSettings: {
			askDownloadEpisodeConfirmation: true,
			askDownloadMovieConfirmation: true,
			askDownloadSeasonConfirmation: true,
			askDownloadTvShowConfirmation: true,
			askDownloadMusicArtistConfirmation: true,
			askDownloadMusicAlbumConfirmation: true,
			askDownloadMusicTrackConfirmation: true,
			askDownloadPhotoAlbumConfirmation: true,
			askDownloadPhotoImageConfirmation: true,
			askDownloadOtherVideosConfirmation: true,
		},
		dateTimeSettings: {
			longDateFormat: 'EEEE, dd MMMM yyyy',
			shortDateFormat: 'dd/MM/yyyy',
			showRelativeDates: false,
			timeFormat: 'HH:mm:ss',
			timeZone: 'UTC',
		},
		displaySettings: {
			movieViewMode: ViewMode.Poster, tvShowViewMode: ViewMode.Poster, allOverviewViewMode: PlexMediaType.TvShow,
			musicArtistViewMode: ViewMode.Poster,
			photoAlbumViewMode: ViewMode.Poster,
			otherVideosViewMode: ViewMode.Poster,
		},
		downloadManagerSettings: {
			downloadSegments: 4, keepCompletedInDownloadFolder: false, downloadSchedule: { enabled: false, days: {} },
		},
		languageSettings: { language: 'en-US' },
		serverSettings: {
			data: [],
		},
		networkSettings: {
			reverseProxyUrl: '',
			basePath: '',
			trustProxyHeaders: false,
			allowedProxyIps: [],
			forwardedHostHeader: '',
			forwardedPathHeader: '',
		},
	};
	const state = reactive<SettingsModelDTO>(cloneDeep(defaultState));
	const loaded = ref(false);
	const telemetryEnabled = ref<boolean | undefined>(undefined);
	let settingsUpdated = new Subject<SettingsModelDTO>();
	let settingsUpdatedSubscription: Subscription | null = null;
	let unsubscribeStoreChanges: (() => void) | null = null;
	let refreshSubscription: Subscription | undefined;
	let applyingSnapshot = false;
	let confirmedSettings: SettingsModelDTO | undefined;
	let pendingSettingsWrite: Promise<void> = Promise.resolve();
	let refreshId = 0;
	let appliedRefreshId = 0;
	type SavedChanges = { before: SettingsModelDTO; saved: SettingsModelDTO };
	const pendingRefreshes = new Set<SavedChanges[]>();
	const mediaQuerySettingsChanged = new Subject<{ visibility: boolean; mediaType: boolean }>();

	// Actions
	const actions = {
		setup(): Observable<ISetupResult> {
			set(loaded, false);
			refreshSubscription?.unsubscribe();
			refreshSubscription = useBackgroundJobsStore().getJobInvalidation(JobTypes.InspectPlexServerJob)
				.pipe(switchMap(() => actions.refreshSettings())).subscribe();
			return actions.refreshSettings().pipe(
				map((settings) => ({
					name: StoreNames.SettingsStore,
					isSuccess: settings !== null,
				})),
				catchError((error) => {
					Log.error('Failed to setup settings store', error);
					return of({ name: StoreNames.SettingsStore, isSuccess: false });
				}),
			);
		},
		refreshSettings(): Observable<SettingsModelDTO | null> {
			return defer(() => {
				const id = ++refreshId;
				const saves: SavedChanges[] = [];
				pendingRefreshes.add(saves);
				return settingsApi.getUserSettingsEndpoint().pipe(
					map((result) => result.isSuccess ? result.value ?? null : null),
					tap((settings) => {
						if (!settings || id <= appliedRefreshId) return;
						appliedRefreshId = id;
						applySnapshot(settings, saves);
					}),
					finalize(() => pendingRefreshes.delete(saves)),
				);
			});
		},
		saveSettings: (): Observable<SettingsModelDTO | null> => serializeSettingsWrite(() => settingsApi.updateUserSettingsEndpoint(state).pipe(switchMap((settingsResult) => of(settingsResult?.value ?? null)), tap((settings) => {
			if (settings) {
				actions.setSettingsState(settings);
				set(telemetryEnabled, !settings.generalSettings.telemetryDisabledByEnvironment && settings.generalSettings.shareUsageAndErrorReports);
			}
		}))),
		saveDownloadSchedule(schedule: DownloadScheduleDTO): Observable<boolean> {
			return saveSchedule({ schedule });
		},
		saveServerDownloadSchedule(machineIdentifier: string, schedule: ServerDownloadSchedule | null): Observable<boolean> {
			return saveSchedule({ machineIdentifier, schedule });
		},
		setSettingsState(settings: SettingsModelDTO) {
			// Special handling to preserve reactivity of nested objects and arrays
			Object.assign(state.generalSettings, settings.generalSettings);
			Object.assign(state.debugSettings, settings.debugSettings);
			Object.assign(state.confirmationSettings, settings.confirmationSettings);
			Object.assign(state.dateTimeSettings, settings.dateTimeSettings);
			Object.assign(state.displaySettings, settings.displaySettings);
			Object.assign(state.downloadManagerSettings, settings.downloadManagerSettings);
			Object.assign(state.languageSettings, settings.languageSettings);

			// Preserve references held by consumers of these arrays.
			state.serverSettings.data.splice(0, state.serverSettings.data.length, ...settings.serverSettings.data);
			state.networkSettings.allowedProxyIps.splice(0, state.networkSettings.allowedProxyIps.length, ...settings.networkSettings.allowedProxyIps);
			Object.assign(state.networkSettings, {
				reverseProxyUrl: settings.networkSettings.reverseProxyUrl, basePath: settings.networkSettings.basePath,
				trustProxyHeaders: settings.networkSettings.trustProxyHeaders, forwardedHostHeader: settings.networkSettings.forwardedHostHeader,
				forwardedPathHeader: settings.networkSettings.forwardedPathHeader,
			});
		},
		updateAllowStreamDownloader(machineIdentifier: string, allowStreamDownloader: boolean) {
			mergeServerSettings(state, machineIdentifier, { allowStreamDownloader });
		},
		updateDisplayMode(type: PlexMediaType, viewMode: ViewMode) {
			switch (type) {
				case PlexMediaType.Movie:
					state.displaySettings.movieViewMode = viewMode;
					break;
				case PlexMediaType.TvShow:
					state.displaySettings.tvShowViewMode = viewMode;
					break;
				case PlexMediaType.MusicArtist:
					state.displaySettings.musicArtistViewMode = viewMode;
					break;
				case PlexMediaType.PhotoAlbum:
					state.displaySettings.photoAlbumViewMode = viewMode;
					break;
				case PlexMediaType.OtherVideos:
					state.displaySettings.otherVideosViewMode = viewMode;
					break;
				default:
					Log.error('Could not set view mode for type' + type);
			}
		},
		setNameMode(category: NameCategory, mode: NameMode) {
			const [mask, alias] = nameFields[category];
			state.debugSettings[mask] = mode !== 'real';
			state.debugSettings[alias] = mode === 'alias';
		},
		getServerSettings: (machineIdentifier?: string) => machineIdentifier ? state.serverSettings.data.find((user) => user.machineIdentifier === machineIdentifier) : null,
		isConfirmationEnabled: (type: PlexMediaType) => {
			switch (type) {
				case PlexMediaType.Movie:
					return state.confirmationSettings.askDownloadMovieConfirmation;
				case PlexMediaType.TvShow:
					return state.confirmationSettings.askDownloadTvShowConfirmation;
				case PlexMediaType.Season:
					return state.confirmationSettings.askDownloadSeasonConfirmation;
				case PlexMediaType.Episode:
					return state.confirmationSettings.askDownloadEpisodeConfirmation;
				case PlexMediaType.MusicArtist:
					return state.confirmationSettings.askDownloadMusicArtistConfirmation;
				case PlexMediaType.MusicAlbum:
					return state.confirmationSettings.askDownloadMusicAlbumConfirmation;
				case PlexMediaType.MusicTrack:
					return state.confirmationSettings.askDownloadMusicTrackConfirmation;
				case PlexMediaType.PhotoAlbum:
					return state.confirmationSettings.askDownloadPhotoAlbumConfirmation;
				case PlexMediaType.PhotoImage:
					return state.confirmationSettings.askDownloadPhotoImageConfirmation;
				case PlexMediaType.OtherVideos:
					return state.confirmationSettings.askDownloadOtherVideosConfirmation;
				default:
					return true;
			}
		},
		$reset() {
			set(loaded, false);
			set(telemetryEnabled, undefined);
			refreshSubscription?.unsubscribe();
			tearDownAutoSave();
			confirmedSettings = undefined;
			appliedRefreshId = refreshId;
			pendingRefreshes.clear();
			actions.setSettingsState(cloneDeep(defaultState));
			initializeAutoSave();
		},
	};

	function applySnapshot(settings: SettingsModelDTO, saves: SavedChanges[]) {
		const previous = confirmedSettings;
		confirmedSettings = saves.length ? cloneDeep(settings) : settings;
		for (const { before, saved } of saves) preserveChanges(confirmedSettings, before, saved);
		const merged = cloneDeep(confirmedSettings);
		if (previous) preserveChanges(merged, previous, state);
		const visibility = state.generalSettings.hideMediaFromOwnedServers !== merged.generalSettings.hideMediaFromOwnedServers
			|| state.generalSettings.hideMediaFromOfflineServers !== merged.generalSettings.hideMediaFromOfflineServers;
		const mediaType = state.displaySettings.allOverviewViewMode !== merged.displaySettings.allOverviewViewMode;
		applyingSnapshot = true;
		try {
			actions.setSettingsState(merged);
			set(loaded, true);
			set(telemetryEnabled, !confirmedSettings.generalSettings.telemetryDisabledByEnvironment && confirmedSettings.generalSettings.shareUsageAndErrorReports);
		} finally {
			applyingSnapshot = false;
		}
		initializeAutoSave();
		if (previous && (visibility || mediaType)) mediaQuerySettingsChanged.next({ visibility, mediaType });
	}

	function preserveChanges(target: SettingsModelDTO, previous: SettingsModelDTO, current: SettingsModelDTO) {
		function mergeFields<T extends object>(incoming: T, before: T, after: T) {
			for (const key of Object.keys(after) as (keyof T)[]) {
				if (!isEqual(before[key], after[key])) incoming[key] = after[key];
			}
		}

		for (const section of Object.keys(current) as (keyof SettingsModelDTO)[]) {
			if (section !== 'serverSettings') mergeFields(target[section], previous[section], current[section]);
		}
		if (isEqual(previous.serverSettings.data, current.serverSettings.data)) return;
		const before = keyBy(previous.serverSettings.data, 'machineIdentifier');
		const after = keyBy(current.serverSettings.data, 'machineIdentifier');
		for (const server of target.serverSettings.data) {
			const id = server.machineIdentifier;
			if (before[id] && after[id]) mergeFields(server, before[id], after[id]);
		}
		const existing = new Set(target.serverSettings.data.map((server) => server.machineIdentifier));
		for (const server of current.serverSettings.data) {
			const id = server.machineIdentifier;
			if (!before[id] && !existing.has(id)) {
				target.serverSettings.data.push(cloneDeep(server));
				existing.add(id);
			}
		}
	}

	type ServerSettingsChanges = Partial<Pick<PlexServerSettingItemModule, 'allowStreamDownloader' | 'downloadSchedule'>>;
	function mergeServerSettings(settings: SettingsModelDTO, machineIdentifier: string, changes: ServerSettingsChanges) {
		const servers = settings.serverSettings.data;
		const index = servers.findIndex((server) => server.machineIdentifier === machineIdentifier);
		if (index === -1) {
			servers.push({ machineIdentifier, plexServerName: '', allowStreamDownloader: false, ...changes });
		} else {
			servers.splice(index, 1, { ...servers[index]!, ...changes });
		}
	}

	function saveSchedule(change: { schedule: DownloadScheduleDTO } | { machineIdentifier: string; schedule: ServerDownloadSchedule | null }) {
		function applyTo(target: SettingsModelDTO) {
			if ('machineIdentifier' in change) {
				mergeServerSettings(target, change.machineIdentifier, { downloadSchedule: cloneDeep(change.schedule) });
			} else {
				target.downloadManagerSettings.downloadSchedule = cloneDeep(change.schedule);
			}
		}
		return serializeSettingsWrite(() => {
			const submitted = cloneDeep(state);
			const beforeSave = confirmedSettings;
			applyTo(submitted);
			return settingsApi.updateUserSettingsEndpoint(submitted).pipe(
				map((result) => result.isSuccess),
				tap((success) => {
					if (!success) return;
					confirmSettingsSave(beforeSave, submitted);
					// Apply only the acknowledged change, without triggering a second, debounced PUT.
					applyingSnapshot = true;
					try {
						applyTo(state);
					} finally {
						applyingSnapshot = false;
					}
				}),
				catchError(() => of(false)),
			);
		});
	}

	function confirmSettingsSave(beforeSave: SettingsModelDTO | undefined, submitted: SettingsModelDTO) {
		if (beforeSave) {
			for (const saves of pendingRefreshes) saves.push({ before: beforeSave, saved: submitted });
		}
		if (beforeSave && confirmedSettings && beforeSave !== confirmedSettings) {
			const merged = cloneDeep(confirmedSettings);
			preserveChanges(merged, beforeSave, submitted);
			confirmedSettings = merged;
		} else {
			confirmedSettings = submitted;
		}
		set(telemetryEnabled, !confirmedSettings.generalSettings.telemetryDisabledByEnvironment && confirmedSettings.generalSettings.shareUsageAndErrorReports);
	}

	function serializeSettingsWrite<T>(operationFactory: () => Observable<T>): Observable<T> {
		return defer(() => {
			const previous = pendingSettingsWrite;
			const { promise: completed, resolve: release } = Promise.withResolvers<undefined>();
			pendingSettingsWrite = previous.then(() => completed);
			return from(previous).pipe(
				switchMap(() => defer(operationFactory)),
				finalize(() => release(undefined)),
			);
		});
	}

	function initializeAutoSave() {
		if (settingsUpdatedSubscription || unsubscribeStoreChanges) {
			return;
		}

		settingsUpdatedSubscription = settingsUpdated.pipe(
			debounceTime(500),
			tap((settings) => Log.debug('Settings updated', settings)),
			switchMap(() => serializeSettingsWrite(() => {
				const beforeSave = confirmedSettings;
				const submitted = cloneDeep(state);
				return settingsApi.updateUserSettingsEndpoint(submitted).pipe(
					tap((result) => {
						if (!result.isSuccess) return;
						confirmSettingsSave(beforeSave, submitted);
					}),
				);
			})),
		)
			.subscribe();

		unsubscribeStoreChanges = useSettingsStore().$subscribe((mutation, currentState) => {
			if (mutation.type && !applyingSnapshot) {
				settingsUpdated.next(currentState);
			}
		}, { flush: 'sync' });
	}

	function tearDownAutoSave() {
		settingsUpdatedSubscription?.unsubscribe();
		settingsUpdatedSubscription = null;

		unsubscribeStoreChanges?.();
		unsubscribeStoreChanges = null;

		settingsUpdated.complete();
		settingsUpdated = new Subject<SettingsModelDTO>();
	}

	function getNameMode(category: NameCategory): NameMode {
		const [mask, alias] = nameFields[category];
		if (!state.debugSettings[mask]) return 'real';
		return state.debugSettings[alias] ? 'alias' : 'masked';
	}

	// Getters
	const getters = {
		getNameMode,
		displayName(category: NameCategory, id: number | null | undefined, original: string): string {
			const mode = getNameMode(category);
			if (mode === 'real') return original;
			return mode === 'alias' && id && id > 0 ? nameAlias(category, id) : '**MASKED**';
		},
		hasLoadedSettings: computed(() => get(loaded)),
		isTelemetryEnabled: computed(() => get(telemetryEnabled)),
		getMediaQuerySettingsChanged: () => mediaQuerySettingsChanged.asObservable(),
		confirmedDownloadSchedule: computed(() => state.downloadManagerSettings.downloadSchedule),
		debugMode: computed(() => state.debugSettings.debugModeEnabled),
		shouldMaskServerNames: computed(() => state.debugSettings.maskServerNames),
		shouldMaskLibraryNames: computed(() => state.debugSettings.maskLibraryNames),
		shouldMaskAccountNames: computed(() => state.debugSettings.maskAccountNames),
	};
	return { ...toRefs(state), ...actions, ...getters };
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useSettingsStore, import.meta.hot));
}
