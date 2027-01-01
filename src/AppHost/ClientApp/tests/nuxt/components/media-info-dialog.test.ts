import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { flushPromises } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';
import { of, Subject, throwError } from 'rxjs';
import { baseSetup } from '@services-test-base';
import { generatePlexLibrary, generatePlexMedia, generatePlexServer, Seed } from '@mock';
import { useLibraryStore, useMediaStore, useServerStore } from '@store';
import { AudioQuality, type PlexMediaFileInfoDTO, PlexMediaType, StreamType, VideoQuality } from '@dto';
import MovieMediaList from '@components/MediaOverview/MovieMediaList.vue';
import MediaList from '@components/MediaOverview/MediaList.vue';
import messages from '@/lang/en-US.json';

describe('Playable detail rows', () => {
	let pinia: Pinia;
	let wrapper: { unmount: () => void };
	beforeAll(() => baseSetup());
	beforeEach(() => {
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		wrapper?.unmount();
		vi.restoreAllMocks();
	});
	function plugins() {
		return [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })];
	}
	function playable(type: PlexMediaType) {
		const file = { duration: 93000, size: 5400, videoCodec: 'hevc', audioCodec: 'aac', audioQuality: AudioQuality.None };
		return generatePlexMedia({ config: { seed: 803 }, partialData: {
			type, id: 8, title: 'Feature', plexServerId: 2, plexLibraryId: 4, children: [],
			mediaData: [
				{ ...file, id: 15, plexApiMediaId: 50, plexApiPartId: 25, fileName: 'original.mkv', videoQuality: VideoQuality.FullHD,
					streams: [{ streamType: StreamType.Audio, language: 'Dutch' }] },
				{ ...file, id: 16, plexApiMediaId: 60, plexApiPartId: 26, fileName: 'alternative.mkv', videoQuality: VideoQuality.UHD_4K },
			],
		} });
	}

	test('Should open the clicked movie version and separate same-language tracks and their flags', async () => {
		// Arrange
		useServerStore().servers = [generatePlexServer({ id: 2, partialData: { name: 'Server A' } })];
		useLibraryStore().libraries = [generatePlexLibrary({ seed: new Seed(803), plexServerId: 2, type: PlexMediaType.Movie, partialData: { id: 4, title: 'Library B' } })];
		const opened = vi.spyOn(useNuxtApp().$telemetry, 'mediaDetailOpened');
		const loaded = vi.spyOn(useNuxtApp().$telemetry, 'mediaStreamsLoaded');
		const changed = vi.spyOn(useNuxtApp().$telemetry, 'mediaVersionSelected');
		const inspect = vi.spyOn(useMediaStore(), 'getMediaFileInfo').mockReturnValue(of([
			{ plexApiMediaId: 50, plexApiPartId: 25, partIndex: 0, streams: [{ streamType: StreamType.Audio, language: 'Dutch' }] },
			{ plexApiMediaId: 50, plexApiPartId: 26, partIndex: 0, streams: [{ streamType: StreamType.Audio, language: 'German' }] },
			{ plexApiMediaId: 60, plexApiPartId: 26, partIndex: 0, isOptimizedVersion: true, streams: [
				{ streamType: StreamType.Video, codec: 'h264', level: 41 },
				{ streamType: StreamType.Audio, language: 'English', title: 'Main', codec: 'dca', format: 'DTS-HD MA', isDefault: true },
				{ streamType: StreamType.Audio, language: 'English', title: 'Commentary', codec: 'aac', format: 'AAC', isSelected: true },
				{ streamType: StreamType.Subtitle, format: 'PGS', forced: true },
			] },
		]));
		const movie = await mountSuspended(MovieMediaList, { props: { mediaItem: playable(PlexMediaType.Movie) }, global: { plugins: plugins() } });
		wrapper = movie;
		expect(inspect).not.toHaveBeenCalled();
		expect(movie.text()).not.toContain('Feature');
		expect(movie.find('[data-cy="movie-media-list-root-total-selected-count"]').exists()).toBe(false);
		await movie.get('[aria-label="Selection original.mkv"]').trigger('click');
		expect(movie.get('[data-cy="movie-media-list-root-total-selected-count"]').text()).toMatch(/^1\s+selected$/);

		// Act
		await movie.get('[aria-label="Media information for alternative.mkv"]').trigger('click');
		await flushPromises();

		// Assert
		expect(inspect).toHaveBeenCalledExactlyOnceWith(8, PlexMediaType.Movie);
		const dialog = document.querySelector('.media-info-dialog')!;
		expect(document.querySelector('.media-info-dialog__title')?.textContent).toBe('Media information for alternative.mkv');
		expect(dialog.textContent).not.toMatch(/Library B|Server A|Feature/);
		const fileName = dialog.querySelector('dl:has(.media-info-dialog__filename)')!;
		expect(fileName.querySelector('dt')?.textContent).toBe('File name');
		expect(fileName.querySelector('dd')?.textContent).toBe('alternative.mkv');
		const tabs = dialog.querySelector('[role="tablist"][aria-orientation="vertical"]')!;
		expect(tabs.querySelector('[aria-selected="true"]')?.textContent).toContain('alternative.mkv');
		const rows = [...dialog.querySelectorAll('.media-info-dialog__stream')].map((row) => row.textContent);
		expect(rows.filter((text) => text?.includes('English'))).toEqual([
			expect.stringMatching(/Main.*Default track/), expect.stringMatching(/Commentary.*Selected track/),
		]);
		expect(rows).toContainEqual(expect.stringMatching(/Track 1.*PGS.*Forced/));
		expect([...dialog.querySelectorAll('h3')].map((heading) => heading.textContent)).toEqual(['File', 'Video', 'Audio tracks (2)', 'Subtitles (1)']);
		expect([...dialog.querySelectorAll('.media-info-dialog__specs span')].map((node) => node.textContent)).toEqual(['Codec: dca', 'Format: DTS-HD MA', 'AAC', 'PGS']);
		expect(dialog.textContent).toContain('Encoding level4.1');
		expect(dialog.textContent).toContain('Optimized versionYes');
		expect(dialog.textContent).not.toMatch(/German|Dutch|Embedded|External|HDR/);

		tabs.querySelector<HTMLElement>('[role="tab"][aria-selected="false"]')!.click();
		await flushPromises();
		expect(document.querySelector('.media-info-dialog__title')?.textContent).toBe('Media information for original.mkv');
		const panel = dialog.querySelector('[role="tabpanel"]')!;
		expect(panel.getAttribute('aria-labelledby')).toBe(tabs.querySelector('[aria-selected="true"]')?.id);
		expect(panel.querySelector('.media-info-dialog__filename')?.textContent).toBe('original.mkv');
		expect(panel.textContent).toContain('Dutch');
		expect(panel.textContent).not.toMatch(/German|English|Commentary|Optimized version|Encoding level/);
		expect(inspect).toHaveBeenCalledTimes(1);
		const item = expect.objectContaining({ id: 8, type: PlexMediaType.Movie });
		expect(opened).toHaveBeenCalledExactlyOnceWith(item, 'files');
		expect(loaded).toHaveBeenCalledExactlyOnceWith(item, 'live', new Set([StreamType.Video, StreamType.Audio, StreamType.Subtitle]), true);
		expect(changed).toHaveBeenCalledExactlyOnceWith(item);
	});

	test('Should render each technical fact once and keep file and stream bitrates distinct', async () => {
		const response = new Subject<PlexMediaFileInfoDTO[]>();
		vi.spyOn(useMediaStore(), 'getMediaFileInfo').mockReturnValue(response);
		const mediaItem = playable(PlexMediaType.Movie);
		mediaItem.mediaData = mediaItem.mediaData.slice(0, 1);
		Object.assign(mediaItem.mediaData[0]!, { audioCodec: 'eac3', audioSampleRateHz: 48000, audioBitrateKbps: 1024, audioChannelLayout: '7.1' });
		const movie = await mountSuspended(MovieMediaList, { props: { mediaItem }, global: { plugins: plugins() } });
		wrapper = movie;
		await movie.get('[aria-label="Media information for original.mkv"]').trigger('click');
		await flushPromises();
		const dialog = document.querySelector('.media-info-dialog')!;
		expect(document.querySelector('.media-info-dialog__title')?.textContent).toBe('Media information for original.mkv');
		expect(dialog.querySelector('[role="tablist"]')).toBeNull();
		expect(dialog.querySelector('[role="status"]')?.textContent).toBe('Loading stream details…');
		expect(dialog.querySelector('.media-info-dialog__filename')?.textContent).toBe('original.mkv');
		expect([...dialog.querySelectorAll('h3')].map((heading) => heading.textContent)).toEqual(['File', 'Video', 'Audio tracks (1)']);
		expect(dialog.textContent).toContain('Dutch');
		response.next([{
			plexApiMediaId: 50, plexApiPartId: 25, partIndex: 0, width: 3840, height: 1632, aspectRatio: 2.3499999046325684,
			isAccessible: false, isAvailable: true, isOptimizedVersion: false,
			bitrateKbps: 10000, videoProfile: 'main 10', videoFrameRate: '24p', streams: [
				{ streamType: StreamType.Video, width: 3840, height: 1632, codec: 'hevc', profile: 'main 10', frameRate: 23.976, bitrateKbps: 9000,
					level: 153, scanType: 'progressive', chromaSubsampling: '4:2:0', hdrFormat: 'Dolby Vision', dolbyVisionProfile: 8, colorPrimaries: 'bt2020', colorTransfer: 'smpte2084' },
				{ streamType: StreamType.Audio, language: 'English', title: 'Dolby Digital Plus / 7.1 / 48 kHz / 1024 kbps', codec: 'eac3', channelLayout: '7.1', bitrateKbps: 1024, sampleRateHz: 48000, isSelected: true },
				{ streamType: StreamType.Subtitle, language: 'English', languageCode: 'eng', title: 'SDH / ENG', codec: 'srt', hearingImpaired: true, isDefault: true, isExternal: true },
				{ streamType: StreamType.Subtitle, codec: 'pgs', isExternal: false },
				{ streamType: StreamType.Subtitle },
				{ streamType: StreamType.Subtitle, language: 'English' },
			],
		}]);
		await movie.vm.$nextTick();
		const values = [...dialog.querySelectorAll('.media-info-dialog__part dd, .media-info-dialog__specs span, .q-glow-chip')].map((node) => node.textContent?.trim());
		expect([...dialog.querySelectorAll('h3')].map((heading) => heading.textContent)).toEqual(['File', 'Video', 'Audio tracks (1)', 'Subtitles (4)']);
		const facts = Object.fromEntries([...dialog.querySelectorAll('dl')].map((dl) => [dl.querySelector('dt')?.textContent, dl.querySelector('dd')?.textContent]));
		expect(facts).toMatchObject({
			Accessible: 'No', Available: 'Yes', 'Optimized version': 'No', 'Encoding level': '5.1', 'Scan type': 'progressive',
			'Chroma subsampling': '4:2:0', 'Dolby Vision profile': '8', 'Color primaries': 'bt2020', 'Transfer characteristics': 'smpte2084',
		});
		for (const value of ['2.35', '3840 × 1632', 'hevc', 'main 10', '23.976 fps', 'Dolby Vision', '10.0 Mbps', '9.0 Mbps', 'eac3', '7.1', '48.0 kHz', '1.0 Mbps', 'Selected track', 'Default track', 'SDH', 'Embedded', 'External'])
			expect(values.filter((text) => text === value)).toEqual([value]);
		expect([...dialog.querySelectorAll('.media-info-dialog__stream strong')].map((node) => node.textContent)).toEqual(['English', 'English (eng)', 'Track 2', 'Track 3', 'English']);
		expect(dialog.textContent).not.toMatch(/2\.34999|24p|1024 kbps|Dolby Digital Plus|Dutch|ENG/);
	});

	test('Should retain the synced file when episode inspection fails', async () => {
		// Arrange
		const inspect = vi.spyOn(useMediaStore(), 'getMediaFileInfo').mockReturnValue(throwError(() => new Error('unavailable')));
		const loaded = vi.spyOn(useNuxtApp().$telemetry, 'mediaStreamsLoaded');
		const episode = playable(PlexMediaType.Episode);
		const season = { ...episode, type: PlexMediaType.Season, title: 'Season', mediaData: [], children: [episode], childCount: 1 };
		const show = { ...season, type: PlexMediaType.TvShow, title: 'Show', children: [season] };
		const list = await mountSuspended(MediaList, {
			props: { mediaItem: show, useQTable: true, disableIntersection: true, disableHighlight: true }, global: { plugins: plugins() },
		});
		wrapper = list;
		expect(list.get('[data-cy="media-list-root-checkbox"]').text()).toBe('Select all');
		expect(list.get('.q-expansion-item .q-item').text()).toContain('Season');
		await list.get('.q-expansion-item .q-item').trigger('click');
		expect(inspect).not.toHaveBeenCalled();

		// Act
		await list.get('tbody .row-title').trigger('click');
		await flushPromises();

		// Assert
		expect(inspect).toHaveBeenCalledExactlyOnceWith(8, PlexMediaType.Episode);
		expect(loaded).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ id: 8, type: PlexMediaType.Episode }), 'failed', new Set([StreamType.Audio]), true);
		const dialog = document.querySelector('.media-info-dialog')!;
		expect(document.querySelector('.media-info-dialog__title')?.textContent).toBe('Media information for original.mkv');
		expect(dialog.textContent).toContain('Dutch');
		expect(dialog.textContent).toContain('aac');
		expect(dialog.textContent).toContain('hevc');
		expect(dialog.textContent).toContain('Showing stored file information');
		expect(dialog.textContent).not.toMatch(/Subtitles|Accessible|Available|Optimized version/);
	});
});
