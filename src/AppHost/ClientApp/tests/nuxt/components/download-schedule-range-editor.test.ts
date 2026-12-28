import { useNuxtApp } from '#app';
import { fireEvent, getByRole, queryByRole } from '@testing-library/dom';
import { defineComponent, h, nextTick, reactive, render, type AppContext } from 'vue';
import { afterEach, describe, expect, test, vi } from 'vitest';
import { DOWNLOAD_SCHEDULE_PAUSE, type DownloadScheduleRange } from '@composables/download-schedule';
import DownloadScheduleRangeEditor from '@components/Views/Settings/DownloadScheduleRangeEditor.vue';

const days = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];
const range = { days: [0], from: 18, until: 19 };
interface EditorProps {
	range: DownloadScheduleRange;
	days: string[];
	timeFormat: string;
	locale: string;
	saved?: boolean;
	saving: boolean;
}

interface EditorHarness {
	container: HTMLElement;
	props: EditorProps;
	applied: (number | null)[];
	previews: (number | null | undefined)[];
	unmount: () => void;
}

async function mountEditor(): Promise<EditorHarness> {
	const container = document.createElement('div');
	document.body.append(container);
	const props = reactive<EditorProps>({
		range: { ...range, days: [] },
		days,
		timeFormat: 'HH:mm',
		locale: 'en-US',
		saving: false,
	});
	const applied: (number | null)[] = [];
	const previews: (number | null | undefined)[] = [];
	const Root = defineComponent({
		setup: () => () => h(DownloadScheduleRangeEditor, {
			...props,
			onApply: (limit: number | null) => applied.push(limit),
			onPreview: (limit: number | null | undefined) => previews.push(limit),
		}),
	});
	const vnode = h(Root);
	vnode.appContext = useNuxtApp().vueApp._context as AppContext;
	render(vnode, container);
	await nextTick();
	fireEvent.click(getByRole(container, 'radio', { name: 'Limited' }));
	props.range = range;
	await nextTick();
	return {
		container,
		props,
		applied,
		previews,
		unmount: () => {
			render(null, container);
			container.remove();
		},
	};
}

function limitInput(container: HTMLElement): HTMLInputElement {
	return getByRole(container, 'spinbutton') as HTMLInputElement;
}

async function enterLimit(container: HTMLElement, value: number, commit = true) {
	const input = limitInput(container);
	input.focus();
	fireEvent.input(input, { target: { value: String(value) } });
	if (commit) input.blur();
	await nextTick();
}

function expectNumericValue(container: HTMLElement, value: number) {
	expect(limitInput(container).valueAsNumber).toBe(value);
}

