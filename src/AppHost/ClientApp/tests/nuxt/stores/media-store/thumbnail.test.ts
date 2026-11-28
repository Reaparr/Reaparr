import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { useMediaStore } from '@store';

describe('Media thumbnail Blob cache', () => {
	beforeAll(() => baseSetup());
	beforeEach(() => setActivePinia(createPinia()));
	afterEach(() => vi.restoreAllMocks());

	test('Should retain the fetched Blob and reuse its cached object URL', async () => {
		const mock = getAxiosMock();
		const image = new Blob(['thumbnail bytes'], { type: 'image/png' });
		const createObjectURL = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:thumbnail-cache-test');
		const query = { plexServerId: 11, plexKey: '22', metaDataKey: 33, width: 200, height: 300 };
		mock.onGet('/api/PlexMedia/thumbnail').reply(200, image);
		const store = useMediaStore();

		const first = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await first.onComplete();
		const second = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await second.onComplete();

		expect(createObjectURL).toHaveBeenCalledExactlyOnceWith(image);
		expect(first.getFirstValue()).toBe('blob:thumbnail-cache-test');
		expect(second.getFirstValue()).toBe(first.getFirstValue());
		expect(mock.history.get.filter((request) => request.url === '/api/PlexMedia/thumbnail')).toHaveLength(1);
	});
	test('Keeps each requested thumbnail size reusable for the same media', async () => {
		const store = useMediaStore();
		const mock = getAxiosMock();
		const card = { plexServerId: 3, plexKey: '42', metaDataKey: 7, width: 300, height: 450 };
		const slide = { ...card, width: 1280, height: 720 };
		const urls = vi.spyOn(URL, 'createObjectURL').mockReturnValueOnce('blob:card').mockReturnValueOnce('blob:slide');
		mock.onGet('/api/PlexMedia/thumbnail').reply((config) => [200, new Blob([String(config.params.width)])]);
		const results: string[] = [];
		for (const query of [card, slide, card, slide]) {
			const request = subscribeSpyTo(store.getMediaThumbnailUrl(query));
			await request.onComplete();
			results.push(request.getFirstValue()!);
		}
		expect(results).toEqual(['blob:card', 'blob:slide', 'blob:card', 'blob:slide']);
		expect(urls).toHaveBeenCalledTimes(2);
		expect(mock.history.get.map((r) => [r.params.width, r.params.height])).toEqual([[300, 450], [1280, 720]]);
	});
});
