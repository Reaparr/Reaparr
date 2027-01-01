import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent, h } from 'vue';
import { flushPromises } from '@vue/test-utils';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { EMPTY, Subject } from 'rxjs';
import { createI18n } from 'vue-i18n';
import { baseSetup } from '@services-test-base';
import { useDialogStore, useDownloadStore, useFolderPathStore } from '@store';
import { DialogType } from '@enums';
import {
	FolderType,
	PlexMediaType,
	type DownloadMediaDTO,
	type DownloadPreviewContainerDTO,
	type DownloadPreviewRequest,
	type FolderPathDTO,
} from '@dto';
import { toDownloadSelectionKind } from '@composables/conversion';
import DownloadConfirmation from '@/components/Dialogs/DownloadConfirmation.vue';
import { FrontendTelemetryAction, FrontendTelemetryEvent } from '@composables/telemetry/events';
import messages from '@/lang/en-US.json';

const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});
const CardDialog = defineComponent({
	name: 'QCardDialog',
	emits: ['opened', 'closed'],
	setup(_, { slots, emit }) {
		return () => h('section', [
			slots['top-row']?.(), slots.default?.(), slots.actions?.({ close: () => emit('closed') }),
		]);
	},
});
const CancelButton = defineComponent({
	name: 'CancelButton',
	props: { cy: { type: String, required: true } },
	emits: ['click'],
	setup(props, { emit }) {
		return () => h('button', {
			'data-cy': props.cy,
			onClick: () => emit('click'),
		});
	},
});

const DirectoryBrowser = defineComponent({
	name: 'DirectoryBrowser',
	emits: ['confirm'],
	setup: () => () => h('div'),
});

function command(type: PlexMediaType): DownloadMediaDTO[] {
	return [{
		type,
		mediaIds: [101],
		plexServerId: 3,
		plexLibraryId: 4,
		qualities: [],
		selectionKind: toDownloadSelectionKind(type),
		keepCompletedInDownloadFolder: false,
	}];
}

function preview(title: string, type: PlexMediaType): DownloadPreviewContainerDTO {
	return {
		previews: [{ key: title, title, type, children: [], qualities: [], size: 1024 }],
		expanded: {}, totalSize: 1024,
	};
}

function folder(id: number, mediaType: PlexMediaType, folderType: FolderType, isDefault = false): FolderPathDTO {
	return { id, mediaType, folderType, isDefault, directory: `/destination/${id}`, displayName: `Folder ${id}`, isValid: true };
}

const families = [
	[PlexMediaType.Movie, PlexMediaType.Movie, FolderType.MovieFolder],
	[PlexMediaType.Episode, PlexMediaType.TvShow, FolderType.TvShowFolder],
	[PlexMediaType.MusicArtist, PlexMediaType.MusicArtist, FolderType.MusicFolder],
	[PlexMediaType.MusicAlbum, PlexMediaType.MusicArtist, FolderType.MusicFolder],
	[PlexMediaType.MusicTrack, PlexMediaType.MusicArtist, FolderType.MusicFolder],
	[PlexMediaType.PhotoAlbum, PlexMediaType.PhotoAlbum, FolderType.PhotosFolder],
	[PlexMediaType.PhotoImage, PlexMediaType.PhotoAlbum, FolderType.PhotosFolder],
	[PlexMediaType.OtherVideos, PlexMediaType.OtherVideos, FolderType.OtherVideosFolder],
] as const;

