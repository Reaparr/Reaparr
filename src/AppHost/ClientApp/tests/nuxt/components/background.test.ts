import { reactive, nextTick } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import type { Pinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import type { VueWrapper } from '@vue/test-utils';
import { nextTick } from 'vue';
import { mockNuxtImport } from '@nuxt/test-utils/runtime';
import { baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import Background from '@components/General/Background.vue';
const quasar = reactive({ screen: { lt: { md: false } }, dark: { isActive: false } });
mockNuxtImport('useQuasar', () => () => quasar);

describe('Background animated effect', () => {
	let { mock } = baseVars();
  let pinia: Pinia;
  let wrapper: VueWrapper | undefined;
  const { setupBackgroundEffect, destroyBackgroundEffect } = vi.hoisted(() => ({
    setupBackgroundEffect: vi.fn(),
    destroyBackgroundEffect: vi.fn(),
  }));

  vi.mock('@/public/background-effect.js', () => ({ setupBackgroundEffect, destroyBackgroundEffect }));

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
		setupBackgroundEffect.mockClear();
		destroyBackgroundEffect.mockClear();
	});
  afterEach(() => {
    wrapper?.unmount();
    wrapper = undefined;
    mock.restore();
  });

  async function render() {
    wrapper = await mountSuspended(Background, {
      global: {
        plugins: [pinia],
      },
    });
  }

	test('keeps the animated background disabled on mobile even when the desktop default is enabled', async () => {
		// Arrange
    quasar.screen.lt.md = true;
		useSettingsStore().generalSettings.disableAnimatedBackground = false;

		// Act
		await render();

		// Assert
		expect(setupBackgroundEffect).not.toHaveBeenCalled();
		expect(destroyBackgroundEffect).toHaveBeenCalled();
	});

	test('enables the animated background on desktop when it is not disabled in settings', async () => {
		// Arrange
		useSettingsStore().generalSettings.disableAnimatedBackground = false;
    quasar.screen.lt.md = false;

		// Act
		await render();

		// Assert
		expect(setupBackgroundEffect).toHaveBeenCalled();
		expect(destroyBackgroundEffect).not.toHaveBeenCalled();
	});
	test('keeps animation disabled after resizing to desktop when mobile default was applied', async () => {
		// Arrange
		const settings = useSettingsStore();
    quasar.screen.lt.md = true;
		settings.generalSettings.disableAnimatedBackground = false;
		await render();
		setupBackgroundEffect.mockClear();

		// Act
    quasar.screen.lt.md = false;
    await nextTick();

		// Assert
		expect(settings.generalSettings.disableAnimatedBackground).toBe(false);
		expect(setupBackgroundEffect).toHaveBeenCalled();
	});

	test('preserves the explicit disabled preference on desktop', async () => {
		// Arrange
    quasar.screen.lt.md = false;
		useSettingsStore().generalSettings.disableAnimatedBackground = true;

		// Act
		await render();

		// Assert
		expect(setupBackgroundEffect).not.toHaveBeenCalled();
		expect(destroyBackgroundEffect).toHaveBeenCalled();
	});
});
