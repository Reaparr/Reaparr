import { mountSuspended } from '@nuxt/test-utils/runtime';
import { describe, expect, test } from 'vitest';
import { createPinia } from 'pinia';
import { nextTick } from 'vue';
import QDateTime from '@/components/Common/QDateTime.vue';
import { useSettingsStore } from '@store';

describe('QDateTime', () => {
	test('uses the selected zone to format the time and calendar date of the same instant', async () => {
		const pinia = createPinia();
		const settings = useSettingsStore(pinia);
		Object.assign(settings.dateTimeSettings, { timeZone: 'Asia/Tokyo', timeFormat: 'HH:mm:ss', shortDateFormat: 'yyyy-MM-dd' });
		const view = await mountSuspended(QDateTime, {
			props: { text: '2026-10-18T22:13:00Z', shortDate: true },
			global: { plugins: [pinia] },
		});
		try {
			expect(view.text()).toBe('2026-10-19');
			await view.setProps({ shortDate: false, time: true });
			expect(view.text()).toBe('07:13:00');
			settings.dateTimeSettings.timeZone = 'UTC';
			await nextTick();
			expect(view.text()).toBe('22:13:00');
		} finally {
			view.unmount();
		}
	});
});
