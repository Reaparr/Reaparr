import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia } from 'pinia';
import { createI18n } from 'vue-i18n';
import { of, Subject } from 'rxjs';
import { baseSetup } from '@services-test-base';
import { generatePlexMedia, generatePlexServer } from '@mock';
import { useMediaStore, useServerStore } from '@store';
import messages from '@/lang/en-US.json';
import MediaDetailsSummary from '@components/MediaOverview/MediaDetailsSummary.vue';
import { PlexMediaType, type PlexMediaEnrichmentDTO } from '@dto';

describe('MediaDetailsSummary', () => {
	let pinia = createPinia();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => vi.restoreAllMocks());
	function render(attachTo?: HTMLElement) {
		const mediaItem = generatePlexMedia({ config: { seed: 765 }, partialData: {
			id: 12, plexLibraryId: 204, type: PlexMediaType.Movie, imdbId: 'tt1234567', tmdbId: 42, rating: 9.8,
			genres: [{ id: 1, name: 'Drama' }], cast: ['First', 'Second', 'Third', 'Fourth', 'Fifth'],
			roles: [{ id: 83, name: 'Second' }], countryFilters: [{ id: 37, name: 'Canada' }],
			plexServerId: 2, plexApiRatingKey: 123, originallyAvailableAt: null, year: 2020,
		} });
		return mountSuspended(MediaDetailsSummary, {
			attachTo,
			props: { mediaItem },
			global: { plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});
	}
	test('Should link to the matching Plex server when its identity becomes available', async () => {
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(of({ links: [] }));
		const servers = useServerStore();
		servers.servers = [generatePlexServer({ id: 1, partialData: { machineIdentifier: 'other' } })];
		const wrapper = await render();
		const selector = 'nav a[href^="https://app.plex.tv/"]';
		expect(wrapper.find(selector).exists()).toBe(false);

		servers.servers.push(generatePlexServer({ id: 2, partialData: { machineIdentifier: 'server/name' } }));
		await wrapper.vm.$nextTick();

		expect(wrapper.get(selector).attributes('href')).toBe('https://app.plex.tv/desktop/#!/server/server%2Fname/details?key=%2Flibrary%2Fmetadata%2F123');
		wrapper.unmount();
	});

	test('Should link directly to known provider ids without inventing ratings', async () => {
		// Arrange
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(of({ links: [], imdbRating: 8.5, originalTitle: 'Le Voyage', writers: ['Writer'] }));

		// Act
		const wrapper = await render(document.body);

		// Assert
		expect(wrapper.findAll('nav a').map((link) => link.attributes('href'))).toEqual([
			'https://www.imdb.com/title/tt1234567/',
			'https://www.themoviedb.org/movie/42',
			'https://letterboxd.com/tmdb/42/',
			'https://trakt.tv/movies/tt1234567',
			'https://mdblist.com/movie/tt1234567',
			'https://moviechat.org/tt1234567/',
		]);
		const facts = wrapper.get('.media-detail-facts');
		expect(facts.findAll('strong').slice(0, 2).map((label) => label.text())).toEqual(['Original title', 'Studio']);
		expect(facts.text()).toContain('Le Voyage');
		expect(wrapper.find('a[href*="genreId"]').exists()).toBe(false);
		expect(wrapper.text()).toContain('2020');
		expect(wrapper.get('a').text()).toBe('IMDb · 8.5');
		expect(wrapper.text()).not.toContain('9.8');
		expect(wrapper.text()).not.toContain('Fifth');
		expect(wrapper.find('a[href*="countryId"]').exists()).toBe(false);
		expect(wrapper.get('.media-detail-toggle').text()).toContain('Show cast');
		await wrapper.get('.media-detail-toggle').trigger('click');
		expect(wrapper.findAll('.media-detail-summary__cast li').map((entry) => entry.text())).toEqual(['First', 'Second', 'Third', 'Fourth', 'Fifth']);
		expect(wrapper.text()).toContain('Writer');
		expect(wrapper.get('.media-detail-panel').text()).not.toContain('Le Voyage');
		expect(wrapper.get('.media-detail-toggle').text()).toContain('Hide cast');
		expect(wrapper.get('.media-detail-summary__cast').isVisible()).toBe(true);
		await wrapper.get('.media-detail-toggle').trigger('click');
		expect(wrapper.get('.media-detail-toggle').attributes('aria-expanded')).toBe('false');
		expect(wrapper.get('.media-detail-summary__cast').isVisible()).toBe(false);
		wrapper.unmount();
	});

	test('Should keep the primary facts stable and only load available portraits when credits are expanded', async () => {
		const live = new Subject<PlexMediaEnrichmentDTO>();
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(live);
		const wrapper = await render();
		const primary = wrapper.get('.media-detail-summary__fields').text();
		expect(wrapper.get('nav').attributes('aria-busy')).toBe('true');
		expect(wrapper.text()).not.toContain('First');
		live.next({
			cast: ['Actor', 'Second'], castPortraits: { Actor: 'https://metadata-static.plex.tv/people/portrait.jpg' },
			directors: ['Director name'], links: [{ label: 'Radarr (Movies)', url: 'https://radarr.test/movie/feature' }],
		});
		await wrapper.vm.$nextTick();
		expect(wrapper.get('nav').attributes('aria-busy')).toBe('false');
		expect(wrapper.get('.media-detail-summary__fields').text()).toBe(primary);
		expect(wrapper.find('.media-detail-summary__cast').exists()).toBe(false);
		const managed = wrapper.get('a[href="https://radarr.test/movie/feature"]');
		expect(managed.text()).toBe('Radarr (Movies)');
		expect(managed.get('img').attributes('src')).toBe('/img/logo/radarr.svg');
		await wrapper.get('.media-detail-toggle').trigger('click');
		expect(wrapper.text()).toContain('Director name');
		const credits = wrapper.findAll('.media-detail-summary__cast li');
		expect(credits.map((entry) => entry.text())).toEqual(['Actor', 'Second']);
		expect(credits[0]!.find('a').exists()).toBe(false);
		expect(credits[1]!.get('a[href="/movies/204?roleId=83"]').text()).toBe('Second');
		const photo = credits[0]!.get('.media-detail-portrait__photo').element as HTMLElement;
		expect(photo.style.backgroundImage).toContain('https://metadata-static.plex.tv/people/portrait.jpg');
		expect(credits[1]!.get('.media-detail-portrait').attributes('data-initials')).toBe('S');
		expect(credits[1]!.find('.media-detail-portrait__photo').exists()).toBe(false);
		await wrapper.get('.media-detail-toggle').trigger('click');
		await wrapper.get('.media-detail-toggle').trigger('click');
		expect(wrapper.get('.media-detail-portrait__photo').element).toBe(photo);
		wrapper.unmount();
	});

	test('Should distinguish an untracked movie from a managed copy and avoid duplicate Trakt links', async () => {
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(of({ links: [
			{ label: 'Radarr (HD)', url: 'https://radarr.test/movie/feature' },
			{ label: 'Radarr (4K)', url: 'https://radarr.test/4k/add/new?term=tmdb%3A42' },
			{ label: 'Trakt', url: 'https://trakt.tv/movies/321' },
		] }));
		const wrapper = await render();
		expect(wrapper.get('a[href="https://radarr.test/movie/feature"]').text()).toBe('Radarr (HD)');
		expect(wrapper.get('a[href="https://radarr.test/4k/add/new?term=tmdb%3A42"]').text()).toBe('Add to Radarr (4K)');
		expect(wrapper.findAll('a[href*="trakt.tv"]').map((link) => link.attributes('href'))).toEqual(['https://trakt.tv/movies/321']);
		wrapper.unmount();
	});

	test('Should reveal the remaining cast without replacing the initial portraits', async () => {
		const cast = Array.from({ length: 72 }, (_, index) => `Actor ${index + 1}`);
		vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValue(of({ links: [], cast }));
		const wrapper = await render();
		await wrapper.get('.media-detail-toggle').trigger('click');
		const credits = wrapper.get('.media-detail-summary__cast');
		expect(credits.findAll('li').map((item) => item.text())).toEqual(cast.slice(0, 6));
		expect(credits.get('button').text()).toContain('Show all 72 cast members');
		await credits.get('button').trigger('click');
		expect(credits.findAll('li').map((item) => item.text())).toEqual(cast);
		await credits.get('button').trigger('click');
		expect(credits.findAll('li').map((item) => item.text())).toEqual(cast.slice(0, 6));
		wrapper.unmount();
	});

	test('Should keep synced metadata and discard late enrichment after changing titles', async () => {
		// Arrange
		const first = new Subject<PlexMediaEnrichmentDTO>();
		const second = new Subject<PlexMediaEnrichmentDTO>();
		const load = vi.spyOn(useMediaStore(), 'getMediaEnrichment').mockReturnValueOnce(first).mockReturnValueOnce(second);
		const wrapper = await render();
		expect(wrapper.text()).toContain('2020');

		// Act
		await wrapper.setProps({ mediaItem: generatePlexMedia({ config: { seed: 766 }, partialData: {
			id: 13, plexServerId: 2, plexLibraryId: 32, type: PlexMediaType.TvShow, tvdbId: 99, genres: [{ id: 2, name: 'Comedy' }],
		} }) });
		first.next({ links: [], directors: ['Stale'] });
		second.error(new Error('offline'));
		await wrapper.vm.$nextTick();

		// Assert
		expect(load.mock.calls).toEqual([[12, PlexMediaType.Movie], [13, PlexMediaType.TvShow]]);
		expect(wrapper.text()).not.toContain('Stale');
		expect(wrapper.find('a[href*="imdb.com"]').exists()).toBe(false);
		expect(wrapper.get('a[href="https://thetvdb.com/dereferrer/series/99"]').text()).toBe('TVDB');
		wrapper.unmount();
	});
});
