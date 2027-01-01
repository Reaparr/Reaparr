<template>
	<QToggle
		v-if="asToggle"
		size="lg"
		:model-value="isDownloadsPausedByUser"
		:aria-label="t('components.server-download-status.settings-label')"
		:aria-busy="changing"
		:disable="changing"
		data-cy="server-pause-downloads-toggle"
		@update:model-value="changeStatus">
		<QSpinner v-if="changing" color="primary" size="sm" />
	</QToggle>
	<div
		v-else
		class="server-download-status full-width items-center"
		data-cy="server-download-status">
		<div v-if="isDownloadsPausedByUser || schedule" class="server-download-status__chips row items-center">
			<QGlowChip
				v-if="isDownloadsPausedByUser"
				color="grey-5"
				icon="mdi-pause"
				:value="t('components.server-download-status.paused-manually')"
				cy="server-download-status-paused-manually" />
			<div
				v-if="schedule"
				class="server-download-status__schedule row items-center no-wrap"
				@click.stop
				@keydown.stop
				@keyup.stop>
				<QGlowChip
					clickable
					role="button"
					aria-haspopup="dialog"
					:aria-label="`${schedule.label} — ${t('components.server-download-schedule.edit-schedule')}`"
					:aria-description="details.map(([label, value]) => `${label}: ${value}`).join('. ')"
					:icon="isOutsideSchedule ? 'mdi-clock-outline' : 'mdi-speedometer'"
					:color="isOutsideSchedule ? 'warning' : 'info'"
					:value="schedule.label"
					:cy="isOutsideSchedule ? 'server-download-status-outside-window' : 'server-download-status-speed-limited'"
					@focus="tooltip?.show()"
					@blur="tooltip?.hide()"
					@keydown.esc="tooltip?.hide()"
					@keydown.space.prevent
					@keyup.space="editSchedule"
					@click.stop="editSchedule" />
				<QTooltip ref="tooltip" max-width="min(26rem, 95vw)">
					<strong>{{ schedule.label }}</strong>
					<dl class="server-download-status__details">
						<template v-for="[label, value] in details" :key="label">
							<dt>{{ label }}</dt>
							<dd>{{ value }}</dd>
						</template>
					</dl>
				</QTooltip>
			</div>
		</div>
		<slot name="title" />
		<div class="server-download-status__controls row items-center no-wrap">
			<slot name="summary" />
			<div class="server-download-status__buttons row items-center no-wrap">
				<QBtn
					v-if="!disabled"
					flat
					no-caps
					:icon="getButtonIcon"
					:title="getButtonText"
					:aria-label="t('components.downloads-table.toggle-server', { action: getButtonText, serverName: serverStore.getServerName(plexServerId) })"
					:loading="changing"
					:disable="changing"
					:data-cy="isDownloadsPausedByUser ? `resume-server-${plexServerId}` : 'server-download-status-toggle'"
					@click.stop="changeStatus">
					<span class="server-download-status__action">{{ getButtonText }}</span>
				</QBtn>
				<slot name="actions" />
			</div>
		</div>
	</div>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import type { QTooltip } from 'quasar';
import { useSubscription } from '@vueuse/rxjs';
import { finalize } from 'rxjs';
import { useServerStore } from '@store';
import { showErrorNotification } from '@composables';
import type { PlexServerDTO } from '@dto';

const props = defineProps<{
	disabled?: boolean;
	plexServerId: number;
	isDownloadsPausedByUser: boolean;
	asToggle?: boolean;
	downloadScheduleStatus?: PlexServerDTO['downloadScheduleStatus'];
}>();

const emit = defineEmits<{ 'edit-schedule': [custom: boolean] }>();
const { t, locale } = useI18n();
const serverStore = useServerStore();
const telemetry = useTelemetry();
const changing = ref(false);

const isOutsideSchedule = computed(() => props.downloadScheduleStatus?.isAllowed === false);

const tooltip = ref<QTooltip>();
const schedule = computed(() => {
	const status = props.downloadScheduleStatus;
	if (!status) return null;
	if (!status.isAllowed) return { label: t('components.server-download-status.scheduled-pause'), exact: '' };
	const limit = status.limitKb;
	if (props.isDownloadsPausedByUser || !limit || limit <= 0) return null;
	const format = (value: number, unit: string) => new Intl.NumberFormat(get(locale), {
		style: 'unit', unit, maximumFractionDigits: 2,
	}).format(value);
	const exact = format(limit, 'kilobyte-per-second');
	const speed = limit >= 1024 ** 2
		? format(limit / 1024 ** 2, 'gigabyte-per-second')
		: limit >= 1024 ? format(limit / 1024, 'megabyte-per-second') : exact;
	const rate = status.isCustom ? speed : t('components.server-download-status.shared', { speed });
	return { label: t('components.server-download-status.speed-limited', { rate }), exact };
});

const scheduleZone = computed(() => props.downloadScheduleStatus?.timeZone);
const formatters = computed(() => {
	const timeZone = get(scheduleZone);
	if (!timeZone) return null;
	const language = get(locale);
	try {
		return {
			full: new Intl.DateTimeFormat(language, { timeZone, dateStyle: 'full', timeStyle: 'short' }),
			local: new Intl.DateTimeFormat(language, { dateStyle: 'full', timeStyle: 'short' }),
		};
	} catch (error) {
		if (error instanceof RangeError) return null;
		throw error;
	}
});

