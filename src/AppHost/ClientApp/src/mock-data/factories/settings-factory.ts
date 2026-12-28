import { checkConfig, type MockConfig } from '@mock';
import type { PlexServerDTO, SettingsModelDTO } from '@dto';
import { PlexMediaType, ViewMode } from '@dto';

export function generateSettingsModel({
	plexServers = [],
	config = {},
	partialData = {},
}: {
	partialData?: Partial<SettingsModelDTO>;
	plexServers?: PlexServerDTO[];
	config?: Partial<MockConfig>;
}): SettingsModelDTO {
	const validConfig = checkConfig(config);

	return {
		dateTimeSettings: {
			longDateFormat: 'EEEE, dd MMMM yyyy',
			shortDateFormat: 'dd/MM/yyyy',
			showRelativeDates: false,
			timeFormat: 'HH:mm:ss',
			timeZone: 'UTC',
		},
		debugSettings: {
			debugModeEnabled: false,
			aliasAccountNames: false,
			aliasServerNames: false,
			aliasLibraryNames: false,
			maskAccountNames: false,
			maskLibraryNames: false,
			maskServerNames: false,
		},
		displaySettings: {
			movieViewMode: ViewMode.Poster,
			tvShowViewMode: ViewMode.Poster,
			allOverviewViewMode: PlexMediaType.Movie,
			musicArtistViewMode: ViewMode.Poster,
			photoAlbumViewMode: ViewMode.Poster,
			otherVideosViewMode: ViewMode.Poster,
		},
		downloadManagerSettings: {
			downloadSegments: 4,
			keepCompletedInDownloadFolder: false,
			downloadSchedule: {
				enabled: false,
				days: {},
			},
		},
		languageSettings: {
			language: 'en-US',
		},
		generalSettings: {
			firstTimeSetup: validConfig.firstTimeSetup,
			shareUsageAndErrorReports: true,
			telemetryDisabledByEnvironment: false,
			activeAccountId: 0,
			disableAnimatedBackground: true,
			hideMediaFromOfflineServers: false,
			hideMediaFromOwnedServers: false,
			useLowQualityPosterImages: false,
			hasAgreedToDisclaimer: false,
			hasBeenInvitedToDiscord: false,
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
		serverSettings: {
			data: plexServers.map((x) => {
				return {
					machineIdentifier: x.machineIdentifier,
					plexServerName: '',
					allowStreamDownloader: false,
				};
			}),
		},
		networkSettings: {
			reverseProxyUrl: '',
			basePath: '',
			trustProxyHeaders: false,
			allowedProxyIps: [],
			forwardedHostHeader: '',
			forwardedPathHeader: '',
		},
		...partialData,
	};
}
