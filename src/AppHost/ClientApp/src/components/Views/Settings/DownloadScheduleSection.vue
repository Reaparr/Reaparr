<template>
	<QSection
		:header="t('components.download-schedule.title')"
		:help="helpText"
		role="region"
		:aria-label="t('components.download-schedule.title')"
		data-cy="download-schedule-section">
		<div class="row items-center justify-between q-mb-md">
			<QToggle
				:model-value="policy.enabled"
				:label="t('components.download-schedule.enabled')"
				:disable="isSaving"
				:aria-busy="saveState === 'toggle'"
				data-cy="schedule-enable"
				@update:model-value="onScheduleEnabledChanged">
				<QSpinner
					v-if="saveState === 'toggle'"
					class="q-ml-sm"
					aria-hidden="true" />
			</QToggle>
		</div>
		<QBanner
			v-if="failedSave"
			inline-actions
			class="bg-negative text-white q-mb-md"
			role="alert"
			data-cy="schedule-save-error">
			{{ t('components.download-schedule.save-error') }}
			<template #action>
				<QBtn
					flat
					no-caps
					icon="mdi-refresh"
					:label="t('components.download-schedule.retry')"
					data-cy="schedule-retry"
					@click="saveRequests.next(failedSave)" />
			</template>
		</QBanner>
		<DownloadScheduleEditor
			:key="editorKey"
			:days="policy.days"
			:time-zone="timeZone"
			:saving="isSaving"
			:saved="saveState === 'saved'"
			:disabled="isSaving"
			@apply="applySelection"
			@reset="resetSchedule" />
	</QSection>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { Subject } from 'rxjs';
import { exhaustMap, tap } from 'rxjs/operators';
import { useSettingsStore, useServerStore } from '@store';
import type { DownloadScheduleDTO } from '@dto';
import type { DownloadScheduleDays } from '@composables/download-schedule';

type ScheduleSave = { policy: DownloadScheduleDTO; action: 'toggle' | 'apply' | 'reset' };

const props = defineProps<{ entryPoint?: 'settings' | 'downloads' }>();
const saveRequests = new Subject<ScheduleSave>();
const failedSave = shallowRef<ScheduleSave>();
const saveState = ref<'idle' | ScheduleSave['action'] | 'saved'>('idle');
const editorKey = ref(0);

const settingsStore = useSettingsStore();
const serverStore = useServerStore();
const { t } = useI18n();
const telemetry = useTelemetry();
useSubscription(saveRequests.pipe(
	exhaustMap((request) => {
		set(failedSave, undefined);
		set(saveState, request.action);
		return settingsStore.saveDownloadSchedule(request.policy).pipe(
			tap((success) => {
				set(saveState, success ? 'saved' : 'idle');
				if (!success) {
					set(failedSave, request);
					return;
				}
				telemetry.downloadScheduleSaved('global', props.entryPoint ?? 'settings', request.policy, request.action);
				if (request.action === 'reset') set(editorKey, get(editorKey) + 1);
				if (serverStore.servers.length) useSubscription(serverStore.refreshPlexServers().subscribe());
			}),
		);
	}),
).subscribe());

const policy = computed(() => settingsStore.confirmedDownloadSchedule);
const isSaving = computed(() => get(saveState) !== 'idle' && get(saveState) !== 'saved');
const now = useDownloadScheduleClock();
const timeZone = computed(() => formatDownloadScheduleTimeZone(settingsStore.dateTimeSettings.timeZone || 'UTC', get(now)));
const helpText = computed(() => [
	t('components.download-schedule.description'),
	t('components.download-schedule.grid-help'),
	t('components.download-schedule.selection-help'),
	t('components.download-schedule.fairness-help'),
	t('components.download-schedule.timezone-help', { timezone: get(timeZone) }),
].join('\n\n'));

defineExpose({ isSaving });

function onScheduleEnabledChanged(enabled: boolean): void {
	saveRequests.next({ policy: { ...get(policy), enabled }, action: 'toggle' });
}
function applySelection(days: DownloadScheduleDays) {
	saveRequests.next({
		policy: { ...get(policy), days },
		action: 'apply',
	});
}
function resetSchedule() {
	if (get(isSaving)) return;
	saveRequests.next({ policy: { ...get(policy), days: {} }, action: 'reset' });
}
</script>
