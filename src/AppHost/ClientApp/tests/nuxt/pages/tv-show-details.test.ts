import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended, mockNuxtImport } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { of } from 'rxjs';
import { createI18n } from 'vue-i18n';
import messages from '@/lang/en-US.json';
import { baseSetup } from '@services-test-base';
import { generatePlexMedia } from '@mock';
import { PlexMediaType } from '@dto';
import { useDialogStore, useDownloadStore, useMediaStore, useSettingsStore } from '@store';
import { resetMediaOverviewCommandsBus, sendMediaOverviewDownloadCommand } from '@/composables/event-bus';
import TvShowDetails from '@/pages/tvshows/[libraryId]/details/[tvShowId].vue';

mockNuxtImport('useRoute', () => () => ({ params: { libraryId: '4', tvShowId: '12' } }));

describe('TV detail download confirmation', () => {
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
		resetMediaOverviewCommandsBus();
	});

	test.each([
		{ season: false, episode: true, reverse: false, confirm: true },
		{ season: true, episode: false, reverse: true, confirm: true },
		{ season: true, episode: true, reverse: false, confirm: true },
		{ season: false, episode: false, reverse: false, confirm: false },
	])('Should honor explicit season=$season and episode=$episode preferences in order reverse=$reverse', async ({ season, episode, reverse, confirm }) => {
		// Arrange
		const settings = useSettingsStore().confirmationSettings;
		settings.askDownloadSeasonConfirmation = season;
		settings.askDownloadEpisodeConfirmation = episode;
		settings.askDownloadTvShowConfirmation = false;
		const show = generatePlexMedia({ config: { seed: 196 }, partialData: { type: PlexMediaType.TvShow, id: 12, plexServerId: 2, plexLibraryId: 4 } });
		vi.spyOn(useMediaStore(), 'getMediaDataDetailById').mockReturnValue(of(show));
		const open = vi.spyOn(useDialogStore(), 'openMediaConfirmationDownloadDialog');
		const download = vi.spyOn(useDownloadStore(), 'downloadMedia').mockImplementation(() => undefined);
		wrapper = await mountSuspended(TvShowDetails, { global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			stubs: { QPage: { template: '<main><slot /></main>' }, MediaDetailsLayout: true, DownloadConfirmation: true },
		} });
		const commands = [PlexMediaType.Season, PlexMediaType.Episode].map((type, index) => ({
			type, mediaIds: [20 + index], plexServerId: 2, plexLibraryId: 4, qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false,
		}));
		if (reverse) commands.reverse();

		// Act
		sendMediaOverviewDownloadCommand([]);
		sendMediaOverviewDownloadCommand(commands);

		// Assert
		if (confirm) {
			expect(open).toHaveBeenCalledExactlyOnceWith(commands, 'details');
			expect(download).not.toHaveBeenCalled();
		} else {
			expect(open).not.toHaveBeenCalled();
			expect(download).toHaveBeenCalledExactlyOnceWith({ downloadMedias: commands, customDestinationFolderPath: '', destinationFolderPathId: null }, 'details');
		}
		open.mockClear();
		download.mockClear();
		const wholeShow = [{ ...commands[0]!, type: PlexMediaType.TvShow, mediaIds: [show.id] }];
		sendMediaOverviewDownloadCommand(wholeShow);
		expect(open).not.toHaveBeenCalled();
		expect(download).toHaveBeenCalledExactlyOnceWith({ downloadMedias: wholeShow, customDestinationFolderPath: '', destinationFolderPathId: null }, 'details');
	});
});
