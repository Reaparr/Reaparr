import GeneralSection from '@components/Views/Settings/GeneralSection.vue';
import { mount } from '@vue/test-utils';
import { createPinia, setActivePinia } from 'pinia';
import { createI18n } from 'vue-i18n';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useSettingsStore } from '@store';
import messages from '@/lang/en-US.json';

const telemetry = vi.hoisted(() => ({ generalSettingsChanged: vi.fn(), debugSettingsChanged: vi.fn() }));
vi.mock('@/composables/telemetry/useTelemetry', () => ({ useTelemetry: () => telemetry }));

const stubs = {
	QSection: { template: '<section><slot /></section>', props: ['header'] },
	HelpRow: { template: '<div><label>{{ label }}</label><slot /></div>', props: ['label', 'title', 'text'] },
	QToggle: { template: '<input type="checkbox" @change="$emit(\'update:model-value\', $event.target.checked)">', emits: ['update:model-value'] },
	QSelect: {
		template: '<select :data-cy="dataCy" :aria-label="ariaLabel" :value="modelValue" @change="$emit(\'update:model-value\', $event.target.value)"><option v-for="option in options" :key="option.value" :value="option.value">{{ option.label }}</option></select>',
		props: ['options', 'dataCy', 'modelValue', 'ariaLabel'], emits: ['update:model-value'],
	},
};

function mountGeneralSection() {
	const pinia = createPinia();
	setActivePinia(pinia);
	const settings = useSettingsStore();
	const i18n = createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } });
	const wrapper = mount(GeneralSection, { global: { stubs, plugins: [pinia, i18n] } });
	return { wrapper, settings };
}

describe('GeneralSection name modes', () => {
	beforeEach(() => {
		vi.clearAllMocks();
	});

	it('shows independent selectors for accounts, servers and libraries', () => {
		const { wrapper } = mountGeneralSection();
		expect(wrapper.findAll('select').map((select) => select.attributes('data-cy'))).toEqual([
			'account-name-mode', 'server-name-mode', 'library-name-mode',
		]);
		expect(wrapper.findAll('select').map((select) => select.findAll('option').map((option) => option.text()))).toEqual([
			['Real names', 'Masked', 'Aliases'], ['Real names', 'Masked', 'Aliases'], ['Real names', 'Masked', 'Aliases'],
		]);
		expect(wrapper.findAll('select').map((select) => select.element.value)).toEqual(['real', 'real', 'real']);
		wrapper.unmount();
	});

	it.each([
		['account', 'account-name-mode', 'real'], ['account', 'account-name-mode', 'masked'], ['account', 'account-name-mode', 'alias'],
		['server', 'server-name-mode', 'real'], ['server', 'server-name-mode', 'masked'], ['server', 'server-name-mode', 'alias'],
		['library', 'library-name-mode', 'real'], ['library', 'library-name-mode', 'masked'], ['library', 'library-name-mode', 'alias'],
	] as const)('persists the %s %s selection and reports the change', async (category, selector, mode) => {
		const { wrapper, settings } = mountGeneralSection();
		if (mode === 'real') settings.setNameMode(category, 'alias');
		await wrapper.get(`[data-cy="${selector}"]`).setValue(mode);
		expect(settings.getNameMode(category)).toBe(mode);
		expect(wrapper.findAll('select').map((select) => select.element.value)).toEqual(
			['account', 'server', 'library'].map((key) => key === category ? mode : 'real'),
		);
		expect(telemetry.debugSettingsChanged).toHaveBeenCalledExactlyOnceWith();
		wrapper.unmount();
	});
});