describe('DownloadScheduleRangeEditor autosave', () => {
	let harness: EditorHarness | undefined;

	afterEach(() => {
		harness?.unmount();
		vi.useRealTimers();
	});

	test('Should preview typing immediately but submit only the final speed after a pause', async () => {
		// Arrange
		vi.useFakeTimers();
		harness = await mountEditor();
		const input = limitInput(harness.container);
		expect(input.value).toBe('');
		expect(input.placeholder).toBe('0 kB/s');
		expect(harness.container.textContent).toContain('Enter a speed limit first.');

		// Act
		await enterLimit(harness.container, 50, false);
		await vi.advanceTimersByTimeAsync(300);
		await enterLimit(harness.container, 500, false);
		await vi.advanceTimersByTimeAsync(300);

		// Assert
		expect(harness.applied).toEqual([]);
		expect(harness.previews.at(-1)).toBe(500);
		expect(getByRole(harness.container, 'status').textContent).toContain('Saving');
		await vi.advanceTimersByTimeAsync(200);
		expect(harness.applied).toEqual([500]);
		input.blur();
		expect(harness.applied).toEqual([500]);
	});

	test('Should submit the last pending speed exactly once when the editor unmounts', async () => {
		vi.useFakeTimers();
		harness = await mountEditor();
		await enterLimit(harness.container, 50, false);
		await enterLimit(harness.container, 500, false);
		expect(harness.applied).toEqual([]);

		const { applied, unmount } = harness;
		unmount();
		harness = undefined;

		expect(applied).toEqual([500]);
		await vi.advanceTimersByTimeAsync(500);
		expect(applied).toEqual([500]);
	});

	test.each(['Enter', 'blur'])('Should commit immediately on %s and remember the last speed across mode changes', async (event) => {
		// Arrange
		vi.useFakeTimers();
		harness = await mountEditor();
		await enterLimit(harness.container, 1000, false);
		const input = limitInput(harness.container);
		// Vue ignores bubbled events timestamped at listener attachment. Stay inside the debounce window.
		await vi.advanceTimersByTimeAsync(1);

		// Act
		if (event === 'Enter') fireEvent.keyDown(input, { key: 'Enter', code: 'Enter' });
		else input.blur();
		expect(harness.applied).toEqual([1000]);
		fireEvent.click(getByRole(harness.container, 'radio', { name: 'Unlimited' }));
		await nextTick();
		expect(queryByRole(harness.container, 'spinbutton')).toBeNull();
		fireEvent.click(getByRole(harness.container, 'radio', { name: 'Limited' }));
		await vi.advanceTimersByTimeAsync(500);

		// Assert
		expectNumericValue(harness.container, 1000);
		expect(harness.applied).toEqual([1000, null, 1000]);
	});

	test.each([null, 0, 2147483648])('Should cancel a pending speed when replaced by %s', async (invalid) => {
		// Arrange
		vi.useFakeTimers();
		harness = await mountEditor();
		await enterLimit(harness.container, 500, false);
		const input = limitInput(harness.container);

		// Act
		if (invalid === null) {
			fireEvent.input(input, { target: { value: '' } });
			input.blur();
		} else {
			await enterLimit(harness.container, invalid);
		}
		await vi.advanceTimersByTimeAsync(500);

		// Assert
		expect(harness.applied).toEqual([]);
		expect(harness.previews.at(-1)).toBeUndefined();
		expect(harness.container.textContent).toContain(invalid ? 'Enter a whole number' : 'Enter a speed');
	});

	test('Should not replace a newer speed when an older save finishes', async () => {
		// Arrange
		vi.useFakeTimers();
		harness = await mountEditor();
		await enterLimit(harness.container, 200);
		harness.props.saving = true;
		await enterLimit(harness.container, 300, false);

		// Act
		harness.props.saving = false;
		harness.props.saved = true;
		await nextTick();

		// Assert
		expect(getByRole(harness.container, 'status').textContent).toContain('Saving');
		expectNumericValue(harness.container, 300);
		await vi.advanceTimersByTimeAsync(500);
		expect(harness.applied).toEqual([200, 300]);
	});

	test('Should give the numeric bandwidth input a descriptive accessible name with units', async () => {
		// Arrange
		harness = await mountEditor();

		// Act
		const input = getByRole(harness.container, 'spinbutton', { name: /limit.*kB\/s/i });

		// Assert
		expect(input).toBe(limitInput(harness.container));
	});

	test('Should preview and apply Pause with a text-only radio label', async () => {
		// Arrange
		harness = await mountEditor();
		const pause = getByRole(harness.container, 'radio', { name: 'Paused' });
		expect(pause.querySelector('.mdi-pause')).toBeNull();
		expect(Array.from(harness.container.querySelectorAll('[role="radio"]'), (radio) => radio.textContent?.trim()))
			.toEqual(['Paused', 'Unlimited', 'Limited']);

		// Act
		fireEvent.click(pause);
		await nextTick();

		// Assert
		expect(pause.getAttribute('aria-checked')).toBe('true');
		expect(queryByRole(harness.container, 'spinbutton')).toBeNull();
		expect(harness.previews.at(-1)).toBe(DOWNLOAD_SCHEDULE_PAUSE);
		expect(harness.applied).toEqual([DOWNLOAD_SCHEDULE_PAUSE]);

		// Act: confirmation does not switch the tool back to Limited.
		harness.props.saved = true;
		await nextTick();

		// Assert
		const confirmed = getByRole(harness.container, 'radio', { name: 'Paused' });
		expect(confirmed.getAttribute('aria-checked')).toBe('true');
		expect(getByRole(harness.container, 'status').textContent).toContain('Saved');
	});
});
