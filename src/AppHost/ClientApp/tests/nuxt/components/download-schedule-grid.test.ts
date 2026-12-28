import { useNuxtApp } from '#app';
import { fireEvent, getByRole } from '@testing-library/dom';
import { defineComponent, h, nextTick, reactive, render, type AppContext } from 'vue';
import { afterEach, describe, expect, test } from 'vitest';
import DownloadScheduleGrid from '@components/Views/Settings/DownloadScheduleGrid.vue';
import { DOWNLOAD_SCHEDULE_PAUSE, getDownloadScheduleSlots, type DownloadScheduleDays, type DownloadScheduleRange } from '@composables/download-schedule';

interface GridHarness {
	container: HTMLElement;
	props: { limits: (number | null)[]; changePoints: DownloadScheduleDays; selection: number[]; previewLimit?: number | null; timeFormat: string; timeZone: string };
	unmount: () => void;
}

async function mountGrid(): Promise<GridHarness> {
	const container = document.createElement('div');
	document.body.append(container);
	const props = reactive({
		limits: Array<number | null>(336).fill(null),
		changePoints: {} as DownloadScheduleDays,
		selection: [18],
		previewLimit: null,
		days: ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'],
		label: 'Download schedule',
		unlimitedLabel: 'Unlimited',
		pauseLabel: 'Pause',
		locale: 'en-US',
		timeFormat: 'HH:mm',
		timeZone: 'UTC',
	});
	const Root = defineComponent({
		setup: () => () => h(DownloadScheduleGrid, {
			...props,
			onSelect: (range: DownloadScheduleRange) => { props.selection = getDownloadScheduleSlots(range); },
		}),
	});
	const vnode = h(Root);
	vnode.appContext = useNuxtApp().vueApp._context as AppContext;
	render(vnode, container);
	await nextTick();
	return {
		container,
		props,
		unmount: () => {
			render(null, container);
			container.remove();
		},
	};
}

