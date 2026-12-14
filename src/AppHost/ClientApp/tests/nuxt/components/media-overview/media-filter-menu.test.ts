import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent } from 'vue';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import { generateSupportedSorts } from '@mock';
import { PlexMediaType } from '@dto';
import { MediaMetaDataTypes } from '@enums';
import { useMediaOverviewStore, useSettingsStore } from '@store';
import MediaFilterMenu from '@/components/MediaOverview/MediaFilterMenu.vue';
import messages from '@/lang/en-US.json';

const menuStub = defineComponent({
	name: 'QMenu',
	emits: ['beforeShow', 'show', 'beforeHide', 'hide'],
	template: '<div><slot /></div>',
});

describe('Media filter menu', () => {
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

	test('Should return to the main menu when reopened without a completed hide transition', async () => {
		// Arrange
		useSettingsStore().displaySettings.allOverviewViewMode = PlexMediaType.Movie;
		useMediaOverviewStore().libraryId = 0;
		useMediaOverviewStore().metadataList.supportedSorts = generateSupportedSorts(PlexMediaType.Movie);
		const wrapper = await mountSuspended(MediaFilterMenu, {
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: { QMenu: menuStub },
			},
		});
		mounted.push(wrapper);
		const category = `[data-cy="media-filter-menu-category-${MediaMetaDataTypes.AudioLanguage}"]`;
		await wrapper.get(category).trigger('click');
		expect(wrapper.find(category).exists()).toBe(false);

		// Act: Quasar cancels the pending hide and emits beforeShow when the menu reopens immediately.
		wrapper.findComponent(menuStub).vm.$emit('beforeShow');
		await wrapper.vm.$nextTick();

		// Assert
		expect(wrapper.find(category).exists()).toBe(true);
	});
});
