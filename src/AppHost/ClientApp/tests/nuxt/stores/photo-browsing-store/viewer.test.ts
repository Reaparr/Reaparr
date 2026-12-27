import { beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { of, Subject, throwError } from 'rxjs';
import { baseSetup, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateResultDTO } from '@mock';
import { plexPhotoApi } from '@api';
import { PhotoAssetKind, PlexMediaType, type PhotoAssetBrowseDTO, type PhotoAssetPageDTO, type PlexLibraryDTO } from '@dto';
import { useLibraryStore, useMediaStore, usePhotoBrowsingStore } from '@store';
import { mockPhotoMetadata } from '../../helpers/photo-metadata';
import type { IPhotoBrowseActivation } from '@/store/photoBrowsingStore';
import type { ResultDTO } from '@interfaces';
import { createDefaultMediaOverviewSort } from '@composables';

describe('PhotoBrowsingStore - bounded viewer sequence', () => {
	const owner = {};
	beforeAll(() => baseSetup());
	beforeEach(() => {
		getAxiosMock();
		setActivePinia(createPinia());
		vi.restoreAllMocks();
		mockPhotoMetadata();
	});

	const route = (partial: Partial<IPhotoBrowseActivation> = {}): IPhotoBrowseActivation => ({
		mode: 'library', libraryId: 7, view: 'assets', folderId: null, searchQuery: '', sort: createDefaultMediaOverviewSort(), ...partial,
	});
	const asset = (id: number, assetKind = PhotoAssetKind.Image): PhotoAssetBrowseDTO => ({
		id, plexServerId: 1, plexLibraryId: 7, plexServerName: 'Server', plexLibraryTitle: 'Photos', title: `Asset ${id}`,
		assetKind, container: assetKind === PhotoAssetKind.VideoClip ? 'mp4' : 'jpg', originalFilename: `${id}.jpg`, hasThumbnail: true,
		plexApiRatingKey: id, plexApiMetaDataKey: id, size: 10,
	});

	function setupAssets(items: PhotoAssetBrowseDTO[], totalCount = items.length) {
		vi.spyOn(plexPhotoApi, 'getPhotoAssetsEndpoint').mockReturnValue(of(generateResultDTO({ items, page: 1, pageSize: 100, totalCount, totalBytes: totalCount } as PhotoAssetPageDTO)));
		useLibraryStore().updateLibrary({ id: 7, plexServerId: 1, type: PlexMediaType.PhotoAlbum, isEnabled: true } as PlexLibraryDTO);
		const media = useMediaStore();
		vi.spyOn(media, 'getPhotoImageUrl').mockImplementation((photo) => of(`image-${photo.id}`));
		vi.spyOn(media, 'getMediaThumbnailUrl').mockReturnValue(of('thumb'));
		vi.spyOn(media, 'releasePhotoImageUrl');
	}

	test('wraps the complete sequence and keeps folder prefixes out of asset indexes', async () => {
		const items = [asset(1), asset(2), asset(3)];
		setupAssets(items);
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		expect(store.current?.id).toBe(2);
		expect(store.index).toBe(1);
		expect(store.count).toBe(3);
		await subscribeSpyTo(store.showAsset(3)).onComplete();
		expect(store.current?.id).toBe(1);
		await subscribeSpyTo(store.showAsset(-1)).onComplete();
		expect(store.current?.id).toBe(3);
	});

	test.each(['failure', 'partial', 'removed'])('Should close only on authoritative removal during refresh: %s', async (scenario) => {
		// Arrange
		const items = Array.from({ length: 100 }, (_, index) => asset(index + 1));
		setupAssets(items);
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		const request = vi.mocked(plexPhotoApi.getPhotoAssetsEndpoint).mockClear();
		const total = scenario === 'partial' ? 301 : 100;
		request.mockReturnValue(scenario === 'failure'
			? throwError(() => new Error('offline'))
			: of(generateResultDTO({ items: [asset(101), ...items.slice(2), asset(102)], page: 1, pageSize: 100, totalCount: total, totalBytes: total })));

		// Act
		await subscribeSpyTo(store.loadCurrent(true)).onComplete();

		// Assert
		expect(request).toHaveBeenCalledOnce();
		expect(store.dialog.open).toBe(scenario !== 'removed');
		if (scenario === 'removed') {
			expect(store.current).toBeNull();
			expect(store.slides).toEqual([]);
		} else {
			expect(store.current?.id).toBe(2);
			expect(store.slides.find((slide) => slide.index === store.index)?.url).toBe('image-2');
			expect(store.reloadError).toBe(scenario === 'failure');
		}
	});

	test.each(['image first', 'page first', 'navigate', 'resize'])('Should load the refreshed photo independently of its wraparound page: %s', async (scenario) => {
		// Arrange
		const items = Array.from({ length: 100 }, (_, index) => asset(index + 1));
		setupAssets(items);
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		const neighbor = new Subject<ResultDTO<PhotoAssetPageDTO>>();
		const preview = new Subject<string>();
		const images = vi.mocked(useMediaStore().getPhotoImageUrl).mockClear().mockReturnValueOnce(preview);
		const refreshed = [{ ...items[1]!, title: 'Updated' }, items[0]!, ...items.slice(2)];
		vi.mocked(plexPhotoApi.getPhotoAssetsEndpoint).mockImplementation((query) => query?.page === 1
			? of(generateResultDTO({ items: refreshed, page: 1, pageSize: 100, totalCount: 101, totalBytes: 101 }))
			: neighbor.asObservable());

		// Act
		const refresh = subscribeSpyTo(store.loadCurrent(true));
		expect(neighbor.observed).toBe(true);
		expect(preview.observed).toBe(true);
		expect(images).toHaveBeenCalledWith(refreshed[0]);
		expect(store.index).toBe(0);
		expect(store.slides[0]?.asset.title).toBe('Updated');
		expect(store.inspectionIdentity).toEqual({ libraryId: 7, assetId: 2 });
		if (scenario === 'image first') {
			preview.next('fresh-2');
			preview.complete();
			expect(store.slides[0]).toMatchObject({ url: 'fresh-2', loading: false, error: false });
		}
		if (scenario === 'navigate') await subscribeSpyTo(store.showAsset(1)).onComplete();
		if (scenario === 'resize') await subscribeSpyTo(store.resizeImages()).onComplete();
		neighbor.next(generateResultDTO({ items: [asset(101)], page: 2, pageSize: 100, totalCount: 101, totalBytes: 101 }));
		neighbor.complete();
		if (scenario !== 'image first') {
			preview.next('fresh-2');
			preview.complete();
		}
		await refresh.onComplete();

		// Assert
		const navigated = scenario === 'navigate';
		const expectedId = navigated ? 1 : 2;
		expect(store.index).toBe(navigated ? 1 : 0);
		expect(store.current?.id).toBe(expectedId);
		expect(store.inspectionIdentity).toEqual({ libraryId: 7, assetId: expectedId });
		expect(store.slides.find((slide) => slide.index === store.index)?.url).toBe(navigated ? 'image-1' : scenario === 'resize' ? 'image-2' : 'fresh-2');
		if (!navigated) {
			expect(store.slides.find((slide) => slide.index === 100)?.url).toBe('image-101');
			expect(images.mock.calls.filter(([photo]) => photo.id === 2)).toHaveLength(scenario === 'resize' ? 2 : 1);
		}
	});

	test('restores the last viewed overview focus and clears it when acknowledged', async () => {
		const items = [asset(1), asset(2)];
		setupAssets(items);
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		store.closeAssetDialog();
		expect(store.focusIndex).toBe(1);
		expect(store.scrollIndex).toBe(1);
		store.acknowledgeFocus();
		expect(store.focusIndex).toBeNull();
	});

	test('keeps at most three unique slides and releases image thumbnail URLs outside the window', async () => {
		const items = Array.from({ length: 10 }, (_, index) => asset(index + 1));
		setupAssets(items, 10);
		const media = useMediaStore();
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[4]!, 4)).onComplete();
		await subscribeSpyTo(store.showAsset(7)).onComplete();

		expect(store.slides.length).toBeLessThanOrEqual(3);
		expect(new Set(store.slides.map((slide) => `${slide.asset.plexLibraryId}:${slide.asset.id}`)).size).toBe(store.slides.length);
		expect(media.releasePhotoImageUrl).toHaveBeenCalled();
	});

	test('uses leased thumbnails for images and unleased thumbnails for clips', async () => {
		const still = asset(1);
		const clip = asset(2, PhotoAssetKind.VideoClip);
		setupAssets([still, clip]);
		const media = useMediaStore();
		const imageRequest = vi.spyOn(media, 'getPhotoImageUrl').mockReturnValue(of('image-url'));
		const thumbnailRequest = vi.spyOn(media, 'getMediaThumbnailUrl').mockReturnValue(of('thumb-url'));
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(still, 0)).onComplete();

		expect(store.slides.find((slide) => slide.asset.id === 1)).toEqual(expect.objectContaining({ url: 'image-url', error: false }));
		expect(imageRequest).toHaveBeenCalledTimes(1);
		expect(imageRequest).toHaveBeenCalledWith(still);

		await subscribeSpyTo(store.showAsset(1)).onComplete();
		expect(store.slides.find((slide) => slide.asset.id === 2)).toEqual(expect.objectContaining({ url: 'thumb-url', error: false }));
		expect(imageRequest).toHaveBeenCalledTimes(1);
		expect(thumbnailRequest).toHaveBeenCalled();

		store.closeAssetDialog();
		expect(media.releasePhotoImageUrl).toHaveBeenCalledWith('image-url');
		expect(media.releasePhotoImageUrl).not.toHaveBeenCalledWith('thumb-url');
	});

	test.each([PhotoAssetKind.Image, PhotoAssetKind.VideoClip])('shows a display error when a %s preview request fails', async (kind) => {
		// Arrange
		const item = asset(1, kind);
		setupAssets([item]);
		const media = useMediaStore();
		const failure = throwError(() => new Error('Preview unavailable'));
		vi.spyOn(media, 'getPhotoImageUrl').mockReturnValue(failure);
		vi.spyOn(media, 'getMediaThumbnailUrl').mockReturnValue(failure);
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();

		// Act
		await subscribeSpyTo(store.openAsset(item, 0)).onComplete();

		// Assert
		expect(store.slides[0]).toEqual(expect.objectContaining({ asset: item, url: '', loading: false, error: true }));
		expect(store.current?.id).toBe(item.id);
		expect(store.dialog.open).toBe(true);
		expect(store.navigating).toBe(false);
	});

	test('keeps decoded-image failures terminal without fallback loops and retries the thumbnail', async () => {
		const item = asset(1);
		setupAssets([item]);
		const media = useMediaStore();
		const imageRequest = vi.spyOn(media, 'getPhotoImageUrl').mockReturnValue(of('image-url'));
		const thumbnailRequest = vi.spyOn(media, 'getMediaThumbnailUrl').mockReturnValue(of('thumb-url'));
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(item, 0)).onComplete();

		expect(imageRequest).toHaveBeenCalledTimes(1);
		await subscribeSpyTo(store.imageFailed(0)).onComplete();
		expect(store.slides[0]).toEqual(expect.objectContaining({ url: '', loading: false, error: true }));
		expect(imageRequest).toHaveBeenCalledTimes(1);
		expect(thumbnailRequest).not.toHaveBeenCalled();

		await subscribeSpyTo(store.imageFailed(0)).onComplete();
		expect(store.slides[0]).toEqual(expect.objectContaining({ url: '', loading: false, error: true }));
		expect(imageRequest).toHaveBeenCalledTimes(1);

		await subscribeSpyTo(store.retryImage()).onComplete();
		expect(store.slides[0]).toEqual(expect.objectContaining({ url: 'image-url', loading: false, error: false }));
		expect(imageRequest).toHaveBeenCalledTimes(2);
	});

	test('cancels unfinished previews before loading the resized image', async () => {
		// Arrange
		const item = asset(1);
		setupAssets([item]);
		const pending = new Subject<string>();
		const media = useMediaStore();
		const request = vi.spyOn(media, 'getPhotoImageUrl').mockReturnValueOnce(pending).mockReturnValue(of('resized-image'));
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		const opening = subscribeSpyTo(store.openAsset(item, 0));
		expect(pending.observed).toBe(true);

		// Act
		await subscribeSpyTo(store.resizeImages()).onComplete();
		await opening.onComplete();
		pending.next('obsolete-image');

		// Assert
		expect(pending.observed).toBe(false);
		expect(request).toHaveBeenCalledTimes(2);
		expect(store.slides[0]).toEqual(expect.objectContaining({ url: 'resized-image', loading: false, error: false }));
		expect(store.current?.id).toBe(item.id);
		expect(store.navigating).toBe(false);
	});

	test('reloads the visible preview window without losing the current photo when the viewport changes', async () => {
		// Arrange
		const items = [asset(1), asset(2), asset(3)];
		setupAssets(items);
		const media = useMediaStore();
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		const previousUrls = store.slides.map((slide) => slide.url);
		const request = vi.spyOn(media, 'getPhotoImageUrl').mockImplementation((photo) => of(`resized-${photo.id}`));
		request.mockClear();
		vi.mocked(media.releasePhotoImageUrl).mockClear();

		// Act
		await subscribeSpyTo(store.resizeImages()).onComplete();

		// Assert
		expect(store.current?.id).toBe(2);
		expect(store.index).toBe(1);
		expect(store.slides.map((slide) => ({ id: slide.asset.id, url: slide.url, loading: slide.loading, error: slide.error })).sort((left, right) => left.id - right.id))
			.toEqual([
				{ id: 1, url: 'resized-1', loading: false, error: false },
				{ id: 2, url: 'resized-2', loading: false, error: false },
				{ id: 3, url: 'resized-3', loading: false, error: false },
			]);
		expect(request.mock.calls.map(([photo]) => photo.id).sort()).toEqual([1, 2, 3]);
		expect(vi.mocked(media.releasePhotoImageUrl).mock.calls.map(([url]) => url).sort()).toEqual(previousUrls.sort());
	});

	test.each(['success', 'reverse', 'failure', 'unresolved', 'resolve', 'close', 'disabled'])('keeps the active photo and inspection aligned at a delayed boundary: %s', async (scenario) => {
		const first = Array.from({ length: 100 }, (_, index) => asset(index + 1));
		const second = new Subject<ResultDTO<PhotoAssetPageDTO>>();
		setupAssets(first, 201);
		vi.mocked(plexPhotoApi.getPhotoAssetsEndpoint).mockImplementation((query) => query?.page === 1
			? of(generateResultDTO({ items: first, page: 1, pageSize: 100, totalCount: 201, totalBytes: 201 }))
			: second.asObservable());
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(first[98]!, 98)).onComplete();
		expect(store.current?.id).toBe(99);
		const next = subscribeSpyTo(store.showAsset(99));
		expect(second.observed).toBe(true);
		expect(store.current?.id).toBe(100);
		expect(store.inspectionIdentity).toEqual({ libraryId: 7, assetId: 100 });
		expect(store.slides.find((slide) => slide.index === store.index)?.asset.id).toBe(100);
		if (scenario === 'reverse') await subscribeSpyTo(store.showAsset(98)).onComplete();
		if (['unresolved', 'resolve', 'close', 'disabled'].includes(scenario)) {
			if (scenario === 'disabled') await subscribeSpyTo(store.setup()).onComplete();
			const pending = subscribeSpyTo(store.showAsset(100));
			expect(store.dialog.open).toBe(true);
			expect(store.index).toBe(100);
			expect(store.current).toBeNull();
			expect(store.inspectionIdentity).toBeNull();
			if (scenario === 'close') store.closeAssetDialog();
			if (scenario === 'disabled') {
				useLibraryStore().updateLibrary({ id: 7, plexServerId: 1, type: PlexMediaType.PhotoAlbum, isEnabled: false } as PlexLibraryDTO);
				await nextTick();
			}
			if (scenario === 'unresolved') second.error(new Error('Page unavailable'));
			else {
				second.next(generateResultDTO({ items: [asset(101), asset(102)], page: 2, pageSize: 100, totalCount: 201, totalBytes: 201 }));
				second.complete();
			}
			await pending.onComplete();
			if (scenario === 'resolve') {
				expect(store.dialog.open).toBe(true);
				expect(store.current?.id).toBe(101);
				expect(store.inspectionIdentity).toEqual({ libraryId: 7, assetId: 101 });
			} else {
				expect(store.dialog.open).toBe(false);
				expect(store.current).toBeNull();
				expect(store.slides).toEqual([]);
				if (scenario !== 'disabled') expect(store.focusIndex).toBe(99);
			}
			return;
		}
		if (scenario === 'failure') second.error(new Error('Neighbor unavailable'));
		else {
			second.next(generateResultDTO({ items: [asset(101)], page: 2, pageSize: 100, totalCount: 201, totalBytes: 201 }));
			second.complete();
		}
		await next.onComplete();
		const expected = scenario === 'reverse' ? 99 : 100;
		expect(store.index).toBe(expected - 1);
		expect(store.current?.id).toBe(expected);
		expect(store.inspectionIdentity).toEqual({ libraryId: 7, assetId: expected });
		expect(store.slides.find((slide) => slide.index === store.index)?.asset.id).toBe(expected);
	});

	test.each([false, true])('keeps the displayed slide focusable when wraparound fills the cache, early close: %s', async (earlyClose) => {
		const items = Array.from({ length: 601 }, (_, index) => asset(index + 1));
		const lastPage = new Subject<ResultDTO<PhotoAssetPageDTO>>();
		setupAssets(items.slice(0, 100), items.length);
		vi.mocked(plexPhotoApi.getPhotoAssetsEndpoint).mockImplementation((query) => {
			const page = query?.page ?? 1;
			if (page === 7) return lastPage.asObservable();
			return of(generateResultDTO({ items: items.slice((page - 1) * 100, page * 100), page, pageSize: 100, totalCount: 601, totalBytes: 601 }));
		});
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.requestRange(0, 600)).onComplete();
		await subscribeSpyTo(store.openAsset(items[1]!, 1)).onComplete();
		const navigation = subscribeSpyTo(store.showAsset(0));
		expect(store.dialog.open).toBe(true);
		expect(store.current?.id).toBe(1);
		expect(lastPage.observed).toBe(true);
		if (earlyClose) store.closeAssetDialog();
		lastPage.next(generateResultDTO({ items: [items[600]!], page: 7, pageSize: 100, totalCount: 601, totalBytes: 601 }));
		lastPage.complete();
		await navigation.onComplete();
		if (!earlyClose) {
			expect(store.slides.map((slide) => slide.asset.id)).toEqual([1, 601, 2]);
			store.closeAssetDialog();
		}
		expect(store.focusIndex).toBe(0);
		expect(store.scrollIndex).toBe(0);
		expect(store.overviewItemAt(0)).toMatchObject({ asset: { id: 1 } });
	});

	test('keeps a page-boundary navigation alive while resizing the viewer', async () => {
		// Arrange
		const pageOne = Array.from({ length: 100 }, (_, index) => asset(index + 1));
		const pageTwoAsset = asset(101);
		const pageTwo = new Subject<ResultDTO<PhotoAssetPageDTO>>();
		vi.spyOn(plexPhotoApi, 'getPhotoAssetsEndpoint').mockImplementation((query) =>
			query?.page === 1
				? of(generateResultDTO({ items: pageOne, page: 1, pageSize: 100, totalCount: 101, totalBytes: 101 } as PhotoAssetPageDTO))
				: pageTwo.asObservable());
		useLibraryStore().updateLibrary({ id: 7, plexServerId: 1, type: PlexMediaType.PhotoAlbum, isEnabled: true } as PlexLibraryDTO);
		const media = useMediaStore();
		vi.spyOn(media, 'getPhotoImageUrl').mockImplementation((photo) => of(`image-${photo.id}`));
		vi.spyOn(media, 'releasePhotoImageUrl');
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		const opening = subscribeSpyTo(store.showAsset(99));
		expect(pageTwo.observed).toBe(true);

		// Act
		await subscribeSpyTo(store.resizeImages()).onComplete();
		pageTwo.next(generateResultDTO({ items: [pageTwoAsset], page: 2, pageSize: 100, totalCount: 101, totalBytes: 101 } as PhotoAssetPageDTO));
		pageTwo.complete();
		await opening.onComplete();

		// Assert
		expect(store.current?.id).toBe(100);
		expect(store.index).toBe(99);
		expect(store.slides.map((slide) => slide.asset.id).sort((left, right) => left - right)).toEqual([99, 100, 101]);
		expect(store.slides.every((slide) => slide.url === `image-${slide.asset.id}` && !slide.loading && !slide.error)).toBe(true);
	});

	test('closes the viewer when its active context is replaced', async () => {
		const items = [asset(1)];
		setupAssets(items);
		vi.spyOn(plexPhotoApi, 'searchPhotoAssetsEndpoint').mockReturnValue(of(generateResultDTO({
			items: [], page: 1, pageSize: 100, totalCount: 0, totalBytes: 0,
		})));
		const store = usePhotoBrowsingStore();
		await subscribeSpyTo(store.activate(route(), owner)).onComplete();
		await subscribeSpyTo(store.openAsset(items[0]!, 0)).onComplete();
		await subscribeSpyTo(store.activate(route({ searchQuery: 'other' }), owner)).onComplete();
		expect(store.dialog.open).toBe(false);
		expect(store.slides).toEqual([]);
	});
});
