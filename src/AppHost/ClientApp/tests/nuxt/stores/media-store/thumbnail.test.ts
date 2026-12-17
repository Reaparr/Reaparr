import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexAccountPaths } from '@api/api-paths';
import { generatePlexAccount, generateResultDTO } from '@mock';
import { useAccountStore, useMediaStore } from '@store';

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
	test('starts on subscription and aborts only the abandoned thumbnail transfer', async () => {
		const mock = getAxiosMock();
		const query = { plexServerId: 3, plexKey: '42', metaDataKey: 7, width: 300, height: 450 };
		const store = useMediaStore();
		const gate = Promise.withResolvers<undefined>();
		const started = Promise.withResolvers<NonNullable<(typeof mock.history.get)[number]['signal']>>();
		const created = vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:current');
		mock.onGet('/api/PlexMedia/thumbnail').replyOnce(async (config) => {
			started.resolve(config.signal!);
			await gate.promise;
			return [200, new Blob(['abandoned'])];
		}).onGet('/api/PlexMedia/thumbnail').reply(200, new Blob(['current']));
		const request = store.getMediaThumbnailUrl(query);
		expect(mock.history.get).toHaveLength(0);
		const next = vi.fn();
		const abandoned = request.subscribe(next);
		const signal = await started.promise;
		expect(signal.aborted).toBe(false);
		const current = subscribeSpyTo(request);
		abandoned.unsubscribe();
		expect(signal.aborted).toBe(true);
		gate.resolve(undefined);
		await current.onComplete();
		expect(current.getFirstValue()).toBe('blob:current');
		expect(next).not.toHaveBeenCalled();
		expect(created).toHaveBeenCalledTimes(1);
		const cached = subscribeSpyTo(request);
		await cached.onComplete();
		expect(cached.getFirstValue()).toBe('blob:current');
		expect(mock.history.get).toHaveLength(2);
	});

	test('Releases displaced and current posters on reset without caching a late response', async () => {
		const store = useMediaStore();
		const query = { plexServerId: 1, plexKey: '2', metaDataKey: 3, width: 200, height: 300 };
		const mock = getAxiosMock();
		const image = new Blob(['poster'], { type: 'image/jpeg' });
		const gate = Promise.withResolvers<undefined>();
		const created = vi.spyOn(URL, 'createObjectURL').mockReturnValueOnce('blob:first').mockReturnValueOnce('blob:replacement').mockReturnValueOnce('blob:new-session');
		const revoked = vi.spyOn(URL, 'revokeObjectURL').mockImplementation(() => {});
		mock.onGet('/api/PlexMedia/thumbnail').replyOnce(200, image)
			.onGet('/api/PlexMedia/thumbnail').replyOnce(200, image)
			.onGet('/api/PlexMedia/thumbnail').replyOnce(async () => {
				await gate.promise;
				return [200, image];
			}).onGet('/api/PlexMedia/thumbnail').reply(200, image);
		const first = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		const replacement = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		const pending = subscribeSpyTo(store.getMediaThumbnailUrl({ ...query, metaDataKey: 4 }));
		await Promise.all([first.onComplete(), replacement.onComplete()]);
		expect([first.getFirstValue(), replacement.getFirstValue()]).toEqual(['blob:first', 'blob:replacement']);
		expect(revoked).not.toHaveBeenCalled();
		store.$reset();
		store.$reset();
		gate.resolve(undefined);
		await pending.onComplete();
		expect(pending.getFirstValue()).toBe('');
		expect(revoked.mock.calls.flat()).toEqual(['blob:first', 'blob:replacement']);
		expect(created).toHaveBeenCalledTimes(2);
		const fresh = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await fresh.onComplete();
		expect(fresh.getFirstValue()).toBe('blob:new-session');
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

describe('Media thumbnail server access guard', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		setActivePinia(createPinia());
		mock = getAxiosMock();
	});
	afterEach(() => {
		mock.restore();
		vi.restoreAllMocks();
	});

	const query = { plexServerId: 11, plexKey: '22', metaDataKey: 33, width: 200, height: 300 };
	const thumbnailRequests = () => mock.history.get.filter((request) => request.url === '/api/PlexMedia/thumbnail');

	test('Allows the request while account server access is unknown', async () => {
		const image = new Blob(['thumbnail bytes'], { type: 'image/png' });
		vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:access-unknown');
		mock.onGet('/api/PlexMedia/thumbnail').reply(200, image);
		const store = useMediaStore();

		const result = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await result.onComplete();

		expect(result.getFirstValue()).toBe('blob:access-unknown');
		expect(thumbnailRequests()).toHaveLength(1);
	});

	test('Skips requests after a successful empty account refresh', async () => {
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([]));
		await subscribeSpyTo(useAccountStore().refreshAccounts()).onComplete();
		const result = subscribeSpyTo(useMediaStore().getMediaThumbnailUrl(query));
		await result.onComplete();

		expect(result.getFirstValue()).toBe('');
		expect(thumbnailRequests()).toHaveLength(0);
	});

	test('Skips the request when accounts are loaded without enabled, validated server access', async () => {
		useAccountStore().accounts = [
			generatePlexAccount({ id: 1, partialData: { isEnabled: true, isValidated: true, plexServerAccess: [12] } }),
		];
		const store = useMediaStore();

		const result = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await result.onComplete();

		expect(result.getFirstValue()).toBe('');
		expect(thumbnailRequests()).toHaveLength(0);
	});

	test('Skips the request when server access only belongs to disabled or unvalidated accounts', async () => {
		useAccountStore().accounts = [
			generatePlexAccount({ id: 1, partialData: { isEnabled: false, isValidated: true, plexServerAccess: [11] } }),
			generatePlexAccount({ id: 2, partialData: { isEnabled: true, isValidated: false, plexServerAccess: [11] } }),
		];
		const store = useMediaStore();

		const result = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await result.onComplete();

		expect(result.getFirstValue()).toBe('');
		expect(thumbnailRequests()).toHaveLength(0);
	});

	test('Requests the thumbnail once a validated account gains server access', async () => {
		const image = new Blob(['thumbnail bytes'], { type: 'image/png' });
		vi.spyOn(URL, 'createObjectURL').mockReturnValue('blob:access-granted');
		mock.onGet('/api/PlexMedia/thumbnail').reply(200, image);
		const accountStore = useAccountStore();
		const store = useMediaStore();

		accountStore.accounts = [
			generatePlexAccount({ id: 1, partialData: { isEnabled: true, isValidated: true, plexServerAccess: [12] } }),
		];
		const denied = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await denied.onComplete();
		expect(denied.getFirstValue()).toBe('');

		accountStore.accounts = [
			generatePlexAccount({ id: 1, partialData: { isEnabled: true, isValidated: true, plexServerAccess: [11] } }),
		];
		const granted = subscribeSpyTo(store.getMediaThumbnailUrl(query));
		await granted.onComplete();

		expect(granted.getFirstValue()).toBe('blob:access-granted');
		expect(thumbnailRequests()).toHaveLength(1);
	});
});
