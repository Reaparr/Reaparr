<template>
	<div
		data-cy="download-schedule-editor"
		@keydown.esc.stop="clearSelection">
		<DownloadScheduleRangeEditor
			ref="rangeEditor"
			:inert="blocked"
			:range="activeRange"
			:days="dayLabels"
			:time-format="settingsStore.dateTimeSettings.timeFormat"
			:locale="locale"
			:saving="saving"
			:saved="saved"
			@change="resizeSelection"
			@preview="previewLimit = $event"
			@apply="applySelection" />
		<DownloadScheduleGrid
			class="q-mt-md"
			:disabled="blocked"
			:limits="currentLimits"
			:change-points="pendingLimits ? undefined : days"
			:selection="selection"
			:preview-limit="dragRange ? previewLimit : undefined"
			:days="dayLabels"
			:label="t('components.download-schedule.grid-label')"
			:unlimited-label="t('components.download-schedule.unlimited')"
			:pause-label="t('components.download-schedule.pause')"
			:locale="locale"
			:time-format="settingsStore.dateTimeSettings.timeFormat"
			:time-zone="timeZone"
			@select="dragRange = $event"
			@cancel="dragRange = undefined"
			@paint="paintRange(dragRange, $event)" />
		<div
			class="row items-center q-gutter-sm q-mt-sm"
			role="group"
			:aria-label="t('components.download-schedule.presets')"
			data-cy="schedule-presets">
			<strong>{{ t('components.download-schedule.presets') }}</strong>
			<QBtn
				flat
				dense
				no-caps
				icon="mdi-calendar-week"
				:label="t('components.download-schedule.weekday-work-hours')"
				:disable="blocked"
				data-cy="schedule-weekday-work-hours"
				@click="applyPreset(weekdayHours)" />
			<QBtn
				flat
				dense
				no-caps
				icon="mdi-weather-night"
				:label="t('components.download-schedule.night-only')"
				:disable="blocked"
				data-cy="schedule-night-only"
				@click="applyPreset(nightHours)" />
			<QBtn
				flat
				dense
				no-caps
				icon="mdi-restore"
				:label="t('components.download-schedule.reset')"
				:disable="disabled"
				data-cy="schedule-reset"
				@click="dialogStore.openDialog(DialogType.ResetDownloadScheduleConfirmationDialog, resetDialogId)" />
		</div>
		<ConfirmationDialog
			:id="resetDialogId"
			:name="DialogType.ResetDownloadScheduleConfirmationDialog"
			:title="t('components.download-schedule.reset-title')"
			:text="t('components.download-schedule.reset-text')"
			:confirm-label="t('components.download-schedule.reset')"
			@confirm="resetSchedule" />
	</div>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { isEqual } from 'lodash-es';
import {
	decodeDownloadScheduleDays,
	encodeDownloadScheduleDays,
	getDownloadScheduleSlots,
	type DownloadScheduleDays,
	type DownloadScheduleRange,
} from '@composables/download-schedule';
import { DialogType } from '@enums';
import { useDialogStore, useSettingsStore } from '@store';

const props = withDefaults(defineProps<{
	days: DownloadScheduleDays;
	timeZone: string;
	resetDialogId?: number;
	saving: boolean;
	saved?: boolean;
	disabled?: boolean;
}>(), {
	disabled: false,
	// Dialog ID 0 receives every reset, including a server dialog opened over Advanced.
	resetDialogId: -1,
});
const emit = defineEmits<{ apply: [days: DownloadScheduleDays]; reset: [] }>();

const weekdayHours: DownloadScheduleRange = { days: [0, 1, 2, 3, 4], from: 18, until: 36 };
const nightHours: DownloadScheduleRange = { days: [0, 1, 2, 3, 4, 5, 6], from: 2, until: 12 };
const rangeEditor = useTemplateRef('rangeEditor');
const dragRange = shallowRef<DownloadScheduleRange>();
const range = ref<DownloadScheduleRange>({ days: [], from: 18, until: 36 });
const previewLimit = ref<number | null>();
const settingsStore = useSettingsStore();
const dialogStore = useDialogStore();
const { t, locale } = useI18n();

const activeRange = computed(() => get(previewLimit) === undefined ? get(range) : get(dragRange) ?? get(range));
const selection = computed(() => getDownloadScheduleSlots(get(activeRange)));
const limits = computed(() => decodeDownloadScheduleDays(props.days));
const pendingLimits = shallowRef<(number | null)[]>();
const currentLimits = computed(() => get(pendingLimits) ?? get(limits));
const blocked = computed(() => props.disabled && !get(pendingLimits));
const originalSlots = new Map<number, number | null>();
let queuedPaint = false;
const dayLabels = computed(() => [
	t('components.download-schedule.monday'), t('components.download-schedule.tuesday'), t('components.download-schedule.wednesday'),
	t('components.download-schedule.thursday'), t('components.download-schedule.friday'), t('components.download-schedule.saturday'), t('components.download-schedule.sunday'),
]);

// Keep painting on the submitted week while a save is in flight. Send only the latest combined week next.
watch([() => props.disabled, () => props.days], ([busy]) => {
	if (busy) return;
	const pending = get(pendingLimits);
	if (queuedPaint && pending) {
		queuedPaint = false;
		emit('apply', encodeDownloadScheduleDays(pending));
	} else {
		set(pendingLimits, undefined);
	}
});

function resetSchedule() {
	dialogStore.closeDialog(DialogType.ResetDownloadScheduleConfirmationDialog, props.resetDialogId);
	if (!props.disabled) emit('reset');
}

function clearSelection() {
	originalSlots.clear();
	set(dragRange, undefined);
	set(range, { ...get(range), days: [] });
}

function applyPreset(preset: DownloadScheduleRange) {
	if (paintRange(preset)) get(rangeEditor)?.resetMode();
}

function paintRange(next: DownloadScheduleRange | undefined, extend = false) {
	set(dragRange, undefined);
	if (!next) return false;
	if (get(previewLimit) === undefined) {
		get(rangeEditor)?.promptForLimit();
		return false;
	}
	if (!extend) originalSlots.clear();
	resizeSelection(next);
	return true;
}

function resizeSelection(next: DownloadScheduleRange) {
	set(range, next);
	const value = get(previewLimit);
	if (value !== undefined) applySelection(value);
}

function applySelection(limit: number | null) {
	if (get(blocked) || get(dragRange)) return;
	const slots = get(selection);
	if (!slots.length && (get(range).days.length || !originalSlots.size)) return;
	const updatedLimits = [...get(currentLimits)];
	// Restore only the previous footprint before resizing. A new box starts with a fresh snapshot.
	for (const [slot, original] of originalSlots) updatedLimits[slot] = original;
	originalSlots.clear();
	for (const slot of slots) {
		originalSlots.set(slot, updatedLimits[slot]!);
		updatedLimits[slot] = limit;
	}
	saveLimits(updatedLimits);
}

function saveLimits(updatedLimits: (number | null)[]) {
	if (isEqual(get(currentLimits), updatedLimits)) return;
	set(pendingLimits, updatedLimits);
	if (props.disabled) queuedPaint = true;
	else emit('apply', encodeDownloadScheduleDays(updatedLimits));
}
</script>
