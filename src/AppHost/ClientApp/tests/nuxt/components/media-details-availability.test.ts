import { beforeAll, describe, expect, test, vi } from 'vitest';
import MediaDetailFilterLinks from '@components/MediaOverview/MediaDetailFilterLinks.vue';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia } from 'pinia';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import { generatePlexMedia } from '@mock';
import messages from '@/lang/en-US.json';
import MediaDetailsAvailability from '@components/MediaOverview/MediaDetailsAvailability.vue';
import { AudioQuality, PlexMediaType, StreamType, VideoQuality } from '@dto';

describe('MediaDetailsAvailability', () => {
	beforeAll(() => baseSetup());
	test('Should combine language names and resolutions only across this library’s episode files', async () => {
		// Arrange
		const pinia = createPinia();
		setActivePinia(pinia);
		const scope = { plexLibraryId: 4, plexServerId: 2 };
		const episode = (id: number, languageFilter: string, videoQuality: VideoQuality, qualityId: number) => generatePlexMedia({
			config: { seed: id }, partialData: { ...scope, id, type: PlexMediaType.Episode, children: [], mediaData: [{
				id, plexApiMediaId: id, plexApiPartId: id, fileName: 'episode.mkv', duration: 10000, size: 1200,
				videoQuality, qualityId, videoCodec: 'hevc', audioCodec: 'aac', audioQuality: AudioQuality.None,
				streams: [{ streamType: StreamType.Audio, languageFilter }, { streamType: StreamType.Subtitle, language: 'Dutch', languageFilter: 'nld' },
					{ streamType: StreamType.Audio, language: null }, { streamType: StreamType.Audio, language: 'Portuguese', languageFilter: 'pt-br' }],
			}] },
		});
		const season = generatePlexMedia({ config: { seed: 11 }, partialData: { ...scope, type: PlexMediaType.Season, mediaData: [], children: [
			episode(1, 'eng', VideoQuality.FullHD, 7), episode(2, 'eng', VideoQuality.UHD_4K, 9),
			{ ...episode(3, 'spa', VideoQuality.HD, 6), plexLibraryId: 5 },
		] } });
		const mediaItem = generatePlexMedia({ config: { seed: 12 }, partialData: { ...scope, type: PlexMediaType.TvShow, genres: [], mediaData: [], children: [season] } });

		// Act
		const wrapper = await mountSuspended(MediaDetailsAvailability, {
			props: { mediaItem },
			global: { plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});

		// Assert
		expect(wrapper.text().match(/English/g)).toHaveLength(1);
		expect(wrapper.text().match(/Dutch/g)).toHaveLength(1);
		expect(wrapper.text()).not.toContain('Spanish');
		expect(wrapper.findAll('a').map((link) => link.attributes('href')).sort()).toEqual([
			'/tvshows/4?audioLanguage=eng', '/tvshows/4?audioLanguage=pt-br',
			'/tvshows/4?qualityId=7', '/tvshows/4?qualityId=9', '/tvshows/4?subtitleLanguage=nld',
		]);
		expect(wrapper.get('a[href="/tvshows/4?audioLanguage=pt-br"]').text()).toContain('Brazil');
		expect(wrapper.get('a[href="/tvshows/4?qualityId=7"]').text()).toContain('1080p');
		expect(wrapper.get('a[href="/tvshows/4?qualityId=9"]').text()).toContain('2160p');
		wrapper.unmount();
	});

	test('Should wrap five genres without a toggle and reserve a row for six', async () => {
		const pinia = createPinia();
		setActivePinia(pinia);
		const genres = ['Action', 'Comedy', 'Drama', 'Fantasy', 'Mystery', 'Thriller'].map((name, index) => ({ id: index + 1, name }));
		const mediaItem = generatePlexMedia({ config: { seed: 12 }, partialData: {
			type: PlexMediaType.Movie, plexServerId: 2, plexLibraryId: 4, genres, mediaData: [], children: [],
		} });
		const wrapper = await mountSuspended(MediaDetailsAvailability, {
			props: { mediaItem },
			global: { plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});
		const group = wrapper.get('.media-detail-availability__item');
		expect(group.classes()).toContain('media-detail-availability__item--wide');
		expect(group.find('button').exists()).toBe(true);
		await wrapper.setProps({ mediaItem: { ...mediaItem, genres: genres.slice(0, 5) } });
		expect(group.classes()).not.toContain('media-detail-availability__item--wide');
		expect(group.find('button').exists()).toBe(false);
		expect(group.findAll('a').map((link) => link.text())).toEqual(['Action', 'Comedy', 'Drama', 'Fantasy', 'Mystery']);
		wrapper.unmount();
	});

	test('Should fit complete subtitle links, expand all twenty and adapt to a wider row', async () => {
		const options = 'eng fra nld deu por spa ita pol jpn swe dan fin nor kor rus ara tur zho ell hun'.split(' ').map((id) => ({ id, label: id }));
		const mediaItem = generatePlexMedia({ config: { seed: 238 }, partialData: { type: PlexMediaType.TvShow, plexServerId: 2, plexLibraryId: 238 } });
		let resize: () => void;
		vi.stubGlobal('ResizeObserver', class {
			constructor(callback: () => void) { resize = callback; }
			observe() {}
			disconnect() {}
		});
		const wrapper = await mountSuspended(MediaDetailFilterLinks, {
			props: { mediaItem, options, filter: 'subtitleLanguage', label: 'Subtitles', collapsible: true },
			global: { plugins: [createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});
		try {
			let width = 300;
			const row = wrapper.get('.media-detail-filters').element as HTMLElement;
			row.style.columnGap = '8px';
			Object.defineProperty(row, 'clientWidth', { get: () => width });
			const button = wrapper.get('button');
			Object.defineProperty(button.element, 'offsetWidth', { value: 80 });
			for (const chip of wrapper.findAll('.media-detail-filters__value'))
				vi.spyOn(chip.element, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, 60, 32));
			resize!();
			await wrapper.vm.$nextTick();
			const visible = () => wrapper.findAll('.media-detail-filters__value:not(.media-detail-filters__hidden) a');
			expect(visible().map((link) => link.text())).toEqual(['eng', 'fra', 'nld']);
			expect(button.text()).toContain('+17 more');
			await button.trigger('click');
			expect(visible().map((link) => link.attributes('href'))).toEqual(options.map(({ id }) => `/tvshows/238?subtitleLanguage=${id}`));
			await button.trigger('click');
			expect(visible()).toHaveLength(3);
			width = 1400;
			resize!();
			await wrapper.vm.$nextTick();
			expect(visible()).toHaveLength(20);
			expect(button.classes()).toContain('media-detail-filters__hidden');
		} finally {
			wrapper.unmount();
			vi.unstubAllGlobals();
			vi.restoreAllMocks();
		}
	});

	test('Should link only audio languages from tracks belonging to the artist’s albums', async () => {
		// Arrange
		const pinia = createPinia();
		setActivePinia(pinia);
		const scope = { plexLibraryId: 4, plexServerId: 2 };
		const track = (id: number, parentId: number, languageFilter: string) => generatePlexMedia({
			config: { seed: id }, partialData: { ...scope, id, parentId, type: PlexMediaType.MusicTrack, children: [], mediaData: [{
				id, plexApiMediaId: id, plexApiPartId: id, fileName: 'track.flac', duration: 10000, size: 1200,
				videoQuality: VideoQuality.None, videoCodec: '', audioCodec: 'flac', audioQuality: AudioQuality.None,
				streams: [{ streamType: StreamType.Audio, languageFilter }, { streamType: StreamType.Lyrics, languageFilter: 'nld' }],
			}] },
		});
		const album = generatePlexMedia({ config: { seed: 11 }, partialData: {
			...scope, id: 11, parentId: 12, type: PlexMediaType.MusicAlbum, mediaData: [], children: [track(1, 11, 'eng'), track(2, 14, 'spa')],
		} });
		const mediaItem = generatePlexMedia({ config: { seed: 12 }, partialData: {
			...scope, id: 12, type: PlexMediaType.MusicArtist, genres: [], mediaData: [], children: [album],
		} });

		// Act
		const wrapper = await mountSuspended(MediaDetailsAvailability, {
			props: { mediaItem },
			global: { plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});

		// Assert
		expect(wrapper.findAll('a').map((link) => link.attributes('href'))).toEqual(['/music/4?audioLanguage=eng']);
		wrapper.unmount();
	});
});
