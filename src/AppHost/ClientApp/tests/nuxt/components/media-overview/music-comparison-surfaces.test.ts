import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent } from 'vue';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import { generatePlexMedia, generatePlexLibrary, generatePlexServer, generateSupportedSorts, Seed } from '@mock';
import { AudioQuality, PlexMediaComparisonState, PlexMediaType, VideoQuality } from '@dto';
import { MediaMetaDataTypes } from '@enums';
import { useDialogStore, useLibraryStore, useMediaOverviewStore, useServerStore, useSettingsStore } from '@store';
import MediaComparisonStateButton from '@/components/Common/MediaComparisonStateButton.vue';
import MediaPoster from '@/components/MediaOverview/PosterTable/MediaPoster.vue';
import MediaQTable from '@/components/MediaOverview/MediaTable/MediaQTable.vue';
import MediaFilterMenu from '@/components/MediaOverview/MediaFilterMenu.vue';
import messages from '@/lang/en-US.json';

const menuShell = defineComponent({ template: '<div><slot /></div>' });

describe('Music comparison overview surfaces', () => {
	let pinia: Pinia;
	const mounted: Array<{ unmount: () => void }> = [];
	beforeAll(() => baseSetup());
	beforeEach(() => {
		pinia = createPinia();
		setActivePinia(pinia);
	});
	afterEach(() => {
		mounted.forEach((wrapper) => wrapper.unmount());
		mounted.length = 0;
		vi.restoreAllMocks();
	});
	function plugins() {
		return [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })];
	}
	function item(type: PlexMediaType, comparisonId = 3) {
		return generatePlexMedia({
			config: { seed: 624 }, partialData: {
				id: 100, type, comparisonId, plexLibraryId: 4, plexServerId: 2,
				title: 'Comparison root', hasThumb: false, children: [],
			},
		});
	}

	test('Should keep artist quality labels informational while preserving the normal artist download', async () => {
		// Arrange
		const mediaItem = item(PlexMediaType.MusicArtist);
		mediaItem.qualities = [{
			mediaId: mediaItem.id, dataId: -1, mediaDataType: mediaItem.type,
			audioQuality: AudioQuality.FLAC16Bit441KHz, videoQuality: VideoQuality.None,
		}];
		const wrapper = await mountSuspended(MediaPoster, { props: { mediaItem }, global: { plugins: plugins() } });
		mounted.push(wrapper);
		const quality = wrapper.get('.media-poster-quality-bar');

		// Act / Assert
		expect(quality.text()).toContain('FLAC 16-bit 44.1 kHz');
		expect(quality.find('.q-chip--clickable').exists()).toBe(false);
		await quality.get('.q-chip').trigger('click');
		expect(wrapper.emitted('download')).toBeUndefined();
		await wrapper.get('.media-poster--actions button').trigger('click');
		expect(wrapper.emitted('download')).toEqual([[[expect.objectContaining({
			type: PlexMediaType.MusicArtist, mediaIds: [100], plexLibraryId: 4, plexServerId: 2, qualities: [],
		})]]]);
	});

	test.each([PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.OtherVideos])('Should retain explicit video quality downloads for %s posters', async (type) => {
		// Arrange
		const mediaItem = item(type);
		const quality = {
			mediaId: mediaItem.id, dataId: 401, mediaDataType: type,
			audioQuality: AudioQuality.None, videoQuality: VideoQuality.FullHD,
		};
		mediaItem.qualities = [quality];
		const wrapper = await mountSuspended(MediaPoster, { props: { mediaItem }, global: { plugins: plugins() } });
		mounted.push(wrapper);

		// Act
		await wrapper.get('.media-poster-quality-bar .q-chip--clickable').trigger('click');

		// Assert
		expect(wrapper.emitted('download')).toEqual([[[expect.objectContaining({
			type, mediaIds: [100], plexLibraryId: 4, plexServerId: 2, qualities: [quality],
		})]]]);
	});

	test.each([3, 5])('Should open actual artist-scoped comparison from Music poster state %s', async (comparisonId) => {
		// Arrange
		const mediaItem = item(PlexMediaType.MusicArtist, comparisonId);
		const open = vi.spyOn(useDialogStore(), 'openMediaComparisonDetailsDialog');
		const wrapper = await mountSuspended(MediaPoster, { props: { mediaItem }, global: { plugins: plugins() } });
		mounted.push(wrapper);

		// Act
		await wrapper.get(`[data-cy="comparison-chip-${comparisonId === 3 ? 'Missing' : 'Partial'}"]`).trigger('click');

		// Assert
		expect(wrapper.find('.mdi-music-note-off-outline').exists()).toBe(comparisonId === 3);
		expect(wrapper.find('.mdi-video-off-outline').exists()).toBe(false);
		expect(open).toHaveBeenCalledExactlyOnceWith(mediaItem);
	});

	test.each([0, 1, 2])('Should keep Music poster state %s status-only', async (comparisonId) => {
		// Arrange
		const open = vi.spyOn(useDialogStore(), 'openMediaComparisonDetailsDialog');
		const wrapper = await mountSuspended(MediaPoster, {
			props: { mediaItem: item(PlexMediaType.MusicArtist, comparisonId) }, global: { plugins: plugins() },
		});
		mounted.push(wrapper);

		// Act
		await wrapper.findComponent(MediaComparisonStateButton).get('button').trigger('click');

		// Assert
		expect(open).not.toHaveBeenCalled();
	});

	test.each([PlexMediaType.Movie, PlexMediaType.TvShow])('Should preserve %s poster upgrade details behavior', async (type) => {
		// Arrange
		const mediaItem = item(type, 4);
		const open = vi.spyOn(useDialogStore(), 'openMediaComparisonDetailsDialog');
		const wrapper = await mountSuspended(MediaPoster, { props: { mediaItem }, global: { plugins: plugins() } });
		mounted.push(wrapper);

		// Act
		await wrapper.get('[data-cy="comparison-chip-HigherQuality"]').trigger('click');

		// Assert
		expect(open).toHaveBeenCalledExactlyOnceWith(mediaItem);
	});

	test.each([PlexMediaType.PhotoAlbum, PlexMediaType.OtherVideos])('Should not render comparison on a %s poster', async (type) => {
		// Arrange / Act
		const wrapper = await mountSuspended(MediaPoster, { props: { mediaItem: item(type) }, global: { plugins: plugins() } });
		mounted.push(wrapper);

		// Assert
		expect(wrapper.findComponent(MediaComparisonStateButton).exists()).toBe(false);
	});

	test.each([
		[PlexMediaType.MusicArtist, true, true],
		[PlexMediaType.MusicAlbum, true, false],
		[PlexMediaType.MusicTrack, true, true],
		[PlexMediaType.PhotoImage, false, false],
		[PlexMediaType.OtherVideos, true, false],
		[PlexMediaType.Movie, true, true],
		[PlexMediaType.Episode, true, true],
	] as const)('Should gate table columns for %s without introducing unsupported quality or comparison', async (type, quality, comparison) => {
		// Arrange / Act
		const wrapper = await mountSuspended(MediaQTable, {
			props: { mediaItem: item(type), rows: [item(type)], selection: null }, global: { plugins: plugins() },
		});
		mounted.push(wrapper);

		// Assert
		const headers = wrapper.get('thead').text();
		expect(headers.includes('Quality')).toBe(quality);
		expect(headers.includes('Comparison state')).toBe(comparison);
		expect(wrapper.findComponent(MediaComparisonStateButton).exists()).toBe(comparison);
		expect(wrapper.find('.mdi-music-note-off-outline').exists()).toBe(type === PlexMediaType.MusicArtist || type === PlexMediaType.MusicTrack);
	});

	test.each([
		['nl', 'nld', ['nl', 'nld', 'dut'], true],
		['dut', 'nld', ['nl', 'nld', 'dut'], true],
		['nld', 'nld', ['nl', 'nld', 'dut'], true],
		['nn', 'nno', ['nn', 'nno'], true],
		['pt-br', 'por', ['por'], false],
		['es-419', 'es-419', ['es-419'], true],
		['und', 'nld', ['nl', 'nld', 'dut'], false],
		['bad_tag', 'nld', ['nl', 'nld', 'dut'], false],
		['cmn', 'zho', ['zho'], false],
	] as const)('Should compare language aliases for %s and %s without rewriting the selection', async (selected, option, equivalenceGroup, expectedSelected) => {
		// Arrange
		const mediaOverviewStore = useMediaOverviewStore();
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		mediaOverviewStore.libraryId = 0;
		mediaOverviewStore.metadataList.supportedSorts = generateSupportedSorts(PlexMediaType.Movie);
		mediaOverviewStore.availableAudioLanguages = [option];
		mediaOverviewStore.availableSubtitleLanguages = [option];
		mediaOverviewStore.languageEquivalents = { [option]: [...equivalenceGroup] };
		mediaOverviewStore.metadata.audioLanguage = selected;
		mediaOverviewStore.metadata.subtitleLanguage = selected;
		const wrapper = await mountSuspended(MediaFilterMenu, {
			global: { plugins: plugins(), stubs: {
				QMenu: menuShell,
				QVirtualScroll: { props: ['items'], template: '<div><slot v-for="item in items" :key="item.id" :item="item" /></div>' },
			} },
		});
		mounted.push(wrapper);

		for (const category of [MediaMetaDataTypes.AudioLanguage, MediaMetaDataTypes.SubtitleLanguage]) {
			await wrapper.get(`[data-cy="media-filter-menu-category-${category}"]`).trigger('click');
			const languageOption = wrapper.get(`[data-cy="media-filter-language-${category}-${option}"]`);
			expect(languageOption.attributes('aria-pressed')).toBe(String(expectedSelected));
			expect(languageOption.find('.mdi-check').exists()).toBe(expectedSelected);
			await wrapper.get('[data-cy="media-filter-back"]').trigger('click');
		}
		expect(mediaOverviewStore.metadata.audioLanguage).toBe(selected);
		expect(mediaOverviewStore.metadata.subtitleLanguage).toBe(selected);
	});

	test.each([false, true])('Should offer Music states without upgrades for owned=%s', async (owned) => {
		// Arrange
		const seed = new Seed(624);
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.MusicArtist;
		useLibraryStore().updateLibrary(generatePlexLibrary({ seed, plexServerId: 2, type: PlexMediaType.MusicArtist, partialData: { id: 4 } }));
		useServerStore().servers.push(generatePlexServer({ id: 2, config: { seed: 624 }, partialData: { owned } }));
		const mediaOverviewStore = useMediaOverviewStore();
		mediaOverviewStore.libraryId = 4;
		mediaOverviewStore.metadataList = {
			...mediaOverviewStore.metadataList,
			supportedSorts: generateSupportedSorts(PlexMediaType.MusicArtist),
		};
		const wrapper = await mountSuspended(MediaFilterMenu, {
			global: { plugins: plugins(), stubs: { QMenu: menuShell } },
		});
		mounted.push(wrapper);

		expect(wrapper.find(`[data-cy="media-filter-menu-category-${MediaMetaDataTypes.Quality}"]`).exists()).toBe(false);
		// Act
		await wrapper.get(`[data-cy="media-filter-menu-category-${MediaMetaDataTypes.ComparisonState}"]`).trigger('click');

		// Assert
		const states = wrapper.findAllComponents(MediaComparisonStateButton).map((button) => button.props('comparisonState'));
		expect(states).toEqual(expect.arrayContaining([
			PlexMediaComparisonState.NotCompared, PlexMediaComparisonState.Owned,
			PlexMediaComparisonState.Pending, PlexMediaComparisonState.Partial,
		]));
		expect(states.includes(PlexMediaComparisonState.Missing)).toBe(!owned);
		expect(states).toHaveLength(owned ? 4 : 5);
	});
});
