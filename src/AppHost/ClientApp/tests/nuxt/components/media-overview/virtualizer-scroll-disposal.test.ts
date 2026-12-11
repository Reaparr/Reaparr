import { afterEach, describe, expect, test, vi } from 'vitest';
import { effectScope, type EffectScope } from 'vue';
import { get } from '@vueuse/core';
import { useVirtualizer } from '@tanstack/vue-virtual';

const scopes: EffectScope[] = [];
const containers: HTMLElement[] = [];

afterEach(() => {
	for (const scope of scopes.splice(0))
		scope.stop();
	for (const container of containers.splice(0))
		container.remove();
	vi.restoreAllMocks();
});

function createMeasuredVirtualizer() {
	const frames: FrameRequestCallback[] = [];
	vi.spyOn(window, 'requestAnimationFrame').mockImplementation((callback) => frames.push(callback));
	const container = document.createElement('div');
	const row = document.createElement('div');
	row.dataset.index = '0';
	container.append(row);
	document.body.append(container);
	containers.push(container);
	Object.defineProperty(container, 'scrollHeight', { value: 5000 });
	let reportOffset: (offset: number, scrolling: boolean) => void = () => undefined;
	const scrollTo = vi.fn((offset: number) => {
		container.scrollTop = offset;
		reportOffset(offset, false);
	});
	const scope = effectScope();
	scopes.push(scope);
	const virtualizer = scope.run(() => useVirtualizer({
		count: 100,
		getScrollElement: () => container,
		estimateSize: () => 50,
		measureElement: () => 50,
		observeElementRect: (_instance, callback) => {
			callback({ width: 400, height: 600 });
		},
		observeElementOffset: (_instance, callback) => {
			reportOffset = callback;
			callback(0, false);
		},
		scrollToFn: scrollTo,
	}));
	if (!virtualizer)
		throw new Error('Expected an active virtualizer scope');
	get(virtualizer).getVirtualItems();
	get(virtualizer).measureElement(row);
	scrollTo.mockClear();
	return { virtualizer: get(virtualizer), scope, frames, scrollTo, container };
}

describe('Measured virtualizer scroll disposal', () => {
	test.each([0, 1])('Should stop queued scroll work when disposed after %i animation frames', (completedFrames) => {
		// Arrange
		const { virtualizer, scope, frames, scrollTo, container } = createMeasuredVirtualizer();
		virtualizer.scrollToIndex(20, { align: 'start' });
		expect(container.scrollTop).toBe(1000);
		expect(frames).toHaveLength(1);
		for (let frame = 0; frame < completedFrames; frame++)
			frames.shift()!(0);

		// Act
		scope.stop();
		scrollTo.mockClear();
		for (const callback of frames.splice(0))
			callback(0);

		// Assert
		expect(frames).toEqual([]);
		expect(scrollTo).not.toHaveBeenCalled();
		expect(container.scrollTop).toBe(1000);
	});

	test('Should finish a measured scroll while the scope remains mounted', () => {
		// Arrange
		const { virtualizer, frames, scrollTo, container } = createMeasuredVirtualizer();

		// Act
		virtualizer.scrollToIndex(20, { align: 'start' });
		expect(frames).toHaveLength(1);
		frames.shift()!(0);
		expect(frames).toHaveLength(1);
		frames.shift()!(16);

		// Assert
		expect(container.scrollTop).toBe(1000);
		expect(scrollTo).toHaveBeenCalledTimes(1);
		expect(frames).toEqual([]);
	});
});
