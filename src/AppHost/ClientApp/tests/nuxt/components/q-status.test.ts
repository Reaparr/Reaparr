import { afterEach, beforeAll, describe, expect, test } from 'vitest';
import { createI18n } from 'vue-i18n';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { baseSetup } from '@services-test-base';
import QStatus from '@/components/Common/QStatus.vue';
import messages from '@/lang/en-US.json';

describe('QStatus connection states', () => {
	beforeAll(() => baseSetup());
	const mounted: Array<{ unmount: () => void }> = [];
	afterEach(() => {
		mounted.forEach((wrapper) => wrapper.unmount());
		mounted.length = 0;
	});

	test.each([
		{ label: 'unchecked', props: { value: null }, status: 'unchecked' },
		{ label: 'checking', props: { value: null, checking: true }, status: 'checking' },
		{ label: 'offline', props: { value: false }, status: 'offline' },
		{ label: 'online', props: { value: true }, status: 'online' },
		{ label: 'disabled', props: { value: false, disabled: true }, status: 'disabled' },
	])('Should render $label instead of another connection state', async ({ props, status }) => {
		// Arrange
		const wrapper = await mountSuspended(QStatus, {
			props,
			global: { plugins: [createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});
		mounted.push(wrapper);

		// Act
		const indicator = wrapper.find(`[data-cy="status-indicator-${status}"]`);

		// Assert
		expect(indicator.exists()).toBe(true);
		expect(wrapper.findComponent({ name: 'QSpinnerRadio' }).exists()).toBe(status === 'checking');
	});
});
