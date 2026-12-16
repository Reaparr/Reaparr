import { afterEach, beforeAll, describe, expect, test, vi } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { nextTick } from 'vue';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import messages from '@/lang/en-US.json';
import QCountdown from '@/components/Common/QCountdown.vue';

describe('QCountdown', () => {
	const mounted: Array<{ unmount: () => void }> = [];

	beforeAll(() => baseSetup());
	afterEach(() => {
		mounted.forEach((wrapper) => wrapper.unmount());
		mounted.length = 0;
		vi.useRealTimers();
	});

	function render(props: { value: string }) {
		return mountSuspended(QCountdown, {
			props,
			global: {
				plugins: [createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			},
		});
	}

	test('ticks down every second and restarts on backend updates', async () => {
		vi.useFakeTimers();
		const wrapper = await render({ value: '00:01:05' });
		mounted.push(wrapper);

		expect(wrapper.text()).toBe('1 minutes and 5 seconds remaining');

		await vi.advanceTimersByTimeAsync(1000);
		await nextTick();
		expect(wrapper.text()).toBe('1 minutes and 4 seconds remaining');

		await vi.advanceTimersByTimeAsync(2000);
		await nextTick();
		expect(wrapper.text()).toBe('1 minutes and 2 seconds remaining');

		await wrapper.setProps({ value: '00:01:04' });
		expect(wrapper.text()).toBe('1 minutes and 4 seconds remaining');

		await vi.advanceTimersByTimeAsync(1000);
		await nextTick();
		expect(wrapper.text()).toBe('1 minutes and 3 seconds remaining');

		await wrapper.setProps({ value: '00:00:02' });
		expect(wrapper.text()).toBe('2 seconds remaining');
	});

	test('stops at zero after the last backend update', async () => {
		vi.useFakeTimers();
		const wrapper = await render({ value: '00:00:02' });
		mounted.push(wrapper);

		expect(wrapper.text()).toBe('2 seconds remaining');

		await vi.advanceTimersByTimeAsync(2000);
		await nextTick();
		expect(wrapper.text()).toBe('');

		await vi.advanceTimersByTimeAsync(5000);
		await nextTick();
		expect(wrapper.text()).toBe('');
	});
});
