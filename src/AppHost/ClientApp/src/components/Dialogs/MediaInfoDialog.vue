<template>
	<QCardDialog
		:name="DialogType.MediaInfoDialog"
		:width="versions.length > 1 ? '1220px' : '960px'"
		content-height="80"
		close-button
		cy="media-info-dialog"
		@closed="emit('close')">
		<template #title>
			<div class="media-info-dialog__title ellipsis" :title="fileName">
				{{ fileName ? t('components.media-info.open', { title: fileName }) : t('components.media-info.title') }}
			</div>
		</template>
		<template #default>
			<div class="media-info-dialog" :aria-busy="loading">
				<div v-if="item.type === PlexMediaType.MusicTrack" class="row q-gutter-x-sm">
					<span v-if="item.discNumber">{{ t('components.media-info.disc') }} {{ item.discNumber }}</span>
					<span v-if="item.trackNumber">{{ t('components.media-info.track') }} {{ item.trackNumber }}</span>
				</div>
				<div :class="{ 'media-info-dialog__layout': versions.length > 1 }">
					<q-tabs
						v-if="versions.length > 1"
						v-model="selectedMediaId"
						@update:model-value="telemetry.mediaVersionSelected(item)"
						vertical
						no-caps
						class="media-info-dialog__versions"
						indicator-color="primary"
						aria-orientation="vertical"
						:aria-label="t('components.details-overview.available-files')">
						<q-tab v-for="version in versions" :id="`${tabId}-${version.value}`" :key="version.value"
							:name="version.value" :title="version.fileName" content-class="full-width">
							<div class="media-info-dialog__version">
								<strong>{{ version.label }}</strong>
								<span class="text-caption">{{ version.fileName }}</span>
							</div>
						</q-tab>
					</q-tabs>
					<section
						:key="selectedMediaId"
						class="media-info-dialog__details"
						:role="versions.length > 1 ? 'tabpanel' : undefined"
						:aria-labelledby="versions.length > 1 ? `${tabId}-${selectedMediaId}` : undefined"
						:tabindex="versions.length > 1 ? 0 : undefined">
						<div v-for="part in parts" :key="part.id" class="media-info-dialog__part">
							<section class="media-info-dialog__section">
								<h3>{{ t('components.media-info.file') }}</h3>
								<div class="media-info-dialog__facts">
									<dl class="media-info-dialog__file-name-fact">
										<dt>{{ t('components.media-info.file-name') }}</dt>
										<dd class="media-info-dialog__filename">
											{{ part.fileName }}
										</dd>
									</dl>
									<dl v-if="parts.length > 1 && part.partIndex != null">
										<dt>{{ t('components.media-info.part') }}</dt>
										<dd>{{ part.partIndex + 1 }}</dd>
									</dl>
									<dl v-if="part.container">
										<dt>{{ t('components.media-info.container') }}</dt>
										<dd>{{ part.container }}</dd>
									</dl>
									<dl v-if="part.size">
										<dt>{{ t('components.media-info.size') }}</dt>
										<dd><QFileSize :size="part.size" /></dd>
									</dl>
									<dl v-if="part.duration">
										<dt>{{ t('components.media-info.duration') }}</dt>
										<dd><QDuration :value="Math.round(part.duration / 1000)" /></dd>
									</dl>
									<dl v-if="part.bitrateKbps">
										<dt>{{ t('components.media-info.bitrate') }}</dt>
										<dd>{{ formatRate(part.bitrateKbps) }}</dd>
									</dl>
									<dl v-if="part.isAccessible != null">
										<dt>{{ t('components.media-info.accessible') }}</dt>
										<dd>{{ yesNo(part.isAccessible) }}</dd>
									</dl>
									<dl v-if="part.isAvailable != null">
										<dt>{{ t('components.media-info.available') }}</dt>
										<dd>{{ yesNo(part.isAvailable) }}</dd>
									</dl>
									<dl v-if="part.isOptimizedVersion != null">
										<dt>{{ t('components.media-info.optimized-version') }}</dt>
										<dd>{{ yesNo(part.isOptimizedVersion) }}</dd>
									</dl>
								</div>
							</section>
							<section v-if="part.videoFacts.length || part.videoStreams.length" class="media-info-dialog__section">
								<h3>{{ t('components.media-info.video') }}</h3>
								<div class="media-info-dialog__facts">
									<dl v-for="fact in part.videoFacts" :key="fact.label">
										<dt>{{ fact.label }}</dt>
										<dd>{{ fact.value }}</dd>
									</dl>
								</div>
								<div v-for="(stream, index) in part.videoStreams" :key="index" class="media-info-dialog__facts">
									<dl v-if="stream.width && stream.height">
										<dt>{{ t('components.media-info.dimensions') }}</dt>
										<dd>{{ stream.width }} × {{ stream.height }}</dd>
									</dl>
									<dl v-if="stream.format || stream.codec">
										<dt>{{ t('components.media-info.codec') }}</dt>
										<dd>{{ stream.format || stream.codec }}</dd>
									</dl>
									<dl v-if="stream.profile">
										<dt>{{ t('components.media-info.profile') }}</dt>
										<dd>{{ stream.profile }}</dd>
									</dl>
									<dl v-if="stream.level != null">
										<dt>{{ t('components.media-info.level') }}</dt>
										<dd>{{ formatLevel(stream.level, stream.codec) }}</dd>
									</dl>
									<dl v-if="stream.bitrateKbps">
										<dt>{{ t('components.media-info.bitrate') }}</dt>
										<dd>{{ formatRate(stream.bitrateKbps) }}</dd>
									</dl>
									<dl v-if="stream.bitDepth">
										<dt>{{ t('components.media-info.bit-depth') }}</dt>
										<dd>{{ stream.bitDepth }}-bit</dd>
									</dl>
									<dl v-if="stream.frameRate">
										<dt>{{ t('components.media-info.frame-rate') }}</dt>
										<dd>{{ stream.frameRate }} fps</dd>
									</dl>
									<dl v-if="stream.scanType">
										<dt>{{ t('components.media-info.scan-type') }}</dt>
										<dd>{{ stream.scanType }}</dd>
									</dl>
									<dl v-if="stream.chromaSubsampling">
										<dt>{{ t('components.media-info.chroma-subsampling') }}</dt>
										<dd>{{ stream.chromaSubsampling }}</dd>
									</dl>
									<dl v-if="stream.hdrFormat">
										<dt>HDR</dt>
										<dd>{{ stream.hdrFormat }}</dd>
									</dl>
									<dl v-if="stream.dolbyVisionProfile != null">
										<dt>{{ t('components.media-info.dolby-vision-profile') }}</dt>
										<dd>{{ stream.dolbyVisionProfile }}</dd>
									</dl>
									<dl v-if="stream.colorSpace">
										<dt>{{ t('components.media-info.color-space') }}</dt>
										<dd>{{ stream.colorSpace }}</dd>
									</dl>
									<dl v-if="stream.colorPrimaries">
										<dt>{{ t('components.media-info.color-primaries') }}</dt>
										<dd>{{ stream.colorPrimaries }}</dd>
									</dl>
									<dl v-if="stream.colorTransfer">
										<dt>{{ t('components.media-info.color-transfer') }}</dt>
										<dd>{{ stream.colorTransfer }}</dd>
									</dl>
								</div>
							</section>
							<template v-for="section in part.sections" :key="section.type">
								<section v-if="section.streams.length || section.hasAudioFacts" class="media-info-dialog__section">
									<h3>{{ section.label }}{{ section.streams.length ? ` (${section.streams.length})` : '' }}</h3>
									<div v-if="section.hasAudioFacts" class="media-info-dialog__facts">
										<dl v-if="part.audioFormat">
											<dt>{{ t('components.media-details-summary.audio') }}</dt>
											<dd>{{ part.audioFormat }}</dd>
										</dl>
										<dl v-if="part.audioBitDepth">
											<dt>{{ t('components.media-info.bit-depth') }}</dt>
											<dd>{{ part.audioBitDepth }}-bit</dd>
										</dl>
										<dl v-if="part.audioSampleRateHz">
											<dt>{{ t('components.media-info.sample-rate') }}</dt>
											<dd>{{ formatFrequency(part.audioSampleRateHz) }}</dd>
										</dl>
									</div>
									<div v-for="(stream, index) in section.streams" :key="index" class="media-info-dialog__stream">
										<div>
											<strong>{{ stream.language || stream.label || `${t('components.media-info.track')} ${index + 1}` }}{{ stream.languageCode ? ` (${stream.languageCode})` : '' }}</strong>
											<div v-if="stream.language && stream.label">
												{{ stream.label }}
											</div>
										</div>
										<div class="media-info-dialog__specs">
											<template v-if="section.type === StreamType.Audio && stream.codec && stream.format && stream.codec.toLowerCase() !== stream.format.toLowerCase()">
												<span>{{ t('components.media-info.codec') }}: {{ stream.codec }}</span>
												<span>{{ t('components.media-info.format') }}: {{ stream.format }}</span>
											</template>
											<span v-else-if="stream.format || stream.codec">{{ stream.format || stream.codec }}</span>
											<span v-if="stream.channelLayout || stream.channels">{{ stream.channelLayout || `${stream.channels} ${t('components.media-info.channels')}` }}</span>
											<span v-if="stream.bitrateKbps">{{ formatRate(stream.bitrateKbps) }}</span>
											<span v-if="stream.profile">{{ stream.profile }}</span>
											<span v-if="stream.sampleRateHz">{{ formatFrequency(stream.sampleRateHz) }}</span>
											<span v-if="stream.bitDepth">{{ stream.bitDepth }}-bit</span>
										</div>
										<div class="media-info-dialog__flags">
											<QGlowChip v-if="stream.isDefault" :value="t('components.media-info.default-track')" />
											<QGlowChip v-if="stream.isSelected" color="positive" :value="t('components.media-info.selected-track')" />
											<QGlowChip v-if="stream.original" :value="t('components.media-info.original')" />
											<QGlowChip v-if="stream.dub" :value="t('components.media-info.dub')" />
											<QGlowChip v-if="stream.forced" :value="t('components.media-info.forced')" />
											<QGlowChip v-if="stream.hearingImpaired" :value="t('components.media-info.sdh')" />
											<QGlowChip v-if="stream.closedCaptions" :value="t('components.media-info.closed-captions')" />
											<QGlowChip v-if="stream.visualImpaired" :value="t('components.media-info.audio-description')" />
											<QGlowChip v-if="stream.isExternal === true" :value="t('components.media-info.external')" />
											<QGlowChip v-else-if="stream.isExternal === false" :value="t('components.media-info.embedded')" />
										</div>
									</div>
								</section>
							</template>
						</div>
						<div v-if="loading" role="status">
							{{ t('components.media-info.loading') }}
						</div>
						<div v-else-if="failed" role="status">
							{{ t('components.media-info.stored-only') }}
						</div>
						<div v-else-if="!parts.length" role="status">
							{{ t('components.media-info.no-file-data') }}
						</div>
					</section>
				</div>
			</div>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { useMediaStore, useDialogStore } from '@store';
