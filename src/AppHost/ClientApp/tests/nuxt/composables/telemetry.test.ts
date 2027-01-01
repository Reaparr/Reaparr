import { describe, expect, test, vi } from 'vitest';
import { createTelemetry } from '@composables/telemetry/createTelemetry';
import { FrontendTelemetryAction as Action, FrontendTelemetryEvent as Event, FrontendTelemetrySettingsModule as Module } from '@composables/telemetry/events';
import { DownloadActions, IntegrationType, PlexConnectionTypes, PlexMediaType, StreamType } from '@dto';
import type { CreateDownloadTasksRequest } from '@dto';
import { MediaMetaDataTypes } from '@enums';
import { generatePlexServer } from '@mock';

describe('Business telemetry facade', () => {
	test('Should report only bounded server compatibility and measured client outcomes', () => {
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const server = generatePlexServer({ id: 1, partialData: { platform: 'Linux', productVersion: '1.42.2.12345-abcdef123', owned: true, httpsRequired: true } });
		const route = {
			id: 2, plexServerId: 1, address: 'private', port: 32400, url: 'https://private', protocol: 'HTTPS', local: true,
			relay: true, chosenConnection: true, iPv4: true, iPv6: false, isCustom: false, isPlexTvConnection: true, type: PlexConnectionTypes.Local,
		};
		telemetry.serverCompatibilityObserved(server, route, 3, 1, true, false, { allowSync: false, video: true, bitrates: 'private' }, 12.6);
		expect(capture).toHaveBeenCalledExactlyOnceWith(Event.FrontendServerCompatibilityObserved, {
			plex_platform: 'linux', plex_version: '1.42', owned: true, https_required: true, route_type: 'relay', protocol: 'https',
			connection_count: 3, reachable_count: 1, used_fallback: true, owner_has_pass: false, allow_sync: false, has_video: true,
			outcome: 'Succeeded', duration_ms: 13,
		});
		telemetry.serverCompatibilityObserved({ ...server, platform: 'private', productVersion: '1.42.private' }, { ...route, protocol: 'private' }, 1, 0, false, undefined, null);
		expect(capture).toHaveBeenLastCalledWith(Event.FrontendServerCompatibilityObserved, expect.objectContaining({
			plex_platform: 'other', plex_version: 'unknown', protocol: 'unknown', outcome: 'NotChecked',
		}));
		expect(JSON.stringify(capture.mock.calls)).not.toContain('private');
		telemetry.performanceMeasured('reconnect_snapshot', 'Failed', 45.2, 0);
		expect(capture).toHaveBeenLastCalledWith(Event.FrontendPerformanceMeasured, {
			operation: 'reconnect_snapshot', outcome: 'Failed', duration_ms: 45, buffered_patches: 0,
		});
	});

	test('Should select download identities without copying destination paths or request bodies', () => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const request: CreateDownloadTasksRequest = {
			customDestinationFolderPath: '/credential-bearing/path',
			destinationFolderPathId: 12,
			downloadMedias: [{ mediaIds: [1, 2], plexLibraryId: 3, plexServerId: 4, type: PlexMediaType.Movie, qualities: [], keepCompletedInDownloadFolder: false, selectionKind: null }],
		};

		// Act
		telemetry.downloadRequested(request, 'search');
		telemetry.downloadPreviewRequested(request, PlexMediaType.Movie, true, 'search');

		// Assert
		expect(capture.mock.calls).toEqual([
			[Event.FrontendDownloadInteraction, { action: Action.Download, download_origin: 'search', selection_count: 2, selection_group_count: 1, media_ids: [1, 2], media_types: [PlexMediaType.Movie], library_ids: [3], server_ids: [4] }],
			[Event.FrontendDownloadInteraction, { action: Action.Preview, download_origin: 'search', media_type: PlexMediaType.Movie, selection_count: 2, destination_id: 12, is_custom_destination: false, is_retry: true }],
		]);
	});

	test('Should scope detail opens, retries, version changes, and server views without sensitive values', () => {
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const media = { id: 3, type: PlexMediaType.Movie, plexLibraryId: 4, plexServerId: 5 };

		telemetry.mediaDetailOpened(media, 'files');
		telemetry.mediaDetailRetryRequested(PlexMediaType.Movie);
		telemetry.mediaStreamsLoaded(media, 'live', new Set([StreamType.Video, StreamType.Audio]), true);
		telemetry.mediaVersionSelected(media);
		telemetry.serverTabChanged(5, 2, 'config');
		telemetry.serverInformationOpened(5, 'location');

		expect(capture.mock.calls).toEqual([
			[Event.FrontendMediaInteraction, { action: Action.Open, media_id: 3, media_type: PlexMediaType.Movie, library_id: 4, server_id: 5, section: 'files' }],
			[Event.FrontendMediaInteraction, { action: Action.Retry, media_type: PlexMediaType.Movie, section: 'metadata' }],
			[Event.FrontendMediaInfoLoaded, { media_id: 3, media_type: PlexMediaType.Movie, library_id: 4, server_id: 5, outcome: 'live', has_streams: true, has_versions: true, has_video: true, has_audio: true, has_subtitles: false }],
			[Event.FrontendMediaInteraction, { action: Action.ChangeView, media_id: 3, media_type: PlexMediaType.Movie, library_id: 4, server_id: 5, section: 'version' }],
			[Event.FrontendServerInteraction, { action: Action.ChangeView, server_id: 5, tab_index: 2, section: 'config' }],
			[Event.FrontendServerInteraction, { action: Action.Discover, server_id: 5, section: 'location' }],
		]);
	});

	test('Should copy only authentication and integration intent fields from existing models', () => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const account = { id: 7, isNewAccount: false, isAuthTokenMode: true, password: 'private-password', authenticationToken: 'private-token', verificationCode: '123456' };
		const integration = { id: '8', type: IntegrationType.Radarr, apiKey: 'private-api-key', url: 'https://user:password@example.test' };

		// Act
		telemetry.accountSaveRequested(account);
		telemetry.integrationSaveRequested(integration.type, integration);

		// Assert
		expect(capture.mock.calls).toEqual([
			[Event.FrontendAccountInteraction, { action: Action.Save, account_id: 7, is_new_account: false, is_auth_token_mode: true }],
			[Event.FrontendIntegrationInteraction, { action: Action.Update, integration_id: '8', integration_type: IntegrationType.Radarr, is_new_integration: false }],
		]);
	});

	test.each([
		PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.Season, PlexMediaType.Episode,
		PlexMediaType.MusicArtist, PlexMediaType.MusicAlbum, PlexMediaType.MusicTrack,
		PlexMediaType.PhotoAlbum, PlexMediaType.PhotoImage, PlexMediaType.OtherVideos,
	])('Should report query presence without disclosing submitted search for %s', (mediaType) => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const search = '  "星際  旅行" café  ';
		// Act
		telemetry.mediaSearchChanged(search, 17, mediaType);
		// Assert
		expect(capture.mock.calls).toEqual([[Event.FrontendMediaInteraction, {
			action: Action.Search, library_id: 17, media_type: mediaType, has_query: true,
		}]]);
	});

	test('Should omit submitted search text and preserve selection intent', () => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		const media = { id: 1, type: PlexMediaType.MusicAlbum, plexLibraryId: 2, plexServerId: 3 };

		// Act
		telemetry.mediaSearchChanged('  "星際  旅行" café  ', 2, PlexMediaType.MusicAlbum);
		telemetry.mediaSearchChanged('   ', 2, PlexMediaType.MusicAlbum);
		telemetry.photoSearchChanged('  "夏の  写真" café  ', 2);
		telemetry.photoSearchChanged('', 2);
		telemetry.mediaComparisonSelectionChanged(media, 2, false);

		// Assert
		expect(capture.mock.calls).toEqual([
			[Event.FrontendMediaInteraction, { action: Action.Search, library_id: 2, media_type: PlexMediaType.MusicAlbum, has_query: true }],
			[Event.FrontendMediaInteraction, { action: Action.ClearSearch, library_id: 2, media_type: PlexMediaType.MusicAlbum, has_query: false }],
			[Event.FrontendPhotoInteraction, { action: Action.Search, library_id: 2, has_query: true }],
			[Event.FrontendPhotoInteraction, { action: Action.ClearSearch, library_id: 2, has_query: false }],
			[Event.FrontendMediaInteraction, { action: Action.ClearSelection, media_id: 1, media_type: PlexMediaType.MusicAlbum, library_id: 2, server_id: 3, selection_count: 2 }],
		]);
	});

	test('Should capture filter type and action without the selected value', () => {
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });

		telemetry.mediaGenreFilterChanged(837621, 2, PlexMediaType.Movie);
		telemetry.mediaGenreFilterChanged(0, 2, PlexMediaType.Movie);

		const scope = { filter_type: MediaMetaDataTypes.Genres, library_id: 2, media_type: PlexMediaType.Movie };
		expect(capture.mock.calls).toEqual([
			[Event.FrontendMediaInteraction, { ...scope, action: Action.Filter }],
			[Event.FrontendMediaInteraction, { ...scope, action: Action.RemoveFilter }],
		]);
	});

	test('Should count a feature once after admission without consuming a dropped exposure', () => {
		const capture = vi.fn().mockReturnValueOnce(undefined).mockReturnValue({});
		const telemetry = createTelemetry({ capture });
		telemetry.featureExposed('availability');
		telemetry.featureExposed('availability');
		telemetry.featureExposed('availability');
		telemetry.featureExposed('schedule_chip');
		expect(capture.mock.calls).toEqual([
			[Event.FrontendFeatureExposed, { feature: 'availability' }],
			[Event.FrontendFeatureExposed, { feature: 'availability' }],
			[Event.FrontendFeatureExposed, { feature: 'schedule_chip' }],
		]);
	});

	test('Should report schedule scope and safe summary without schedule values', () => {
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });
		telemetry.downloadScheduleSaved('server', 'server_dialog', { enabled: true, useReaparrTime: false, days: { Monday: { '00:00': -1, '08:00': 500, '18:00': null } } }, 'apply');
		telemetry.downloadScheduleSaved('global', 'settings', { enabled: false, days: {} }, 'reset');
		telemetry.downloadScheduleChipDiscovered('server');

		expect(capture.mock.calls).toEqual([
			[Event.FrontendSettingsInteraction, { action: Action.Save, settings_module: Module.DownloadManager, schedule_scope: 'server', entry_point: 'server_dialog', section: 'apply', enabled: true, has_pauses: true, has_speed_limits: true, configured_days: 1, use_reaparr_time: false }],
			[Event.FrontendSettingsInteraction, { action: Action.Reset, settings_module: Module.DownloadManager, schedule_scope: 'global', entry_point: 'settings', section: 'reset', enabled: false, has_pauses: false, has_speed_limits: false, configured_days: 0 }],
			[Event.FrontendDownloadInteraction, { action: Action.Discover, schedule_scope: 'server', entry_point: 'downloads', section: 'schedule_chip' }],
		]);
	});
	test('Should map business download commands without generating events for unrelated commands', () => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });

		// Act
		telemetry.downloadCommandRequested(DownloadActions.Clear, undefined, []);
		telemetry.downloadCommandRequested(DownloadActions.Pause, 4, ['one']);
		telemetry.downloadCommandRequested(DownloadActions.Delete, 4, ['one', 'two']);
		telemetry.downloadCommandRequested(DownloadActions.Details, 4, ['task']);

		// Assert
		expect(capture.mock.calls).toEqual([
			[Event.FrontendDownloadInteraction, { action: Action.ClearCompleted, server_id: undefined, selection_count: 0 }],
			[Event.FrontendDownloadInteraction, { action: Action.Pause, server_id: 4, selection_count: 1, download_task_id: 'one' }],
			[Event.FrontendDownloadInteraction, { action: Action.Delete, server_id: 4, selection_count: 2 }],
		]);
	});

	test.each([
		['https://user:password@github.com/Reaparr/Reaparr/releases?token=private#secret', 'Releases'],
		['https://example.test/private?token=private', 'Other'],
		['not a valid URL', 'Other'],
	])('Should classify external navigation without transmitting its URL: %s', (url, category) => {
		// Arrange
		const capture = vi.fn();
		const telemetry = createTelemetry({ capture });

		// Act
		telemetry.externalLinkOpened(url);

		// Assert
		expect(capture).toHaveBeenCalledExactlyOnceWith(Event.FrontendNavigationInteraction, { action: Action.Open, link_category: category });
	});
});