const change = computed(() => {
	const instant = props.downloadScheduleStatus?.nextChangeAt;
	if (!instant) return null;
	const date = new Date(instant);
	const format = get(formatters);
	if (!format || Number.isNaN(date.getTime())) return null;
	return { date, format };
});

const details = computed(() => {
	const status = props.downloadScheduleStatus;
	const source = status?.isCustom ? t('components.server-download-status.server') : t('components.server-download-status.global');
	const rows: [string, string][] = [[t('components.server-download-status.schedule'), source]];
	const exact = get(schedule)?.exact;
	if (exact) rows.push([t('components.server-download-status.configured-limit'), exact]);
	const next = get(change);
	if (next) {
		const { date, format } = next;
		const label = get(isOutsideSchedule) ? t('components.server-download-status.next-allowed') : t('components.server-download-status.next-change');
		rows.push([label, format.full.format(date)]);
		if (format.local.resolvedOptions().timeZone !== format.full.resolvedOptions().timeZone) {
			rows.push([t('components.server-download-status.local'), format.local.format(date)]);
		}
	} else if (get(isOutsideSchedule)) {
		rows.push([t('components.server-download-status.next-allowed'), t('components.server-download-status.no-start')]);
	}
	if (status?.timeZone) rows.push([t('components.server-download-status.time-zone'), status.timeZone]);
	return rows;
});

watch(() => !props.asToggle && !!get(schedule), (visible) => {
	if (visible) telemetry.featureExposed('schedule_chip');
}, { immediate: true });

function editSchedule(): void {
	get(tooltip)?.hide();
	telemetry.downloadScheduleChipDiscovered(props.downloadScheduleStatus?.isCustom ? 'server' : 'global');
	emit('edit-schedule', !!props.downloadScheduleStatus?.isCustom);
}

const getButtonIcon = computed(() => (props.isDownloadsPausedByUser ? 'mdi-play' : 'mdi-pause'));
const getButtonText = computed(() =>
	props.isDownloadsPausedByUser
		? t('components.server-download-status.resume')
		: get(isOutsideSchedule) ? t('components.server-download-status.pause-manually') : t('components.server-download-status.pause'),
);

function changeStatus(): void {
	if (get(changing)) return;
	set(changing, true);
	const resuming = props.isDownloadsPausedByUser;
	const reportFailure = () => {
		const params = { serverName: serverStore.getServerName(props.plexServerId) };
		const message = resuming
			? t('components.server-download-status.resume-failed', params)
			: t('components.server-download-status.pause-failed', params);
		showErrorNotification(message, 5000);
	};
	useSubscription(
		serverStore
			.setServerPaused(props.plexServerId, !props.isDownloadsPausedByUser)
			.pipe(finalize(() => set(changing, false)))
			.subscribe({
				next: (result) => {
					if ('refreshFailed' in result) {
						showErrorNotification(t('components.server-download-status.refresh-failed', { serverName: serverStore.getServerName(props.plexServerId) }), 5000);
					} else if (!result.isSuccess) reportFailure();
				},
				error: reportFailure,
			}),
	);
}
</script>

<style lang="scss">
.server-download-status {
  display: grid;
  grid-template-columns: minmax(0, 1fr) fit-content(28%) minmax(0, 1fr);
  gap: 0.5rem 0.75rem;

  &__chips {
    grid-area: 1 / 1;
    min-width: 0;
    gap: 0.5rem;
  }

  .download-server-header__name { grid-area: 1 / 2; }

  &__controls {
    grid-area: 1 / 3;
    min-width: 0;
    gap: 0.5rem;
    justify-content: flex-end;
  }

  .server-queue-summary { min-width: 0; margin-inline-end: auto; }
  &__buttons { flex: none; gap: 0.5rem; }

  .q-glow-chip {
    flex: none;
    max-width: 100%;
    height: auto;
    margin: 0;
    white-space: normal;
    overflow-wrap: anywhere;

    &:focus-visible {
      outline: 2px solid currentColor;
      outline-offset: 3px;
    }
  }

  &__details {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr);
    gap: 0.375rem 1rem;
    margin: 0.5rem 0 0;
    overflow-wrap: anywhere;

    dt { opacity: 0.85; }
    dd { margin: 0; text-align: end; }
  }

  &__schedule {
    min-width: 0;
    max-width: 100%;
  }

  .q-btn {
    flex-shrink: 0;
    margin-inline-start: auto;
  }
  &__action { margin-inline-start: 0.5rem; }
}

@container (max-width: 80rem) {
  .server-download-status__action { display: none; }
  .server-download-status .q-btn { padding-inline: 0.5rem; }
}

@container (max-width: 60rem) {
  .server-download-status {
    grid-template-columns: minmax(0, 1fr) auto;

    &__chips { grid-column: 1 / -1; }
    .download-server-header__name { grid-area: auto / 1; justify-self: start; }
    &__controls { display: contents; }
    &__buttons { grid-column: 2; }
    .server-queue-summary { grid-column: 1 / -1; order: 1; }
    .q-glow-chip--default { min-height: 44px; }
  }
}
</style>
