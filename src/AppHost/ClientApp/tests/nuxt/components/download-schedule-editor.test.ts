import { useNuxtApp } from '#app';
import { fireEvent, getByRole } from '@testing-library/dom';
import { defineComponent, h, nextTick, reactive, render, type AppContext } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { baseSetup } from '@services-test-base';
import { useSettingsStore } from '@store';
import DownloadScheduleEditor from '@components/Views/Settings/DownloadScheduleEditor.vue';
import { DOWNLOAD_SCHEDULE_PAUSE, type DownloadScheduleDays } from '@composables/download-schedule';
import { formatDownloadScheduleTimeZone } from '@composables/useDownloadScheduleTimes';
import { showErrorNotification } from '@composables/notification';

vi.mock('@composables/notification', () => ({ showErrorNotification: vi.fn() }));

interface EditorHarness {
	container: HTMLElement;
	props: { days: DownloadScheduleDays; timeZone: string; saving: boolean; disabled: boolean };
	applied: DownloadScheduleDays[];
	unmount: () => void;
}

async function mountEditor(): Promise<EditorHarness> {
	const container = document.createElement('div');
	document.body.append(container);
	const props = reactive({
		days: { Monday: { '09:00': 5000, '10:00': null } } as DownloadScheduleDays,
		timeZone: 'Europe/Paris',
		saving: false,
		disabled: false,
	});
	const applied: DownloadScheduleDays[] = [];
	const Root = defineComponent({
		setup: () => () => h(DownloadScheduleEditor, {
			...props,
			onApply: (days: DownloadScheduleDays) => applied.push(days),
		}),
	});
	const vnode = h(Root);
	vnode.appContext = useNuxtApp().vueApp._context as AppContext;
	render(vnode, container);
	await nextTick();
	return {
		container,
		props,
		applied,
		unmount: () => {
			render(null, container);
			container.remove();
		},
	};
}

