<template>
	<div
		v-if="!dialogOnly"
		class="row items-center q-gutter-sm"
		data-cy="server-download-schedule">
		<QToggle
			size="lg"
			:model-value="draft.enabled"
			:aria-label="t('components.server-download-schedule.title')"
			:disable="saving"
			data-cy="server-download-schedule-enabled"
			@update:model-value="onUseCustomChanged" />
		<QBtn
			flat
			no-caps
			icon="mdi-calendar-edit"
			:label="t('components.server-download-schedule.edit-schedule')"
			:disable="saving"
			data-cy="server-download-schedule-edit"
			@click="openEditor" />
		<QIcon
			v-if="draft.enabled && showFallbackWarning"
			name="mdi-alert-outline"
			color="warning"
			size="sm"
			role="img"
			:aria-label="fallbackWarningMessage"
			data-cy="server-download-schedule-warning">
			<QTooltip>{{ fallbackWarningMessage }}</QTooltip>
		</QIcon>
		<QAlert
			v-if="saveFailed"
			type="error"
			role="alert"
			data-cy="server-download-schedule-save-error">
			<div class="row items-center justify-between q-gutter-sm">
				<span>{{ t('components.download-schedule.save-error') }}</span>
				<QBtn
					flat
					dense
					no-caps
					color="white"
					icon="mdi-refresh"
					:label="t('components.download-schedule.retry')"
					:disable="saving"
					data-cy="server-download-schedule-retry"
					@click="retryFailedSave" />
			</div>
		</QAlert>
	</div>

	<QCardDialog
		:name="DialogType.ServerDownloadScheduleDialog"
		:id="plexServer.id"
		persistent
		full-height
		width="1400px"
		aria-labelledby="server-schedule-editor-title"
		cy="server-download-schedule-dialog"
		@closed="emit('closed')">
		<template #title>
			<div class="row items-center no-wrap full-width">
				<h2
					id="server-schedule-editor-title"
					class="col text-h6 text-left q-ma-none">
					{{ t('components.server-download-schedule.edit-dialog-title', { serverName: serverStore.getServerName(plexServer.id) }) }}
				</h2>
				<QBtn
					flat
					round
					dense
					icon="mdi-close"
					:aria-label="t('general.commands.close')"
					:disable="saving"
					data-cy="server-download-schedule-dialog-close"
					@click="dialogStore.closeDialog(DialogType.ServerDownloadScheduleDialog, plexServer.id)" />
			</div>
		</template>
		<template #default>
			<div class="q-py-sm">
				<div class="row items-center justify-between q-gutter-sm">
					<QToggle
						:model-value="draft.enabled"
						:label="t('components.download-schedule.enabled')"
						:disable="saving"
						data-cy="server-download-schedule-dialog-enabled"
						@update:model-value="onUseCustomChanged" />
					<QToggle
						:model-value="draft.useReaparrTime"
						:label="reaparrToggleLabel"
						:disable="saving"
						data-cy="server-download-schedule-use-reaparr-time"
						@update:model-value="onReaparrTimeChanged" />
				</div>

				<QAlert
					v-if="showFallbackWarning"
					type="warning"
					role="alert"
					class="q-mt-sm"
					data-cy="server-download-schedule-dialog-fallback">
					{{ fallbackWarningMessage }}
				</QAlert>

				<QAlert
					v-if="saveFailed"
					type="error"
					role="alert"
					class="q-mt-sm"
					data-cy="server-download-schedule-dialog-save-error">
					<div class="row items-center justify-between q-gutter-sm">
						<span>{{ t('components.download-schedule.save-error') }}</span>
						<QBtn
							flat
							dense
							no-caps
							color="white"
							icon="mdi-refresh"
							:label="t('components.download-schedule.retry')"
							:disable="saving"
							data-cy="server-download-schedule-dialog-retry"
							@click="retryFailedSave" />
					</div>
				</QAlert>

				<div
					class="q-mt-md"
					data-cy="server-download-schedule-grid">
					<DownloadScheduleEditor
						:key="editorKey"
						:reset-dialog-id="plexServer.id"
						:days="draft.days"
						:time-zone="gridTimeZone"
						:saving="saving"
						:saved="saved"
						:disabled="saving"
						@apply="onApplySchedule"
						@reset="persistSchedule({ ...draft, days: {} }, true)" />
				</div>
			</div>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { catchError, finalize, of } from 'rxjs';
import type { DownloadScheduleDays } from '@composables/download-schedule';
import type { PlexServerDTO, ServerDownloadSchedule } from '@dto';
import { DialogType } from '@enums';
import { useDialogStore, useServerStore, useSettingsStore } from '@store';

const props = defineProps<{
	plexServer: PlexServerDTO;
	dialogOnly?: boolean;
}>();

const emit = defineEmits<{
	saved: [];
	closed: [];
}>();

const dialogStore = useDialogStore();
const settingsStore = useSettingsStore();
const serverStore = useServerStore();
const { t } = useI18n();
const telemetry = useTelemetry();

function isKnownTimeZone(value: string | null | undefined): value is string {
	if (!value) return false;
	try {
		new Intl.DateTimeFormat('en-US', { timeZone: value }).format();
		return true;
	} catch {
		return false;
	}
}

