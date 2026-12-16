import { beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { AudioQuality, DownloadActions, DownloadStatus, PhotoItemKind, PlexMediaType, VideoQuality } from '@dto';
import { generatePlexMedia } from '@mock';
import { toDownloadActions, toDownloadMedia } from '@composables/conversion/download-actions.conversion';

function media(type: PlexMediaType) {
	return generatePlexMedia({
		config: { seed: 677 },
		partialData: {
			id: 17,
			type,
			plexServerId: 3,
			plexLibraryId: 4,
			qualities: [],
		},
	});
}

const nonPhotoTypes = [
	PlexMediaType.None,
	PlexMediaType.Movie,
	PlexMediaType.TvShow,
	PlexMediaType.Season,
	PlexMediaType.Episode,
	PlexMediaType.MusicArtist,
	PlexMediaType.MusicAlbum,
	PlexMediaType.MusicTrack,
	PlexMediaType.OtherVideos,
	PlexMediaType.Games,
	PlexMediaType.Unknown,
] as const;

describe('toDownloadMedia()', () => {
	beforeEach(() => {
		setActivePinia(createPinia());
	});

	test.each([
		[PlexMediaType.PhotoAlbum, PhotoItemKind.Album],
		[PlexMediaType.PhotoImage, PhotoItemKind.Asset],
	] as const)('Should encode %s selections as %s', (type, selectionKind) => {
		// Arrange
		const item = media(type);

		// Act
		const [command] = toDownloadMedia(item);

		// Assert
		expect(command).toEqual({
			mediaIds: [17],
			type,
			plexServerId: 3,
			plexLibraryId: 4,
			qualities: [],
			selectionKind,
			keepCompletedInDownloadFolder: false,
		});
	});

	test.each([PlexMediaType.Movie, PlexMediaType.Episode])('Should leave %s version selection automatic without changing displayed choices', (type) => {
		// Arrange
		const item = media(type);
		item.qualities = [VideoQuality.HD, VideoQuality.UHD_4K].map((videoQuality, index) => ({
			mediaId: item.id, dataId: 81 + index, mediaDataType: type, videoQuality, audioQuality: AudioQuality.None,
		}));

		// Act
		const [command] = toDownloadMedia(item);

		// Assert
		expect(command).toEqual({
			mediaIds: [17], type, plexServerId: 3, plexLibraryId: 4, qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false,
		});
		expect(item.qualities.map((quality) => quality.dataId)).toEqual([81, 82]);
	});

	test('Should preserve the existing Other Videos version selectors', () => {
		// Arrange
		const item = media(PlexMediaType.OtherVideos);
		item.qualities = [VideoQuality.HD, VideoQuality.FullHD].map((videoQuality, index) => ({
			mediaId: item.id, dataId: 31 + index, mediaDataType: item.type, videoQuality, audioQuality: AudioQuality.None,
		}));

		// Act
		const [command] = toDownloadMedia(item);

		// Assert
		expect(command?.qualities.map((quality) => [quality.mediaId, quality.dataId, quality.videoQuality])).toEqual([
			[17, 31, VideoQuality.HD], [17, 32, VideoQuality.FullHD],
		]);
	});

	test.each(nonPhotoTypes)('Should encode non-photo %s commands with a null photo selection kind', (type) => {
		// Arrange
		const item = media(type);

		// Act
		const [command] = toDownloadMedia(item);

		// Assert
		expect(command).toEqual({
			mediaIds: [17],
			type,
			plexServerId: 3,
			plexLibraryId: 4,
			qualities: [],
			selectionKind: null,
			keepCompletedInDownloadFolder: false,
		});
	});
});

describe('toDownloadActions()', () => {
	test('Should require a full restart for stopped downloads while preserving paused resume actions', () => {
		// Arrange
		const expectedStopped = [DownloadActions.Details, DownloadActions.Restart, DownloadActions.Delete];
		const expectedPaused = [DownloadActions.Details, DownloadActions.Start, DownloadActions.Stop, DownloadActions.Delete];

		// Act
		const stopped = toDownloadActions(DownloadStatus.Stopped);
		const paused = toDownloadActions(DownloadStatus.Paused);

		// Assert
		expect(stopped).toEqual(expectedStopped);
		expect(paused).toEqual(expectedPaused);
	});

	test.each([
		DownloadStatus.AuthError,
		DownloadStatus.StorageError,
		DownloadStatus.MoveError,
		DownloadStatus.PlexPassRequired,
	])('Should offer Start and Restart for %s', (status) => {
		// Arrange
		const expected = [DownloadActions.Details, DownloadActions.Start, DownloadActions.Restart, DownloadActions.Delete];

		// Act
		const actions = toDownloadActions(status);

		// Assert
		expect(actions).toEqual(expected);
	});
});