import type { PlexMediaDTO, PlexMediaDataDTO, PlexMediaFileInfoDTO, PlexMediaStreamDTO } from '@dto';
import { PlexMediaType, StreamType, VideoQuality } from '@dto';
import { translateVideoQuality } from '@composables';
import { DialogType } from '@enums';
import { get, set } from '@vueuse/core';

const props = defineProps<{ item: PlexMediaDTO; fileId?: number }>();
const emit = defineEmits<{ (e: 'close'): void }>();
const mediaStore = useMediaStore();
const dialogStore = useDialogStore();
const telemetry = useTelemetry();
const { t } = useI18n();
const loading = shallowRef(true);
const failed = shallowRef(false);
const liveFiles = shallowRef<PlexMediaFileInfoDTO[]>([]);
const clickedFile = computed(() => props.item.mediaData.find((file) => file.id === props.fileId));
const tabId = useId();
const versions = computed(() => [...new Set(props.item.mediaData.map((file) => file.plexApiMediaId))].map((value, index) => {
	const file = props.item.mediaData.find((part) => part.plexApiMediaId === value)!;
	const quality = file.videoQuality !== VideoQuality.None && file.videoQuality !== VideoQuality.Unknown
		? translateVideoQuality(file.videoQuality)
		: file.container || file.audioCodec;
	return { value, fileName: file.fileName, label: [t('components.media-info.version', { number: index + 1 }), quality].filter(Boolean).join(' · ') };
}));
const selectedMediaId = ref<number>();
watch([() => props.item, () => props.fileId], () => {
	set(selectedMediaId, get(clickedFile)?.plexApiMediaId ?? get(versions)[0]?.value);
}, { immediate: true });
const fileName = computed(() => {
	const clicked = get(clickedFile);
	return clicked && clicked.plexApiMediaId === get(selectedMediaId) ? clicked.fileName : get(parts)[0]?.fileName;
});
const streamSections = computed(() => [
	{ type: StreamType.Audio, label: t('components.media-info.audio') },
	{ type: StreamType.Subtitle, label: t('components.media-info.subtitles') },
	{ type: StreamType.Lyrics, label: t('components.media-info.lyrics') },
]);
const parts = computed(() => props.item.mediaData.filter((file) => file.plexApiMediaId === get(selectedMediaId)).map((file) => {
	const live = get(liveFiles).find((info) => info.plexApiMediaId === file.plexApiMediaId && info.plexApiPartId === file.plexApiPartId);
	const streams: PlexMediaStreamDTO[] = live?.streams.length ? live.streams : file.streams ?? [];
	const grouped = Object.groupBy(streams, (stream) => stream.streamType);
	const video = grouped[StreamType.Video] ?? [];
	const audio = grouped[StreamType.Audio] ?? [];
	const audioFormat = [
		!audio.some((s) => s.codec || s.format) && file.audioCodec,
		!audio.some((s) => s.profile) && file.audioProfile,
		!audio.some((s) => s.channelLayout || s.channels) && (file.audioChannelLayout || (file.audioChannels && `${file.audioChannels} ${t('components.media-info.channels')}`)),
		!audio.some((s) => s.bitrateKbps) && file.audioBitrateKbps && formatRate(file.audioBitrateKbps),
	].filter(Boolean).join(' · ');
	const audioBitDepth = audio.some((s) => s.bitDepth) ? null : file.audioBitDepth;
	const audioSampleRateHz = audio.some((s) => s.sampleRateHz) ? null : file.audioSampleRateHz;
	const part = { ...file, ...live, partIndex: live?.partIndex ?? file.partIndex };
	const music = props.item.type === PlexMediaType.MusicTrack;
	return {
		...part,
		audioFormat,
		audioBitDepth,
		audioSampleRateHz,
		videoFacts: music ? [] : videoFacts(part, video),
		videoStreams: music ? [] : video,
		sections: get(streamSections).map((section) => ({
			...section,
			hasAudioFacts: section.type === StreamType.Audio && Boolean(audioFormat || audioBitDepth || audioSampleRateHz),
			streams: (grouped[section.type] ?? []).map((stream) => ({ ...stream, label: streamLabel(stream) })),
		})),
	};
}).sort((a, b) => (a.partIndex ?? Infinity) - (b.partIndex ?? Infinity) || a.id - b.id));
function reportStreams(outcome: 'live' | 'empty' | 'failed'): void {
	const streams = new Set<StreamType>();
	for (const part of get(parts)) {
		if (part.videoStreams.length) streams.add(StreamType.Video);
		for (const section of part.sections) {
			if (section.streams.length) streams.add(section.type);
		}
	}
	telemetry.mediaStreamsLoaded(props.item, outcome, streams, get(versions).length > 1);
}
function yesNo(value: boolean): string {
	return value ? t('components.media-info.yes') : t('components.media-info.no');
}
function formatLevel(level: number, codec?: string | null): string {
	if (level >= 10 && codec === 'h264') return (level / 10).toFixed(1);
	if (level >= 30 && level % 3 === 0 && codec === 'hevc') return (level / 30).toFixed(1);
	return String(level);
}
function formatRate(value: number): string {
	return value >= 1000 ? `${(value / 1000).toFixed(1)} Mbps` : `${value} kbps`;
}
function formatFrequency(value: number): string {
	return value >= 1000 ? `${(value / 1000).toFixed(1)} kHz` : `${value} Hz`;
}
function streamLabel(stream: PlexMediaStreamDTO): string {
	if (!stream.title) return '';
	const facts = [stream.language, stream.languageCode, stream.format, stream.codec, stream.profile, stream.channelLayout,
		stream.sampleRateHz && `${stream.sampleRateHz / 1000} kHz`, stream.bitrateKbps && `${stream.bitrateKbps} kbps`,
		stream.hearingImpaired && 'SDH', stream.closedCaptions && 'CC', stream.forced && 'Forced',
		stream.visualImpaired && 'Audio Description', stream.codec === 'eac3' && 'Dolby Digital Plus',
	];
	return stream.title.split(' / ').map((value) => value.trim()).filter((value) =>
		!facts.some((fact) => typeof fact === 'string' && fact.toLowerCase() === value.toLowerCase()),
	).join(' / ');
}
function videoFacts(part: PlexMediaDataDTO & Partial<Omit<PlexMediaFileInfoDTO, 'partIndex' | 'streams'>>, video: PlexMediaStreamDTO[]): Array<{ label: string; value: string }> {
	const facts: Array<{ label: string; value: string }> = [];
	if (part.videoQuality !== VideoQuality.None && part.videoQuality !== VideoQuality.Unknown)
		facts.push({ label: t('components.media-details-summary.resolutions'), value: translateVideoQuality(part.videoQuality) });
	if (part.width && part.height && !video.some((s) => s.width && s.height)) facts.push({ label: t('components.media-info.dimensions'), value: `${part.width} × ${part.height}` });
	if (part.videoCodec && !video.some((s) => s.codec || s.format)) facts.push({ label: t('components.media-info.codec'), value: part.videoCodec });
	if (part.videoProfile && !video.some((s) => s.profile)) facts.push({ label: t('components.media-info.profile'), value: part.videoProfile });
	if (part.videoFrameRate && !video.some((s) => s.frameRate)) facts.push({ label: t('components.media-info.frame-rate'), value: part.videoFrameRate });
	if (part.aspectRatio) facts.push({ label: t('components.media-info.aspect-ratio'), value: String(Number(part.aspectRatio.toFixed(2))) });
	return facts;
}

