import { beforeAll, describe, expect, test } from 'vitest';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import AdvancedSettings from '@/pages/settings/advanced.vue';
import AnalyticsSection from '@components/Views/Settings/AnalyticsSection.vue';
import messages from '@/lang/en-US.json';
import { useSettingsStore } from '@store';
import { createPinia } from 'pinia';

const stub = (dataCy: string) => ({
	template: `<div data-cy="${dataCy}" />`,
});

describe('Advanced settings page', () => {
	beforeAll(() => baseSetup());

	test('Should render Analytics last, immediately after Debug', async () => {
		// Arrange
		const wrapper = await mountSuspended(AdvancedSettings, {
			global: {
				stubs: {
					QPage: { template: '<main class="settings-page"><slot /></main>' },
					DownloadManagerSection: stub('download-manager-section'),
					DownloadScheduleSection: stub('download-schedule-section'),
					NetworkSection: stub('network-section'),
					SetupSection: stub('setup-section'),
					DebugSection: stub('settings-debug-section'),
					AnalyticsSection: stub('settings-analytics-section'),
				},
			},
		});

		// Act
		const sections = Array.from(wrapper.find('.settings-page').element.children);

		// Assert
		expect(sections.at(-2)?.getAttribute('data-cy')).toBe('settings-debug-section');
		expect(sections.at(-1)?.getAttribute('data-cy')).toBe('settings-analytics-section');
		wrapper.unmount();
	});

	test.each([false, true])('Should show the effective reporting preference when forced off is %s', async (forcedOff) => {
		const pinia = createPinia();
		const settings = useSettingsStore(pinia);
		settings.generalSettings.telemetryDisabledByEnvironment = forcedOff;
		const i18n = createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } });
		const wrapper = await mountSuspended(AnalyticsSection, { global: { plugins: [pinia, i18n] } });
		const toggle = wrapper.get('[data-cy="share-usage-and-error-reports"]');

		expect(wrapper.get('.help-row-label').text()).toContain(messages.pages.settings.advanced.analytics.label);
		expect(toggle.attributes('aria-label')).toBe(messages.pages.settings.advanced.analytics.label);
		expect(toggle.attributes('aria-checked')).toBe(String(!forcedOff));
		expect(wrapper.text().includes('REAPARR_DISABLE_TELEMETRY')).toBe(forcedOff);
		await toggle.trigger('click');
		expect(settings.generalSettings.shareUsageAndErrorReports).toBe(forcedOff);
		wrapper.unmount();
	});
});
