import { beforeAll, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import { NotificationLevel } from '@dto';
import { useNotificationsStore } from '@store';
import NotificationButton from '@/components/AppBar/NotificationButton.vue';
import messages from '@/lang/de-DE.json';

beforeAll(() => baseSetup());

test('keeps hidden messages out of the localized bell name', async () => {
	const pinia = createPinia();
	setActivePinia(pinia);
	const store = useNotificationsStore();
	const i18n = createI18n<[typeof messages], 'de-DE'>({ legacy: false, locale: 'de-DE', messages: { 'de-DE': messages } });
	const wrapper = await mountSuspended(NotificationButton, { global: { plugins: [pinia, i18n] } });
	try {
		const notification = { id: 1, level: NotificationLevel.Information, message: 'First', createdAt: '2026-11-01T00:00:00Z', hidden: true };
		store.setNotification(notification);
		await wrapper.vm.$nextTick();
		expect(wrapper.get('button').attributes('aria-label')).toBe('Benachrichtigungen');
		store.setNotification({ ...notification, id: 2, hidden: false });
		await wrapper.vm.$nextTick();
		expect(wrapper.get('button').attributes('aria-label')).toBe('Benachrichtigungen: 1');
	} finally {
		wrapper.unmount();
	}
});
