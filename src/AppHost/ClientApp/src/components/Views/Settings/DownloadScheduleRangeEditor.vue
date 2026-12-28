<template>
	<div
		class="background-md rounded-borders q-pa-md"
		data-cy="schedule-range-editor">
		<div class="row q-col-gutter-md">
			<div class="col-12 col-sm-6">
				<QSelect
					:model-value="range.days"
					:options="days.map((label, value) => ({ label, value }))"
					:label="t('components.download-schedule.days')"
					:dense="false"
					multiple
					emit-value
					map-options
					data-cy="schedule-days"
					@update:model-value="emit('change', { ...range, days: $event })">
					<template #selected>
						<span class="ellipsis" :title="selectedDays">{{ selectedDays }}</span>
					</template>
				</QSelect>
			</div>
			<div class="col-6 col-sm-3">
				<QSelect
					:model-value="range.from"
					:options="times.slice(0, 48)"
					:label="t('components.download-schedule.from')"
					:dense="false"
					emit-value
					map-options
					data-cy="schedule-from"
					@update:model-value="emit('change', { ...range, from: $event })" />
			</div>
			<div class="col-6 col-sm-3">
				<QSelect
					:model-value="range.until"
					:options="times"
					:label="t('components.download-schedule.until-exclusive')"
					:dense="false"
					emit-value
					map-options
					data-cy="schedule-until"
					@update:model-value="emit('change', { ...range, until: $event })" />
			</div>
		</div>
		<div class="row items-center q-gutter-md q-mt-sm">
			<QRadio
				:model-value="mode"
				val="paused"
				color="negative"
				:label="t('components.download-schedule.paused')"
				data-cy="schedule-pause-mode"
				@update:model-value="changeMode('paused')" />
			<QRadio
				:model-value="mode"
				val="unlimited"
				:label="t('components.download-schedule.unlimited')"
				data-cy="schedule-unlimited-mode"
				@update:model-value="changeMode('unlimited')" />
			<QRadio
				:model-value="mode"
				val="limited"
				:label="t('components.download-schedule.limited')"
				data-cy="schedule-limit-mode"
				@update:model-value="changeMode('limited')" />
			<QGlowContainer
				v-if="mode === 'limited'"
				ref="limitGlow"
				data-cy="schedule-limit-input">
				<QInput
					:model-value="limit"
					type="number"
					min="0"
					:suffix="limit === null ? undefined : 'kB/s'"
					:aria-label="`${t('components.download-schedule.limit')} (kB/s)`"
					placeholder="0 kB/s"
					@update:model-value="onLimitInput"
					@focusout="flushSpeed"
					@keydown="onLimitKeyDown" />
			</QGlowContainer>
			<span
				v-if="mode === 'limited' && !limit"
				class="text-caption"
				data-cy="schedule-speed-required">
				{{ t('components.download-schedule.speed-required') }}
			</span>
			<span
				class="col text-right text-caption"
				role="status"
				data-cy="schedule-save-status">
				<template v-if="saving || (isPending && range.days.length && range.from !== range.until)">
					{{ t('components.download-schedule.saving') }}
				</template>
				<template v-else-if="saved && (!range.days.length || (previewLimit !== undefined && range.from !== range.until))">
					{{ t('components.download-schedule.saved') }}
				</template>
			</span>
		</div>
		<p
			v-if="range.days.length && range.from === range.until"
			class="text-negative q-mt-sm"
			role="alert"
			data-cy="schedule-invalid-range">
			{{ t('components.download-schedule.equal-times-invalid') }}
		</p>
		<p
			v-else-if="mode === 'limited' && limit && previewLimit === undefined"
			class="text-negative q-mt-sm"
			role="alert">
			{{ t('components.download-schedule.positive-integer-error') }}
		</p>
	</div>
</template>

<script setup lang="ts">
import { get, set, useTimeoutFn } from '@vueuse/core';
import { triggerBoxHighlight } from '@composables/animations';
import { showErrorNotification } from '@composables/notification';
import {
	DOWNLOAD_SCHEDULE_PAUSE,
	isDownloadScheduleLimit,
	type DownloadScheduleRange,
} from '@composables/download-schedule';

type Mode = 'limited' | 'unlimited' | 'paused';

const props = defineProps<{
	range: DownloadScheduleRange;
	days: string[];
	timeFormat: string;
	locale: string;
	saving: boolean;
	saved?: boolean;
}>();
const emit = defineEmits<{
	change: [range: DownloadScheduleRange];
	apply: [limit: number | null];
	preview: [limit: number | null | undefined];
}>();

const mode = ref<Mode>('paused');
const limit = ref<number | null>(null);
const limitGlow = useTemplateRef('limitGlow');
let lastSpeed: number | null = null;

const { t } = useI18n();
const times = useDownloadScheduleTimes(() => props.timeFormat, () => props.locale);
const selectedDays = computed(() => props.range.days.map((day) => props.days[day]).join(', '));

const previewLimit = computed(() => {
	if (get(mode) === 'paused') return DOWNLOAD_SCHEDULE_PAUSE;
	if (get(mode) === 'unlimited') return null;
	const value = get(limit);
	return value !== null && value > 0 && isDownloadScheduleLimit(value) ? value : undefined;
});
watch(previewLimit, (value) => emit('preview', value), { immediate: true, flush: 'sync' });
const { start, stop, isPending } = useTimeoutFn(applySpeed, 400, { immediate: false });
onBeforeUnmount(flushSpeed);

function promptForLimit() {
	showErrorNotification(t('components.download-schedule.speed-required'), 5000);
	// Switching back to Limited mounts the field on the next render.
	nextTick(() => {
		const glow = get(limitGlow);
		if (glow) triggerBoxHighlight(glow.$el);
	});
}

function resetMode() {
	stop();
	// Switch the tool without repainting the preset we just applied.
	set(mode, 'paused');
}

defineExpose({ promptForLimit, resetMode });

function changeMode(next: Mode) {
	stop();
	if (next === 'limited') set(limit, lastSpeed);
	set(mode, next);
	const value = get(previewLimit);
	if (value !== undefined) emit('apply', value);
	else if (props.range.days.length && props.range.from !== props.range.until) promptForLimit();
}

function onLimitInput(value: number | string | null) {
	const speed = value === '' || value === null ? null : Number(value);
	if (speed === get(limit)) return;
	set(limit, speed);
	if (get(previewLimit) === undefined) stop();
	else start();
}

function onLimitKeyDown(event: KeyboardEvent) {
	if (event.key === 'Enter' && get(previewLimit) === undefined) {
		if (!event.repeat) promptForLimit();
		return;
	}
	if (event.key === 'Enter' || event.key === 'Escape') flushSpeed();
}

function flushSpeed() {
	if (!get(isPending)) return;
	stop();
	applySpeed();
}

function applySpeed() {
	const speed = get(previewLimit);
	if (typeof speed !== 'number' || speed <= 0) return;
	lastSpeed = speed;
	emit('apply', speed);
}
</script>
