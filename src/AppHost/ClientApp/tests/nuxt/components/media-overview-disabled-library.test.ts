import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { flushPromises } from '@vue/test-utils';
import { baseSetup } from '@services-test-base';
import { generatePlexLibrary, Seed } from '@mock';
import { PlexMediaType } from '@dto';
import { useLibraryStore, useSettingsStore } from '@store';
import MediaOverview from '@/components/MediaOverview/MediaOverview.vue';
import messages from '@/lang/en-US.json';

describe('Disabled library warning', () => {
	let pinia = createPinia();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		pinia = createPinia();
		setActivePinia(pinia);
	});

	test('Should hide the disabled library title when masking changes on the current page', async () => {
		// Arrange
		const library = generatePlexLibrary({
			seed: new Seed(195), plexServerId: 1, type: PlexMediaType.Movie,
			partialData: { id: 22, title: 'Private collection', isEnabled: false },
		});
		useLibraryStore().updateLibrary(library);
		const settings = useSettingsStore();
		const wrapper = await mountSuspended(MediaOverview, {
			props: { libraryId: library.id },
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: { MediaOverviewBar: true, MediaSelectionDialog: true, MediaComparisonDetailsDialog: true, MediaOptionsDialog: true, DownloadConfirmation: true, RefreshModeDialog: true },
			},
		});
		const warning = wrapper.get('[data-cy="media-overview-disabled-library"]');
		expect(warning.text()).toContain(library.title);

		// Act
		settings.debugSettings.maskLibraryNames = true;
		await flushPromises();

		// Assert
		expect(warning.text()).toContain('"**MASKED**" is disabled');
		expect(warning.text()).not.toContain(library.title);
		wrapper.unmount();
	});
});
