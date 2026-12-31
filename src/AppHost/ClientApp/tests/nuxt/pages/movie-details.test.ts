import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended, mockNuxtImport } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { of } from 'rxjs';
import { flushPromises } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';
import messages from '@/lang/en-US.json';
import { baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import { generatePlexMedia, generateResultDTO } from '@mock';
import { AudioQuality, PlexMediaType, StreamType, VideoQuality } from '@dto';
import { useMediaStore } from '@store';
import { resetMediaOverviewCommandsBus } from '@/composables/event-bus';
import MovieDetails from '@/pages/movies/[libraryId]/details/[movieId].vue';

mockNuxtImport('useRoute', () => () => ({ params: { libraryId: '0', movieId: '12' } }));

describe('Movie details', () => {
	let pinia: Pinia;
	let { mock } = baseVars();
	let mounted: { unmount: () => void };
	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		mock.onGet('/api/PlexMedia/file-info/12').reply(200, generateResultDTO([]));
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		mounted?.unmount();
		vi.restoreAllMocks();
		resetMediaOverviewCommandsBus();
	});

	async function render(secondMediaId: number) {
		const movie = generatePlexMedia({ config: { seed: 765 }, partialData: {
			id: 12, type: PlexMediaType.Movie, plexLibraryId: 204, plexServerId: 2, comparisonId: 4,
			title: 'The 40-Year-Old Virgin', children: [], mediaSize: 2048, genres: [{ id: 17, name: 'Comedy' }],
			countryFilters: [{ id: 37, name: 'Canada' }],
			mediaData: [70, secondMediaId].map((plexApiMediaId, index) => ({
				id: index + 1, plexApiMediaId, plexApiPartId: 101 + index, fileName: `part-${index + 1}.mkv`,
				duration: 9000, size: 1024, videoQuality: VideoQuality.FullHD, qualityId: 7,
				videoCodec: 'h264', audioCodec: 'aac', audioQuality: AudioQuality.None,
				streams: [
					{ streamType: StreamType.Audio, language: 'English', languageFilter: 'eng' },
					{ streamType: StreamType.Subtitle, language: 'Dutch', languageFilter: 'nld' },
				],
			})),
		} });
		vi.spyOn(useMediaStore(), 'getMediaDataDetailById').mockReturnValue(of(movie));
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(of({ links: [] }));
		const wrapper = await mountSuspended(MovieDetails, { global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			stubs: {
				QPage: { template: '<main><slot /></main>' }, QScroll: { template: '<section><slot /></section>' },
				MediaOverviewBar: true, MediaPosterImage: true, DownloadConfirmation: true,
			},
		} });
		mounted = wrapper;
		return wrapper;
	}

	test('Should hide the count for one multipart version and link each filter to the source library', async () => {
		const wrapper = await render(70);
		const summary = wrapper.get('[data-cy="media-detail-summary-12"]');
		expect(summary.text()).not.toContain('Available versions:');
		expect(summary.text()).not.toContain('Total size:');
		expect(wrapper.text().match(/The 40-Year-Old Virgin/g)).toHaveLength(1);
		expect(wrapper.text()).toContain('part-1.mkv + part-2.mkv');
		expect(wrapper.get('.media-quality-container').text()).toBe('Full HD (1080p)');
		expect(summary.find('.media-detail-filters').exists()).toBe(false);
		expect(wrapper.get('[data-cy="media-detail-availability"]').findAll('a').map((link) => link.attributes('href'))).toEqual([
			'/movies/204?genreId=17', '/movies/204?countryId=37',
			'/movies/204?qualityId=7', '/movies/204?audioLanguage=eng', '/movies/204?subtitleLanguage=nld',
		]);
	});

	test('Should open the movie comparison rather than file information from a version badge', async () => {
		const wrapper = await render(71);
		mock.onGet('/api/PlexMedia/comparison-details/12').reply(200, generateResultDTO({ rows: [] }));
		await wrapper.get('tbody tr:nth-child(2) [data-cy="episode-comparison-chip-HigherQuality"]').trigger('click');
		await flushPromises();

		expect(document.querySelector('[data-cy="media-comparison-details-dialog"]')?.textContent).toContain('The 40-Year-Old Virgin');
		expect(document.querySelector('.media-info-dialog')).toBeNull();
		expect(mock.history.get.at(-1)).toMatchObject({ url: '/api/PlexMedia/comparison-details/12', params: { type: PlexMediaType.Movie } });
	});

	test('Should show distinct versions without repeating the header size', async () => {
		const wrapper = await render(71);
		expect(mock.history.get.map((request) => [request.url, request.params])).toEqual([
			['/api/PlexMedia/file-info/12', { type: PlexMediaType.Movie }],
		]);
		const facts = wrapper.get('.media-detail-facts');
		expect(facts.text()).toMatch(/Available versions:\s*2/);
		expect(facts.text()).not.toContain('Total size:');
	});
});
