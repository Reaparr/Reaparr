import { useNuxtApp } from '#app';
import { fireEvent, getByRole, queryByRole, waitFor } from '@testing-library/dom';
import { h, nextTick, render } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { baseSetup, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateResultDTO, generateSettingsModel, generateFailedResultDTO } from '@mock';
import { SettingsPaths } from '@api-urls';
import { useSettingsStore } from '@store';
import type { SettingsModelDTO } from '@dto';
import DownloadScheduleSection from '@components/Views/Settings/DownloadScheduleSection.vue';
import { DOWNLOAD_SCHEDULE_PAUSE, decodeDownloadScheduleDays } from '@composables/download-schedule';
import { showErrorNotification } from '@composables/notification';

vi.mock('@composables/notification', () => ({ showErrorNotification: vi.fn() }));

describe('DownloadScheduleSection autosave and reset', () => {
	let container: HTMLElement;
	let store: ReturnType<typeof useSettingsStore>;
	let mock: ReturnType<typeof getAxiosMock>;
	let settings: SettingsModelDTO;

	beforeAll(() => baseSetup());
	beforeEach(async () => {
		vi.useFakeTimers();
		mock = getAxiosMock();
		store = useNuxtApp().vueApp.runWithContext(() => useSettingsStore());
		store.$reset();
		settings = generateSettingsModel({ config: { seed: 20261005 } });
		settings.downloadManagerSettings.downloadSchedule = {
			enabled: true,
			days: { Monday: { '09:00': 5000, '10:00': null }, Sunday: { '23:30': 1000 } },
		};
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		await subscribeSpyTo(store.setup()).onComplete();
		await vi.advanceTimersByTimeAsync(600);
		expect(mock.history.put).toEqual([]);
		vi.useRealTimers();
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(DownloadScheduleSection);
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();
	});
	afterEach(() => {
		render(null, container);
		container.remove();
		store.$reset();
		vi.restoreAllMocks();
		vi.useRealTimers();
	});

	async function enterSpeed(speed: number) {
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
		await nextTick();
		const input = getByRole(container, 'spinbutton') as HTMLInputElement;
		input.focus();
		fireEvent.input(input, { target: { value: String(speed) } });
		input.blur();
		await nextTick();
	}

	async function openReset() {
		fireEvent.click(getByRole(container, 'button', { name: 'Reset to default' }));
		return waitFor(() => getByRole(document.body, 'dialog'));
	}

	test('Should keep all saved limits when the reset confirmation is cancelled', async () => {
		// Arrange
		const dialog = await openReset();

		// Act
		fireEvent.click(getByRole(dialog, 'button', { name: 'Cancel' }));
		await nextTick();

		// Assert
		expect(mock.history.put).toEqual([]);
		expect(store.confirmedDownloadSchedule).toEqual(settings.downloadManagerSettings.downloadSchedule);
	});

	test('Should save a 500 kB/s box on release and preserve it when another box is painted before the response', async () => {
		// Arrange
		const first = Promise.withResolvers<[number, unknown]>();
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).replyOnce(() => first.promise)
			.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await enterSpeed(500);
		const cell = (day: number, slot: number) => container.querySelector<HTMLElement>(`[data-cy=schedule-cell-${day}-${slot}]`)!;
		const pointer = { bubbles: true, pointerType: 'mouse', isPrimary: true, pointerId: 1, button: 0 };
		const hit = vi.spyOn(document, 'elementFromPoint');
		const drag = async (start: HTMLElement, end: HTMLElement) => {
			hit.mockReturnValue(end);
			fireEvent(start, new PointerEvent('pointerdown', pointer));
			fireEvent(start, new PointerEvent('pointermove', pointer));
			await nextTick();
		};

		// Act: a cancelled drag and a preview must not reach the server.
		const monday = cell(0, 18);
		await drag(monday, cell(1, 21));
		fireEvent(monday, new PointerEvent('pointercancel', pointer));
		fireEvent(monday, new PointerEvent('pointerup', pointer));
		await drag(monday, cell(1, 19));
		expect(mock.history.put).toEqual([]);
		fireEvent(monday, new PointerEvent('pointerup', pointer));
		await waitFor(() => expect(mock.history.put).toHaveLength(1));
		const submitted: SettingsModelDTO = JSON.parse(mock.history.put[0]!.data);
		expect(submitted.downloadManagerSettings.downloadSchedule.days).toEqual({
			Monday: { '09:00': 500, '10:00': null }, Tuesday: { '09:00': 500, '10:00': null }, Sunday: { '23:30': 1000 },
		});

		// Act: draw a second box before the first save finishes.
		const wednesday = cell(2, 24);
		await drag(wednesday, cell(2, 26));
		expect(monday.getAttribute('aria-selected')).toBe('false');
		expect(monday.getAttribute('aria-label')).toContain('500 kB/s');
		fireEvent(wednesday, new PointerEvent('pointerup', pointer));
		await nextTick();
		expect(mock.history.put).toHaveLength(1);
		first.resolve([200, generateResultDTO(submitted)]);

		// Assert: the next write includes both boxes, not a stale copy of the week.
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Wednesday?.['12:00']).toBe(500));
		expect(mock.history.put).toHaveLength(2);
		expect(store.confirmedDownloadSchedule.days).toEqual({
			...submitted.downloadManagerSettings.downloadSchedule.days, Wednesday: { '12:00': 500, '13:30': null },
		});
		expect(cell(1, 19).getAttribute('aria-label')).toContain('500 kB/s');
	});

	test('Should keep separate boxes when switching modes after clearing the active range', async () => {
		// Arrange
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await enterSpeed(3000);
		const firstCell = container.querySelector('[data-cy=schedule-cell-0-18]')!;
		fireEvent.click(firstCell);
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Monday?.['09:00']).toBe(3000));

		// Act
		fireEvent.keyDown(firstCell, { key: 'ArrowRight', shiftKey: true });
		await nextTick();
		fireEvent.keyDown(container.querySelector('[data-cy=schedule-cell-0-19]')!, { key: 'ArrowDown', shiftKey: true });
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Tuesday?.['09:00']).toBe(3000));
		expect(container.querySelectorAll('[role=gridcell][aria-selected=true]')).toHaveLength(4);
		fireEvent.keyDown(container.querySelector('[data-cy=schedule-cell-1-19]')!, { key: 'Escape' });
		fireEvent.click(getByRole(container, 'radio', { name: 'Paused' }));
		await nextTick();
		fireEvent.click(container.querySelector('[data-cy=schedule-cell-2-24]')!);

		// Assert
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Wednesday?.['12:00']).toBe(DOWNLOAD_SCHEDULE_PAUSE));
		expect(store.confirmedDownloadSchedule.days.Monday).toEqual({ '09:00': 3000, '10:00': null });
		expect(store.confirmedDownloadSchedule.days.Tuesday).toEqual({ '09:00': 3000, '10:00': null });
		expect(container.querySelector('[data-cy=schedule-save-status]')?.textContent).toContain('Saved');
	});

	test('Should leave saved hours alone until a positive speed is entered and immediately apply a new mode to the box', async () => {
		// Arrange
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		const cell = container.querySelector('[data-cy=schedule-cell-0-18]')!;
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
		await nextTick();
		fireEvent.click(cell);
		await nextTick();
		expect(showErrorNotification).toHaveBeenCalledWith('Enter a speed limit first.', expect.any(Number));
		expect(cell.getAttribute('aria-selected')).toBe('false');
		expect(cell.getAttribute('aria-label')).toContain('5,000 kB/s');
		expect(mock.history.put).toEqual([]);

		// Act
		await enterSpeed(3000);
		fireEvent.click(cell);
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Monday?.['09:00']).toBe(3000));
		fireEvent.click(getByRole(container, 'radio', { name: 'Unlimited' }));
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Monday).toEqual({ '09:30': 5000, '10:00': null }));
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));

		// Assert
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Monday).toEqual({ '09:00': 3000, '09:30': 5000, '10:00': null }));
		expect(mock.history.put).toHaveLength(3);
		expect(cell.getAttribute('aria-selected')).toBe('true');
	});

	test('Should display the configured clock format while saving canonical half-hour keys', async () => {
		// Arrange
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		store.dateTimeSettings.timeFormat = 'pp';
		await enterSpeed(5000);
		const cell = container.querySelector('[data-cy=schedule-cell-1-43]')!;

		// Act
		fireEvent.click(cell);
		await nextTick();

		// Assert
		expect(cell.getAttribute('aria-label')).toBe('Tuesday 9:30 PM–10:00 PM: 5,000 kB/s');
		expect(container.querySelector('[data-cy=schedule-from]')!.textContent).toContain('9:30 PM');
		expect(container.querySelector('[data-cy=schedule-until]')!.textContent).toContain('10:00 PM');

		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Tuesday?.['21:30']).toBe(5000));

		// Assert
		expect(store.confirmedDownloadSchedule.days.Tuesday).toEqual({ '21:30': 5000, '22:00': null });
		expect(store.confirmedDownloadSchedule.days.Monday).toEqual(settings.downloadManagerSettings.downloadSchedule.days.Monday);
		expect(getByRole(container, 'radio', { name: 'Limited' }).getAttribute('aria-checked')).toBe('true');
	});

	test('Should prevent painting from overwriting an enabled change while it saves', async () => {
		// Arrange
		await enterSpeed(500);
		const grid = getByRole(container, 'grid');
		const toggle = container.querySelector<HTMLElement>('[data-cy=schedule-enable]')!;
		const { promise, resolve } = Promise.withResolvers<[number, unknown]>();
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(() => promise);

		// Act
		fireEvent.click(toggle);
		await waitFor(() => expect(mock.history.put).toHaveLength(1));
		fireEvent.click(container.querySelector('[data-cy=schedule-cell-0-18]')!);
		await nextTick();

		// Assert
		expect(toggle.getAttribute('aria-busy')).toBe('true');
		expect(grid.getAttribute('aria-disabled')).toBe('true');
		expect(mock.history.put).toHaveLength(1);
		expect(toggle.getAttribute('aria-checked')).toBe('true');
		const saved: SettingsModelDTO = JSON.parse(mock.history.put[0]!.data);
		expect(saved.downloadManagerSettings.downloadSchedule).toEqual({
			...settings.downloadManagerSettings.downloadSchedule,
			enabled: false,
		});
		resolve([200, generateResultDTO(saved)]);
		await waitFor(() => expect(toggle.getAttribute('aria-busy')).toBe('false'));
		expect(toggle.getAttribute('aria-busy')).toBe('false');
		expect(grid.getAttribute('aria-disabled')).toBe('false');
	});

	test('Should make the whole week Unlimited only after a confirmed reset succeeds', async () => {
		// Arrange
		const { promise, resolve } = Promise.withResolvers<[number, unknown]>();
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(() => promise);
		await enterSpeed(3000);
		const dialog = await openReset();

		// Act
		fireEvent.click(getByRole(dialog, 'button', { name: 'Reset to default' }));
		await waitFor(() => expect(mock.history.put).toHaveLength(1));
		const saved: SettingsModelDTO = JSON.parse(mock.history.put[0]!.data);

		// Assert: no optimistic wipe, and unrelated download settings are retained.
		expect(container.querySelector('[data-cy=schedule-cell-0-18]')!.getAttribute('aria-label')).toContain('5,000 kB/s');
		expect(saved.downloadManagerSettings).toEqual({
			...settings.downloadManagerSettings,
			downloadSchedule: { enabled: true, days: {} },
		});
		resolve([200, generateResultDTO(saved)]);
		await waitFor(() => expect(container.querySelector('[data-cy=schedule-cell-0-18]')!.getAttribute('aria-label')).toContain('Unlimited'));
		expect(decodeDownloadScheduleDays(store.confirmedDownloadSchedule.days)).toEqual(Array(336).fill(null));
		expect(getByRole(container, 'radio', { name: 'Paused' }).getAttribute('aria-checked')).toBe('true');
	});

	test('Should retain the saved schedule and editable draft when resetting fails', async () => {
		// Arrange
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).replyOnce((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).replyOnce(500, generateFailedResultDTO());
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		await enterSpeed(3000);
		fireEvent.click(container.querySelector('[data-cy=schedule-weekday-work-hours]')!);
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Friday?.['09:00']).toBe(3000));
		fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
		await nextTick();
		const dialog = await openReset();

		// Act
		const savedSchedule = vi.spyOn(useNuxtApp().$telemetry, 'downloadScheduleSaved');
		fireEvent.click(getByRole(dialog, 'button', { name: 'Reset to default' }));
		await waitFor(() => expect(getByRole(container, 'alert').textContent).toContain('Save failed.'));
		expect(savedSchedule).not.toHaveBeenCalled();

		// Assert
		expect(store.confirmedDownloadSchedule.days.Friday).toEqual({ '09:00': 3000, '18:00': null });
		expect(store.confirmedDownloadSchedule.days.Sunday).toEqual({ '23:30': 1000 });
		expect(container.querySelector('[data-cy=schedule-cell-0-18]')!.getAttribute('aria-label')).toContain('3,000 kB/s');
		expect(container.querySelectorAll('[role=gridcell][aria-selected=true]')).toHaveLength(90);
		expect((getByRole(container, 'spinbutton') as HTMLInputElement).valueAsNumber).toBe(3000);
		fireEvent.click(getByRole(container, 'button', { name: 'Retry' }));
		await waitFor(() => expect(store.confirmedDownloadSchedule.days).toEqual({}));
		expect(container.querySelector('[data-cy=schedule-save-error]')).toBeNull();
		expect(mock.history.put).toHaveLength(3);
		const saved: SettingsModelDTO = JSON.parse(mock.history.put[2]!.data);
		expect(saved.downloadManagerSettings.downloadSchedule).toEqual(store.confirmedDownloadSchedule);
		expect(saved.serverSettings).toEqual(settings.serverSettings);
		expect(savedSchedule).toHaveBeenCalledExactlyOnceWith('global', 'settings', { enabled: true, days: {} }, 'reset');
	});

	test('Should save an explicit Pause limit and display it after confirmation', async () => {
		// Arrange
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply((request) => [200, generateResultDTO(JSON.parse(request.data))]);
		const cell = container.querySelector('[data-cy=schedule-cell-0-18]')!;

		// Act
		fireEvent.click(cell);
		await nextTick();

		// Assert: preview uses the paused label and hides the positive speed field.
		expect(cell.getAttribute('aria-label')).toBe('Monday 09:00–09:30: Pause');
		expect(cell.classList.contains('paused')).toBe(true);
		expect(queryByRole(container, 'spinbutton')).toBeNull();
		await waitFor(() => expect(store.confirmedDownloadSchedule.days.Monday?.['09:00']).toBe(DOWNLOAD_SCHEDULE_PAUSE));

		// Assert: saved payload contains explicit Pause and confirmation keeps it selected.
		const saved: SettingsModelDTO = JSON.parse(mock.history.put[0]!.data);
		expect(saved.downloadManagerSettings.downloadSchedule).toEqual({
			...settings.downloadManagerSettings.downloadSchedule,
			days: {
				...settings.downloadManagerSettings.downloadSchedule.days,
				Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '09:30': 5000, '10:00': null },
			},
		});
		expect(getByRole(container, 'radio', { name: 'Paused' }).getAttribute('aria-checked')).toBe('true');
		expect(cell.getAttribute('aria-label')).toBe('Monday 09:00–09:30: Pause');
	});
});