onMounted(() => dialogStore.openDialog(DialogType.MediaInfoDialog));

watch([() => props.item.id, () => props.item.type], ([id, type], _previous, onCleanup) => {
	telemetry.mediaDetailOpened(props.item, 'files');
	set(liveFiles, []);
	set(loading, true);
	set(failed, false);
	const subscription = mediaStore.getMediaFileInfo(id, type).subscribe({
		next: (files) => {
			set(liveFiles, files);
			set(loading, false);
			reportStreams(files.length ? 'live' : 'empty');
		},
		error: () => {
			set(failed, true);
			reportStreams('failed');
			set(loading, false);
		},
	});
	onCleanup(() => subscription.unsubscribe());
}, { immediate: true });
</script>

<style lang="scss" scoped>
@use '@/assets/scss/variables.scss' as *;

.media-info-dialog {
	display: flex;
	flex-direction: column;
	width: 100%;
	max-width: 100%;
	overflow-wrap: anywhere;

	&__title { contain: inline-size; padding-inline-end: 2.75rem; line-height: 1.35; }
	&__section h3 { font-size: 1.05rem; font-weight: 600; line-height: 1.5; margin: 1rem 0 0.375rem; }
	&:has(.media-info-dialog__layout) { height: 100%; }
	&__layout {
		display: grid;
		grid-template-columns: minmax(13rem, 23%) minmax(0, 1fr);
		grid-template-rows: minmax(0, 1fr);
		gap: 1rem;
		min-height: 0;
		flex: 1;
	}
	&__layout &__details { overflow: auto; padding-inline-end: 0.5rem; }
	&__versions {
		min-height: 0;
		border-inline-end: 1px solid $separator-dark-color;
		.q-tab--active { background: color-mix(in srgb, var(--q-primary) 14%, transparent); }
	}
	&__version {
		width: 100%;
		padding: 0.5rem 0.25rem;
		text-align: start;
		white-space: normal;
		line-height: 1.4;
		span { display: block; opacity: 0.85; }
	}
	&__part { padding-block: 0.75rem; }
	&__part + &__part { border-top: 1px solid $separator-dark-color; }
	&__section:first-child, &__section:first-child h3 { margin-top: 0; }
	&__file-name-fact { grid-column: 1 / -1; }
	&__facts { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 0.625rem 1rem; margin-top: 0.625rem; }
	&__facts:empty { display: none; }
	&__facts dl { margin: 0; min-width: 0; }
	&__facts dt { opacity: 0.8; font-size: 0.8125rem; }
	&__facts dd { margin: 0; overflow-wrap: anywhere; }
	&__section { margin-top: 1rem; }
	&__stream { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 2fr) minmax(0, 1.7fr); align-items: center; gap: 0.5rem 1rem; padding: 0.625rem 0; border-top: 1px solid rgb(255 255 255 / 16%); }
	&__specs, &__flags { display: flex; flex-wrap: wrap; gap: 0.375rem 0.75rem; font-variant-numeric: tabular-nums; }
	&__flags { justify-content: flex-end; gap: 0.375rem; }
	&__flags :deep(.q-chip__content) { white-space: normal; }
	@media (max-width: 800px) {
		&__layout {
			grid-template-columns: minmax(0, 1fr);
			grid-template-rows: fit-content(30%) minmax(0, 1fr);
			gap: 0.5rem;
		}
		&__versions { border-inline-end: 0; border-bottom: 1px solid $separator-dark-color; }
		&__version span { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
		&__facts { grid-template-columns: repeat(2, minmax(0, 1fr)); }
		&__stream { grid-template-columns: minmax(0, 1fr); gap: 0.25rem; }
		&__flags { justify-content: flex-start; }
		&__flags:empty, &__specs:empty { display: none; }
	}
}
</style>