const emptySchedule: ServerDownloadSchedule = { enabled: false, useReaparrTime: false, days: {} };
const storedSchedule = computed(() => settingsStore.getServerSettings(props.plexServer.machineIdentifier)?.downloadSchedule ?? null);
const confirmed = shallowRef(get(storedSchedule));
watch(storedSchedule, (schedule) => set(confirmed, schedule));
const draft = computed(() => get(confirmed) ?? emptySchedule);
const saving = ref(false);
const saved = ref(false);
const editorKey = ref(0);
const failedSave = shallowRef<{ schedule: ServerDownloadSchedule; reset: boolean }>();
const saveFailed = computed(() => get(failedSave) !== undefined);
const locationRequested = ref(false);
const locationLoading = ref(false);
const detectedTimeZone = ref<string | null>(null);

const now = useDownloadScheduleClock();
const reaparrTimeZone = computed(() => formatDownloadScheduleTimeZone(settingsStore.dateTimeSettings.timeZone || 'UTC', get(now)));
const locationMasked = computed(() => settingsStore.shouldMaskServerNames);
const maskedServerClock = computed(() => {
	const status = props.plexServer.downloadScheduleStatus;
	return get(locationMasked) && !(get(draft).enabled && status?.isCustom && status.usesFallbackTimeZone);
});
const effectiveServerTimeZone = computed(() => {
	if (get(maskedServerClock)) return t('components.server-download-schedule.masked-clock');
	const zone = get(locationMasked) ? null : get(detectedTimeZone);
	return zone ? formatDownloadScheduleTimeZone(zone, get(now)) : get(reaparrTimeZone);
});
const gridTimeZone = computed(() => get(draft).useReaparrTime ? get(reaparrTimeZone) : get(effectiveServerTimeZone));
const showFallbackWarning = computed(() => !get(draft).useReaparrTime && !get(locationLoading) && (get(locationMasked) || !get(detectedTimeZone)));
const fallbackWarningMessage = computed(() => get(maskedServerClock)
	? t('components.server-download-schedule.fallback-warning-masked', { timezone: get(reaparrTimeZone) })
	: t('components.server-download-schedule.fallback-warning', { timezone: get(reaparrTimeZone) }));
const reaparrToggleLabel = computed(() => t('components.server-download-schedule.reaparr-time-toggle', {
	reaparrTimeZone: get(reaparrTimeZone),
	serverTimeZone: get(effectiveServerTimeZone),
}));

onMounted(() => {
	if (props.dialogOnly) openEditor();
	else if (get(draft).enabled && !get(draft).useReaparrTime) ensureLocationDetected();
});

function ensureLocationDetected(): void {
	if (get(locationRequested) || get(locationMasked)) return;
	set(locationRequested, true);
	set(locationLoading, true);
	useSubscription(serverStore.getServerLocation(props.plexServer.id).pipe(
		catchError(() => of(null)),
		finalize(() => set(locationLoading, false)),
	).subscribe((result) => {
		const zone = result?.isSuccess ? result.value?.timeZone : null;
		set(detectedTimeZone, isKnownTimeZone(zone) ? zone : null);
		if (zone && props.plexServer.downloadScheduleStatus?.usesFallbackTimeZone) {
			useSubscription(serverStore.refreshPlexServer(props.plexServer.id).subscribe());
		}
	}));
}

function persistSchedule(schedule: ServerDownloadSchedule, reset = false): void {
	if (get(saving)) return;
	set(saving, true);
	set(saved, false);
	set(failedSave, undefined);
	const previous = get(confirmed) ?? emptySchedule;
	useSubscription(settingsStore.saveServerDownloadSchedule(props.plexServer.machineIdentifier, schedule).pipe(
		finalize(() => set(saving, false)),
	).subscribe((success) => {
		if (!success) {
			set(failedSave, { schedule, reset });
			return;
		}
		const action = reset ? 'reset' : previous.enabled !== schedule.enabled ? 'toggle' : previous.useReaparrTime !== schedule.useReaparrTime ? 'clock' : 'apply';
		telemetry.downloadScheduleSaved('server', props.dialogOnly ? 'downloads' : 'server_dialog', schedule, action);
		set(confirmed, schedule);
		set(saved, true);
		if (reset) set(editorKey, get(editorKey) + 1);
		emit('saved');
	}));
}

function retryFailedSave(): void {
	const failed = get(failedSave);
	if (failed) persistSchedule(failed.schedule, failed.reset);
}

function openEditor(): void {
	set(saved, false);
	if (!get(draft).useReaparrTime) ensureLocationDetected();
	dialogStore.openDialog(DialogType.ServerDownloadScheduleDialog, props.plexServer.id);
}

function onUseCustomChanged(enabled: boolean): void {
	if (enabled && !get(draft).useReaparrTime) ensureLocationDetected();
	persistSchedule({ ...get(draft), enabled });
}

function onApplySchedule(days: DownloadScheduleDays): void {
	persistSchedule({ ...get(draft), days });
}

function onReaparrTimeChanged(useReaparrTime: boolean): void {
	if (!useReaparrTime) ensureLocationDetected();
	persistSchedule({ ...get(draft), useReaparrTime });
}
</script>
