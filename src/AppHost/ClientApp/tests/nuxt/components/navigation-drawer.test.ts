import { expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { nextTick } from 'vue';
import { createI18n } from 'vue-i18n';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { QItem } from 'quasar';
import { FolderPathHealth } from '@dto';
import { generateDefaultFolderPaths } from '@mock';
import { useFolderPathStore } from '@store';
import NavigationDrawer from '@components/Navigation/NavigationDrawer.vue';
import messages from '@/lang/en-US.json';

test('Should warn on the Paths link until the last affected folder is repaired', async () => {
	const pinia = createPinia();
	setActivePinia(pinia);
	const folders = useFolderPathStore();
	folders.folderPaths = generateDefaultFolderPaths({ config: { seed: 662 } });
	const wrapper = await mountSuspended(NavigationDrawer, {
		global: {
			plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			stubs: {
				QDrawer: { template: '<aside><slot /></aside>' },
				QScroll: true,
				ServerDrawer: true,
			},
		},
	});
	try {
		const paths = wrapper.findAllComponents(QItem).find((item) => item.props('to') === '/settings/paths')!;
		const selector = '[data-cy="settings-paths-warning"]';
		expect(paths.text()).toContain('Paths');
		expect(wrapper.find(selector).exists()).toBe(false);
		folders.folderPaths[0]!.health = FolderPathHealth.NotWritable;
		folders.folderPaths[1]!.health = FolderPathHealth.Missing;
		await nextTick();
		expect(wrapper.findAll(selector)).toHaveLength(1);
		expect(paths.get(selector).attributes('role')).toBe('img');
		expect(paths.get(selector).attributes('aria-label')).toBe('Folder paths need attention');
		folders.folderPaths[0]!.health = FolderPathHealth.Writable;
		await nextTick();
		expect(paths.find(selector).exists()).toBe(true);
		folders.folderPaths[1]!.health = FolderPathHealth.Writable;
		await nextTick();
		expect(wrapper.find(selector).exists()).toBe(false);
		expect(paths.props('to')).toBe('/settings/paths');
	} finally {
		wrapper.unmount();
	}
});