describe('DownloadScheduleGrid selection gestures', () => {
	let harness: GridHarness | undefined;
	afterEach(() => harness?.unmount());

	test('Should label saved equal-rate zones and live rate transitions separately', async () => {
		// Arrange
		harness = await mountGrid();
		harness.props.selection = [];
		harness.props.limits.fill(5000);
		harness.props.changePoints = { Monday: { '00:00': 5000, '09:00': 5000 } };
		harness.props.limits.fill(10000, 24, 48);

		// Act
		await nextTick();

		// Assert
		const monday = harness.container.querySelector('.schedule-day-slots')!;
		const labels = () => Array.from(monday.querySelectorAll<HTMLElement>('.schedule-band-label'), (band) => [band.style.insetInlineStart, band.textContent?.trim()]);
		const saved = [['0%', '5,000 kB/s'], ['37.5%', '5,000 kB/s'], ['50%', '10,000 kB/s']];
		expect(labels()).toEqual(saved);

		// A selection without a preview must leave the saved labels in place.
		harness.props.previewLimit = undefined;
		harness.props.selection = [20];
		await nextTick();
		expect(labels()).toEqual(saved);
		expect(monday.querySelector('[data-cy="schedule-cell-0-20"]')?.getAttribute('aria-selected')).toBe('true');
	});

	test('Should paint one continuous preview across saved pauses, limits and unlimited slots', async () => {
		// Arrange
		harness = await mountGrid();
		harness.props.limits.fill(DOWNLOAD_SCHEDULE_PAUSE, 18, 20);
		harness.props.limits.fill(5000, 20, 22);
		harness.props.changePoints = { Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '10:00': 5000, '11:00': null } };
		const monday = harness.container.querySelector('.schedule-day-slots')!;
		const bands = () => Array.from(monday.querySelectorAll('.schedule-band-label'), (band) => band.textContent?.trim());

		// Act
		harness.props.selection = [17, 18, 19, 20, 21, 22];
		harness.props.previewLimit = 3000;
		await nextTick();

		// Assert: neither the old colors nor the change-point labels interrupt the selection.
		expect(bands()).toEqual(['Unlimited', '3,000 kB/s', 'Unlimited']);
		expect(monday.querySelector('.mdi-infinity')?.parentElement?.textContent?.trim()).toBe('Unlimited');
		expect(monday.querySelector('.mdi-speedometer')?.parentElement?.textContent?.trim()).toBe('3,000 kB/s');
		expect(monday.querySelectorAll('.selected.limited')).toHaveLength(6);
		expect(monday.querySelector('.paused')).toBeNull();
		// Without a valid speed the outline selects times, but the saved bands stay visible.
		harness.props.previewLimit = undefined;
		await nextTick();
		expect(bands()).toEqual(['Unlimited', 'Pause', '5,000 kB/s', 'Unlimited']);
		expect(monday.querySelectorAll('.selected.paused')).toHaveLength(2);
		expect(monday.querySelectorAll('.selected.limited')).toHaveLength(2);
		harness.props.selection = [];
		await nextTick();
		expect(bands()).toEqual(['Unlimited', 'Pause', '5,000 kB/s', 'Unlimited']);
	});

	test('Should show kB/s on confirmed rate bands before and after changing the selection', async () => {
		// Arrange
		harness = await mountGrid();
		harness.props.limits.fill(5000);
		harness.props.selection = [];
		await nextTick();

		// Assert
		expect([...harness.container.querySelectorAll('.schedule-band-label')].map((label) => label.textContent?.trim())).toEqual(Array(7).fill('5,000 kB/s'));

		// Act
		harness.props.selection = [18];
		harness.props.previewLimit = 3000;
		await nextTick();

		// Assert
		expect([...harness.container.querySelectorAll('.schedule-band-label')].map((label) => label.textContent?.trim())).toEqual([
			'5,000 kB/s', '3,000 kB/s', '5,000 kB/s', ...Array(6).fill('5,000 kB/s'),
		]);
	});

	test('Should preview the chosen rate only inside the selection without changing saved limits', async () => {
		// Arrange
		harness = await mountGrid();
		harness.props.limits.fill(100);
		harness.props.selection = [18, 19, 66, 67];

		// Act
		harness.props.previewLimit = 4300;
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'gridcell', { name: 'Monday 09:00–09:30: 4,300 kB/s' }).getAttribute('aria-selected')).toBe('true');
		expect(getByRole(harness.container, 'gridcell', { name: 'Tuesday 09:30–10:00: 4,300 kB/s' }).getAttribute('aria-selected')).toBe('true');
		expect(getByRole(harness.container, 'gridcell', { name: 'Monday 10:00–10:30: 100 kB/s' }).getAttribute('aria-selected')).toBe('false');
		expect(harness.props.limits[18]).toBe(100);

		// Act
		harness.props.previewLimit = null;
		harness.props.selection = [18];
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'gridcell', { name: 'Monday 09:00–09:30: Unlimited' }).getAttribute('aria-selected')).toBe('true');
		expect(getByRole(harness.container, 'gridcell', { name: 'Monday 09:30–10:00: 100 kB/s' }).getAttribute('aria-selected')).toBe('false');
	});

	test('Should preserve selection during touch scrolling and select only after a completed tap', async () => {
		// Arrange
		harness = await mountGrid();
		const original = getByRole(harness.container, 'gridcell', { name: 'Monday 09:00–09:30: Unlimited' });
		const target = getByRole(harness.container, 'gridcell', { name: 'Monday 09:30–10:00: Unlimited' });
		const pointer = { bubbles: true, pointerType: 'touch', isPrimary: true, pointerId: 1, button: 0 };

		// Act
		fireEvent(target, new PointerEvent('pointerdown', pointer));
		fireEvent(target, new PointerEvent('pointercancel', pointer));
		await nextTick();

		// Assert
		expect(original.getAttribute('aria-selected')).toBe('true');
		expect(target.getAttribute('aria-selected')).toBe('false');

		// Act
		fireEvent(target, new PointerEvent('pointerdown', pointer));
		fireEvent(target, new PointerEvent('pointerup', pointer));
		fireEvent.click(target, { detail: 1 });
		await nextTick();

		// Assert
		expect(original.getAttribute('aria-selected')).toBe('false');
		expect(target.getAttribute('aria-selected')).toBe('true');
	});

	test('Should support assistive clicks and extend the selected interval with Shift and arrows', async () => {
		// Arrange
		harness = await mountGrid();
		const monday = getByRole(harness.container, 'gridcell', { name: 'Monday 09:30–10:00: Unlimited' });
		const tuesday = getByRole(harness.container, 'gridcell', { name: 'Tuesday 09:30–10:00: Unlimited' });

		// Act
		fireEvent.click(monday, { detail: 0 });
		await nextTick();
		fireEvent.keyDown(monday, { key: 'ArrowDown', shiftKey: true });
		await nextTick();

		// Assert
		expect(monday.getAttribute('aria-selected')).toBe('true');
		expect(tuesday.getAttribute('aria-selected')).toBe('true');
		expect(document.activeElement).toBe(tuesday);
	});
	test('Should react to the clock format while preserving local midnight and its exclusive day boundary', async () => {
		// Arrange
		harness = await mountGrid();
		const lastCell = harness.container.querySelector('[data-cy=schedule-cell-0-47]')!;
		fireEvent.click(lastCell);
		await nextTick();

		// Act
		harness.props.timeFormat = 'HH:mm:ss';
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'columnheader', { name: '00:00' })).toBeTruthy();
		expect(lastCell.getAttribute('aria-label')).toBe('Monday 23:30–00:00 (+1): Unlimited');

		// Act
		harness.props.timeFormat = 'pp';
		harness.props.timeZone = 'Pacific/Honolulu';
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'columnheader', { name: '12:00 AM' })).toBeTruthy();
		expect(lastCell.getAttribute('aria-label')).toBe('Monday 11:30 PM–12:00 AM (+1): Unlimited');
		expect(harness.props.selection).toEqual([47]);
		expect(lastCell.getAttribute('aria-selected')).toBe('true');
	});

	test('Should label and style Pause bands, cells, and live previews without changing saved limits', async () => {
		// Arrange
		harness = await mountGrid();
		harness.props.selection = [];
		harness.props.limits.fill(5000);
		harness.props.limits.fill(DOWNLOAD_SCHEDULE_PAUSE, 18, 20);
		harness.props.changePoints = { Monday: { '00:00': 5000, '09:00': DOWNLOAD_SCHEDULE_PAUSE, '10:00': 5000 } };
		await nextTick();

		// Assert
		const pausedBand = harness.container.querySelector('.schedule-band-paused');
		expect(pausedBand?.textContent?.trim()).toBe('Pause');
		expect(pausedBand?.querySelector('.mdi-pause.text-negative')).toBeTruthy();
		const pausedCell = getByRole(harness.container, 'gridcell', { name: 'Monday 09:00–09:30: Pause' });
		expect(pausedCell.classList.contains('paused')).toBe(true);

		// Act
		harness.props.selection = [20];
		harness.props.previewLimit = DOWNLOAD_SCHEDULE_PAUSE;
		await nextTick();

		// Assert
		const previewCell = getByRole(harness.container, 'gridcell', { name: 'Monday 10:00–10:30: Pause' });
		expect(previewCell.getAttribute('aria-selected')).toBe('true');
		expect(previewCell.classList.contains('paused')).toBe(true);
		expect(harness.props.limits[20]).toBe(5000);

		// Act
		harness.props.selection = [];
		harness.props.previewLimit = undefined;
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'gridcell', { name: 'Monday 10:00–10:30: 5,000 kB/s' })).toBeTruthy();
	});
});
