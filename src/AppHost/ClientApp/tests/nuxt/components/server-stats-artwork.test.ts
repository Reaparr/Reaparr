import { afterEach, beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import type { VueWrapper } from '@vue/test-utils';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { PlexMediaType } from '@dto';
import { generatePlexLibrary, generateResultDTO, Seed } from '@mock';
import { useLibraryStore } from '@store';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexLibraryPaths } from '@api-urls';
import ServerStatsArtwork from '@/components/Dialogs/ServerDialog/ServerStats/ServerStatsArtwork.vue';
import messages from '@/lang/en-US.json';

describe('ServerStatsArtwork - all supported library types', () => {
	let { mock } = baseVars();
	let wrapper: VueWrapper | undefined;

	beforeAll(() => baseSetup());
	beforeEach(async () => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		await subscribeSpyTo(useLibraryStore().setup()).onComplete();
		const seed = new Seed(744);
		useLibraryStore().libraries = [
			generatePlexLibrary({ seed, plexServerId: 1, type: PlexMediaType.PhotoAlbum, partialData: { id: 1, title: 'Photos', count: 2, photoImageCount: 1234, mediaSize: 900 } }),
			generatePlexLibrary({ seed, plexServerId: 1, type: PlexMediaType.MusicArtist, partialData: { id: 2, title: 'Music', count: 3, musicTrackCount: 5678, mediaSize: 800 } }),
			generatePlexLibrary({ seed, plexServerId: 1, type: PlexMediaType.OtherVideos, partialData: { id: 3, title: 'Videos', count: 4, otherVideoCount: 90, mediaSize: 700 } }),
		];
	});
	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
	});

	test.each(['summary', 'detailed'] as const)('Should render accurate new totals in %s export artwork and omit unsupported sizes', async (mode) => {
		// Arrange
		const stats = useLibraryStore().getServerStats(1);

		// Act
		wrapper = await mountSuspended(ServerStatsArtwork, {
			props: { serverName: 'Media server', serverEnabled: true, stats, mode, exportMode: true },
			global: { plugins: [createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});

		// Assert
		const metrics = wrapper.get('.server-stats-artwork__metrics');
		expect(metrics.get('[data-media-type="PhotoImage"]').attributes('aria-label')).toBe('Photos: 1,234');
		expect(metrics.get('[data-media-type="MusicTrack"]').attributes('aria-label')).toBe('Tracks: 5,678');
		expect(metrics.get('[data-media-type="OtherVideos"]').attributes('aria-label')).toBe('Other Videos: 90');
		expect(metrics.get('[data-media-type="MusicTrack"] .server-stats-count__label').text()).toBe('Tracks');
		expect(metrics.get('[data-media-type="PhotoImage"] .server-stats-count__label').text()).toBe('Photos');
		expect(metrics.find('[data-media-type="Movie"]').exists()).toBe(false);
		expect(metrics.find('[data-media-type="TvShow"]').exists()).toBe(false);
		expect(wrapper.find('[data-cy="server-stats-indexing-status"]').exists()).toBe(false);
		if (mode === 'detailed') {
			const photos = wrapper.get('[data-library-id="1"]');
			const music = wrapper.get('[data-library-id="2"]');
			const videos = wrapper.get('[data-library-id="3"]');
			expect(photos.get('[data-media-type="PhotoImage"]').text()).toContain('1,234');
			expect(music.get('[data-media-type="MusicTrack"]').text()).toContain('5,678');
			expect(videos.get('[data-media-type="OtherVideos"]').text()).toContain('90');
			expect(wrapper.find('.server-stats-library__size').exists()).toBe(false);
		}
	});

	test('Should show unindexed counts but hide indexed empty counts and restore nonzero counts', async () => {
		// Arrange
		const libraryStore = useLibraryStore();
		libraryStore.libraries = libraryStore.libraries.map((library) => ({ ...library, syncedAt: null, photoImageCount: 0, musicTrackCount: 0, otherVideoCount: 0 }));
		wrapper = await mountSuspended(ServerStatsArtwork, {
			props: { serverName: 'Media server', serverEnabled: true, stats: libraryStore.getServerStats(1), mode: 'detailed' },
			global: { plugins: [createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});

		// Act
		const unknown = wrapper.get('[data-library-id="1"] [data-media-type="PhotoImage"]').attributes('aria-label');
		libraryStore.libraries = libraryStore.libraries.map((library) => ({ ...library, syncedAt: '2026-12-11T09:00:00.000Z' }));
		await wrapper.setProps({ stats: libraryStore.getServerStats(1) });

		// Assert
		expect(unknown).toBe('Photos: Not indexed');
		expect(wrapper.find('[data-media-type="PhotoImage"]').exists()).toBe(false);
		expect(wrapper.find('[data-media-type="MusicTrack"]').exists()).toBe(false);
		expect(wrapper.find('[data-media-type="OtherVideos"]').exists()).toBe(false);

		libraryStore.updateLibrary({ ...libraryStore.libraries[0]!, photoImageCount: 12 });
		await wrapper.setProps({ stats: libraryStore.getServerStats(1) });
		expect(wrapper.get('[data-library-id="1"] [data-media-type="PhotoImage"]').attributes('aria-label')).toBe('Photos: 12');
	});
});