describe('DownloadConfirmation - family destinations and preview lifetime', () => {
	let pinia: Pinia;
	const mounted: Array<{ unmount: () => void }> = [];
	let previewRequests: DownloadPreviewRequest[];

	beforeAll(() => baseSetup());
	beforeEach(() => {
		pinia = createPinia();
		previewRequests = [];
		setActivePinia(pinia);
		capture.mockClear();
	});
	afterEach(() => {
		mounted.forEach((wrapper) => wrapper.unmount());
		mounted.length = 0;
		vi.restoreAllMocks();
	});

	async function render(paths: FolderPathDTO[], responses: Subject<DownloadPreviewContainerDTO | null>[]) {
		const downloadStore = useDownloadStore();
		let responseIndex = 0;
		vi.spyOn(downloadStore, 'previewDownload').mockImplementation((request) => {
			previewRequests.push(request);
			return responses[responseIndex++]?.asObservable() ?? EMPTY;
		});
		useFolderPathStore().$patch({ folderPaths: paths });
		const wrapper = await mountSuspended(DownloadConfirmation, {
			global: {
				plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
				stubs: { QCardDialog: CardDialog, CancelButton, DirectoryBrowser, QFileSize: true, QMediaTypeIcon: true },
			},
		});
		mounted.push(wrapper);
		return wrapper;
	}
	test.each(families)('Should use the persisted %s family default instead of the first or foreign destination', async (type, rootType, folderType) => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([
			folder(90, PlexMediaType.Games, FolderType.GamesVideosFolder, true),
			folder(20, rootType, folderType), folder(21, rootType, folderType, true),
		], [response]);

		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(type), origin: 'overview' });
		await flushPromises();
		const submit = () => wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!;
		expect(submit().attributes('disabled')).toBeDefined();
		response.next(preview('Chosen media', type));
		await flushPromises();
		expect(wrapper.text()).toContain('Downloading to:');
		expect(wrapper.text()).toContain('/destination/21');
		expect(submit().attributes('disabled')).toBeUndefined();
		await submit().trigger('click');
		expect(wrapper.emitted('download')?.[0]?.[0]).toMatchObject({ destinationFolderPathId: null, customDestinationFolderPath: '' });
	});

	test.each([false, true])('Should distinguish retained files from the configured destination (mixed: %s)', async (mixed) => {
		// Arrange
		const type = PlexMediaType.Movie;
		const selections = command(type);
		selections[0]!.keepCompletedInDownloadFolder = true;
		if (mixed) selections.push({ ...selections[0]!, mediaIds: [102], keepCompletedInDownloadFolder: false });
		const initial = new Subject<DownloadPreviewContainerDTO | null>();
		const custom = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([folder(21, type, FolderType.MovieFolder, true)], [initial, custom]);
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: selections, origin: 'search' });
		initial.next(preview('Movies', type));
		await flushPromises();
		const label = mixed ? 'Some files stay in the download folder. The rest move to:' : 'Completed files stay in the download folder. Configured destination:';
		expect(wrapper.text()).toContain(label);
		expect(wrapper.text()).toContain('/destination/21');

		// Act
		wrapper.getComponent(DirectoryBrowser).vm.$emit('confirm', { ...folder(0, type, FolderType.MovieFolder), directory: '/custom' });
		custom.next(preview('Movies', type));
		await flushPromises();

		// Assert
		expect(wrapper.text()).toContain(label);
		expect(wrapper.text()).not.toContain('Downloading to:');
		expect(wrapper.text()).toContain('/custom');
		await wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!.trigger('click');
		expect(previewRequests[1]).toEqual({ downloadMedias: selections, destinationFolderPathId: null, customDestinationFolderPath: '/custom' });
		expect(wrapper.emitted('download')).toEqual([[previewRequests[1], 'search']]);
	});

	test.each([PlexMediaType.MusicTrack, PlexMediaType.PhotoImage])('Should omit video quality controls from a %s preview', async (type) => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([], [response]);
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(type), origin: 'overview' });
		response.next(preview('Non-video asset', type));
		await flushPromises();
		expect(wrapper.text()).toContain('Non-video asset');
		expect(wrapper.text()).not.toContain('Quality');
	});

	test('Should keep Other Videos quality information and close the browser after a custom destination is selected', async () => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const customDestinationResponse = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([folder(10, PlexMediaType.Movie, FolderType.MovieFolder, true)], [response, customDestinationResponse]);
		const dialogStore = useDialogStore();
		const closeDialog = vi.spyOn(dialogStore, 'closeDialog');
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(PlexMediaType.OtherVideos), origin: 'details' });
		response.next(preview('Personal video', PlexMediaType.OtherVideos));
		await flushPromises();
		expect(wrapper.text()).toContain('Quality');
		expect(wrapper.text()).toContain('Not set');
		expect(wrapper.text()).not.toContain('/destination/10');

		wrapper.getComponent(DirectoryBrowser).vm.$emit('confirm', {
			...folder(0, PlexMediaType.OtherVideos, FolderType.OtherVideosFolder), directory: '/custom/personal-videos',
		});
		await flushPromises();
		expect(closeDialog).toHaveBeenCalledWith(DialogType.DirectoryBrowserDialog);
		customDestinationResponse.next(preview('Personal video', PlexMediaType.OtherVideos));
		await flushPromises();
		await wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!.trigger('click');
		const latestPreviewRequest = previewRequests[previewRequests.length - 1];
		expect(latestPreviewRequest).toMatchObject({
			destinationFolderPathId: null,
			customDestinationFolderPath: '/custom/personal-videos',
		});
		expect(wrapper.emitted('download')?.[0]?.[0]).toEqual(latestPreviewRequest);
	});

	test('Should treat a successful empty preview as an ineligible selection rather than a failed request', async () => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([], [response]);
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(PlexMediaType.PhotoImage), origin: 'photos' });
		response.next({ previews: [], expanded: {}, totalSize: 0 });
		await flushPromises();

		expect(wrapper.find('[data-cy="download-confirmation-error"]').exists()).toBe(false);
		expect(wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!.attributes('disabled')).toBeDefined();
	});

	test('Should show a failed preview, reject submission and retry the current selection', async () => {
		const failed = new Subject<DownloadPreviewContainerDTO | null>();
		const retried = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([], [failed, retried]);
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(PlexMediaType.PhotoImage), origin: 'photos' });
		failed.error(new Error('Preview unavailable'));
		await flushPromises();
		expect(wrapper.get('[data-cy="download-confirmation-error"]').text()).toContain('Unable to load the download preview');
		const submit = () => wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!;
		expect(submit().attributes('disabled')).toBeDefined();
		await submit().trigger('click');
		expect(wrapper.emitted('download')).toBeUndefined();

		await wrapper.get('[data-cy="download-confirmation-retry"]').trigger('click');
		expect(submit().attributes('disabled')).toBeDefined();
		retried.next(preview('Retried image', PlexMediaType.PhotoImage));
		await flushPromises();
		expect(wrapper.find('[data-cy="download-confirmation-error"]').exists()).toBe(false);
		expect(wrapper.text()).toContain('Retried image');
		expect(submit().attributes('disabled')).toBeUndefined();
	});

	test('Should recover a failed destination preview without enabling submission while loading', async () => {
		// Arrange
		const initial = new Subject<DownloadPreviewContainerDTO | null>();
		const failed = new Subject<DownloadPreviewContainerDTO | null>();
		const recovered = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([
			folder(5, PlexMediaType.PhotoAlbum, FolderType.PhotosFolder, true),
			folder(42, PlexMediaType.PhotoAlbum, FolderType.PhotosFolder),
		], [initial, failed, recovered]);
		const buttons = () => wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button');
		wrapper.getComponent(CardDialog).vm.$emit('opened', { downloadMedias: command(PlexMediaType.PhotoImage), origin: 'photos' });
		initial.next(preview('Initial image', PlexMediaType.PhotoImage));
		await flushPromises();

		// Act
		await buttons()[1]!.trigger('click');
		await flushPromises();
		await wrapper.findAllComponents({ name: 'QRadio' }).find((radio) => radio.props('val').id === 42)!.trigger('click');
		failed.error(new Error('Destination no longer exists'));
		await flushPromises();

		// Assert
		expect(wrapper.get('[data-cy="download-confirmation-error"]').text()).toContain('Unable to load the download preview');
		expect(buttons()[0]!.attributes('disabled')).toBeDefined();
		expect(buttons()[1]!.attributes('disabled')).toBeUndefined();
		await buttons()[0]!.trigger('click');
		expect(wrapper.emitted('download')).toBeUndefined();

		await wrapper.findAllComponents({ name: 'QRadio' }).find((radio) => radio.props('val').id === 5)!.trigger('click');
		await flushPromises();
		expect(previewRequests.map((request) => request.destinationFolderPathId)).toEqual([null, 42, 5]);
		expect(buttons()[0]!.attributes('disabled')).toBeDefined();
		expect(buttons()[1]!.attributes('disabled')).toBeUndefined();
		await buttons()[0]!.trigger('click');
		expect(wrapper.emitted('download')).toBeUndefined();

		recovered.next(preview('Recovered image', PlexMediaType.PhotoImage));
		await flushPromises();
		expect(wrapper.find('[data-cy="download-confirmation-error"]').exists()).toBe(false);
		expect(wrapper.text()).toContain('Recovered image');
		expect(wrapper.text()).toContain('/destination/5');
		expect(buttons()[0]!.attributes('disabled')).toBeUndefined();
		await buttons()[0]!.trigger('click');
		expect(wrapper.emitted('download')).toEqual([[
			{ downloadMedias: command(PlexMediaType.PhotoImage), destinationFolderPathId: 5, customDestinationFolderPath: '' },
			'photos',
		]]);
	});

	test('Should ignore a cancelled stale preview after a different family selection reopens', async () => {
		const stale = new Subject<DownloadPreviewContainerDTO | null>();
		const current = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([
			folder(31, PlexMediaType.MusicArtist, FolderType.MusicFolder, true),
			folder(41, PlexMediaType.PhotoAlbum, FolderType.PhotosFolder, true),
		], [stale, current]);
		const dialog = wrapper.getComponent(CardDialog);
		dialog.vm.$emit('opened', { downloadMedias: command(PlexMediaType.MusicArtist), origin: 'music' });
		dialog.vm.$emit('closed');
		dialog.vm.$emit('opened', { downloadMedias: command(PlexMediaType.PhotoImage), origin: 'photos' });
		current.next(preview('Current image', PlexMediaType.PhotoImage));
		stale.next(preview('Stale artist', PlexMediaType.MusicArtist));
		await flushPromises();
		expect(wrapper.text()).toContain('Current image');
		expect(wrapper.text()).not.toContain('Stale artist');
		expect(wrapper.text()).toContain('/destination/41');
		await wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!.trigger('click');
		expect(wrapper.emitted('download')?.[0]?.[1]).toBe('photos');
		expect(wrapper.emitted('download')?.[0]?.[0]).toMatchObject({
			destinationFolderPathId: null,
			downloadMedias: [{ type: PlexMediaType.PhotoImage, selectionKind: toDownloadSelectionKind(PlexMediaType.PhotoImage) }],
		});
	});
	test('Should capture preview and dismissal without forwarding destination text', async () => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([], [response]);
		const dialog = wrapper.getComponent(CardDialog);
		dialog.vm.$emit('opened', { downloadMedias: command(PlexMediaType.Movie), origin: 'library_comparison' });
		response.next(preview('Movie title', PlexMediaType.Movie));
		await flushPromises();
		await wrapper.get('[data-cy="download-confirmation-cancel"]').trigger('click');

		expect(capture).toHaveBeenCalledWith(FrontendTelemetryEvent.FrontendDownloadInteraction, {
			action: FrontendTelemetryAction.Preview,
			download_origin: 'library_comparison',
			media_type: PlexMediaType.Movie,
			selection_count: 1,
			destination_id: 0,
			is_custom_destination: true,
			is_retry: false,
		});
		expect(capture).toHaveBeenCalledWith(FrontendTelemetryEvent.FrontendDownloadInteraction, {
			action: FrontendTelemetryAction.Dismiss,
			download_origin: 'library_comparison',
			media_type: PlexMediaType.Movie,
			selection_count: 1,
		});
		expect(JSON.stringify(capture.mock.calls)).not.toContain('Movie title');
	});

	test('Should submit exactly once without confirmation or dismissal telemetry', async () => {
		const response = new Subject<DownloadPreviewContainerDTO | null>();
		const wrapper = await render([], [response]);
		const dialog = wrapper.getComponent(CardDialog);
		dialog.vm.$emit('opened', { downloadMedias: command(PlexMediaType.Movie), origin: 'library_comparison' });
		response.next(preview('Movie title', PlexMediaType.Movie));
		await flushPromises();
		await wrapper.get('[data-cy="download-confirmation-submit"]').findAll('button')[0]!.trigger('click');

		expect(capture.mock.calls.map(([, payload]) => payload.action)).toEqual([
			FrontendTelemetryAction.Preview,
		]);
		expect(wrapper.emitted('download')).toHaveLength(1);
		expect(capture.mock.calls.some(([, payload]) => payload.action === FrontendTelemetryAction.Confirm)).toBe(false);
		expect(capture.mock.calls.some(([, payload]) => payload.action === FrontendTelemetryAction.Dismiss)).toBe(false);
	});
});