describe('DownloadScheduleEditor', () => {
	let harness: EditorHarness | undefined;

	beforeAll(() => baseSetup());
	beforeEach(() => {
		vi.mocked(showErrorNotification).mockClear();
		const store = useNuxtApp().vueApp.runWithContext(() => useSettingsStore());
		store.$reset();
		store.dateTimeSettings.timeFormat = 'HH:mm';
	});
	afterEach(() => harness?.unmount());

	test('Should restore the original limit under a shrinking selection and preserve the previous box on Escape', async () => {
		// Arrange
		harness = await mountEditor();
		const { container, applied } = harness;
		const first = container.querySelector('[data-cy=schedule-cell-0-18]')!;
		const second = container.querySelector('[data-cy=schedule-cell-0-19]')!;
		fireEvent.click(getByRole(container, 'radio', { name: 'Paused' }));
		await nextTick();

		// Act
		fireEvent.keyDown(first, { key: 'Enter' });
		fireEvent.keyDown(first, { key: 'ArrowRight', shiftKey: true });
		await nextTick();
		expect(applied.at(-1)).toEqual({ Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '10:00': null } });
		fireEvent.keyDown(second, { key: 'ArrowLeft', shiftKey: true });
		fireEvent.keyDown(first, { key: 'Escape' });
		fireEvent.click(getByRole(container, 'radio', { name: 'Unlimited' }));
		await nextTick();

		// Assert
		expect(applied).toHaveLength(3);
		expect(applied.at(-1)).toEqual({ Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '09:30': 5000, '10:00': null } });
		expect(first.getAttribute('aria-selected')).toBe('false');
		expect(second.getAttribute('aria-label')).toContain('5,000 kB/s');
		fireEvent.keyDown(second, { key: ' ' });
		expect(applied.at(-1)).toEqual({ Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '09:30': null } });
	});

	test('Should prompt for a missing speed without painting or applying either preset', async () => {
		// Arrange
		harness = await mountEditor();
		const { container, applied, props } = harness;
		const preset = container.querySelector<HTMLButtonElement>('[data-cy=schedule-weekday-work-hours]')!;
		const cell = container.querySelector('[data-cy=schedule-cell-0-18]')!;
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
		await nextTick();
		fireEvent.click(cell);
		expect(showErrorNotification).toHaveBeenCalledWith('Enter a speed limit first.', expect.any(Number));
		fireEvent.click(preset);
		fireEvent.click(container.querySelector('[data-cy=schedule-night-only]')!);
		fireEvent.keyDown(cell, { key: 'Enter' });
		const touch = { bubbles: true, pointerType: 'touch', isPrimary: true, pointerId: 1, button: 0 };
		fireEvent(cell, new PointerEvent('pointerdown', touch));
		fireEvent(cell, new PointerEvent('pointerup', touch));
		fireEvent.click(cell, { detail: 1 });
		await nextTick();
		fireEvent.keyDown(getByRole(container, 'spinbutton'), { key: 'Enter', code: 'Enter' });
		expect(showErrorNotification).toHaveBeenCalledTimes(6);
		expect(container.querySelector('[data-cy=schedule-limit-input]')?.classList.contains('highlight-border-box-active')).toBe(true);
		expect(cell.getAttribute('aria-selected')).toBe('false');
		fireEvent.click(getByRole(container, 'radio', { name: 'Paused' }));
		props.disabled = true;
		await nextTick();
		fireEvent.click(cell);
		expect(applied).toEqual([]);

		// Act
		props.disabled = false;
		await nextTick();
		fireEvent.click(preset);
		await nextTick();
		expect(container.querySelectorAll('[role=gridcell][aria-label$="Pause"]')).toHaveLength(90);
		fireEvent.click(getByRole(container, 'radio', { name: 'Unlimited' }));
		await nextTick();

		// Assert: changing mode edits only the highlighted weekday window.
		expect(applied).toHaveLength(2);
		expect(applied.at(-1)).toEqual({});
		expect(container.querySelectorAll('[role=gridcell][aria-selected=true]')).toHaveLength(90);
	});

	test.each([
		{ preset: 'schedule-weekday-work-hours', days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday'], from: '09:00', until: '18:00' },
		{ preset: 'schedule-night-only', days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'], from: '01:00', until: '06:00' },
	])('Should apply the selected mode only inside $preset and return to Paused without repainting', async ({ preset, days, from, until }) => {
		// Arrange
		harness = await mountEditor();
		const { container, applied, props } = harness;
		props.days = { Monday: { '00:00': 5000, '00:30': null } };
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
		await nextTick();
		const button = container.querySelector(`[data-cy=${preset}]`)!;
		const expected = (limit: number) => Object.fromEntries(days.map((day) => [day, { ...props.days[day], [from]: limit, [until]: null }]));
		const input = getByRole(container, 'spinbutton');
		input.focus();
		fireEvent.input(input, { target: { value: '800' } });
		input.blur();
		await nextTick();

		// Act: the first click uses the speed, the next uses the newly selected Paused tool.
		fireEvent.click(button);
		await nextTick();
		const paused = getByRole(container, 'radio', { name: 'Paused' });
		expect(paused.getAttribute('aria-checked')).toBe('true');
		expect(applied).toEqual([expected(800)]);
		fireEvent.click(button);
		await nextTick();
		fireEvent.keyDown(button, { key: 'Escape' });
		fireEvent.click(getByRole(container, 'radio', { name: 'Unlimited' }));
		await nextTick();
		fireEvent.click(button);
		await nextTick();

		// Assert
		expect(paused.getAttribute('aria-checked')).toBe('true');
		expect(applied).toEqual([expected(800), expected(DOWNLOAD_SCHEDULE_PAUSE), props.days]);
	});

	test.each([
		['America/New_York', '2026-01-15', '-05:00'],
		['America/New_York', '2026-07-15', '-04:00'],
		['Asia/Kolkata', '2026-07-15', '+05:30'],
		['UTC', '2026-07-15', '+00:00'],
	])('Should show the offset for %s on %s', (zone, date, offset) => {
		expect(formatDownloadScheduleTimeZone(zone, new Date(date))).toBe(`${zone} (UTC${offset})`);
	});
});
