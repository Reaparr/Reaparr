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
		class="server-download-status row items-center q-gutter-sm"
		data-cy="server-download-status">
		<QBadge
			v-if="isDownloadsPausedByUser"
			color="warning"
			text-color="black"
			:label="t('components.server-download-status.paused-manually')"
			data-cy="server-download-status-paused-manually" />
		<QBadge
			v-if="isOutsideSchedule"
			color="negative"
			class="text-wrap"
			:label="t('components.server-download-status.scheduled-pause')"
			data-cy="server-download-status-outside-window" />
		<span
			v-if="nextAllowedStart"
			class="text-caption"
			data-cy="server-download-status-next-change">
			{{ nextAllowedStart }}
		</span>
		<QBtn
			v-if="!disabled"
			flat
			no-caps
			:icon="getButtonIcon"
			:label="getButtonText"
			:aria-label="t('components.downloads-table.toggle-server', { action: getButtonText, serverName: serverStore.getServerName(plexServerId) })"
			:loading="changing"
			:disable="changing"
			:data-cy="isDownloadsPausedByUser ? `resume-server-${plexServerId}` : 'server-download-status-toggle'"
			@click.stop="changeStatus" />
	</div>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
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

const { t, locale } = useI18n();
const serverStore = useServerStore();
const changing = ref(false);

const isOutsideSchedule = computed(() => props.downloadScheduleStatus?.isAllowed === false);

const nextAllowedStart = computed(() => {
	const status = props.downloadScheduleStatus;
	if (!status || status.isAllowed) return null;
	if (!status.nextChangeAt || !status.timeZone) return t('components.server-download-status.no-start');
	const date = new Date(status.nextChangeAt);
	if (Number.isNaN(date.getTime())) return null;
	try {
		const time = new Intl.DateTimeFormat(get(locale), {
			timeZone: status.timeZone,
			weekday: 'short',
			month: 'short',
			day: 'numeric',
			hour: 'numeric',
			minute: '2-digit',
		}).format(date);
		return t('components.server-download-status.next-allowed', { time, timeZone: status.timeZone });
	} catch {
		return null;
	}
});

const getButtonIcon = computed(() => (props.isDownloadsPausedByUser ? 'mdi-play' : 'mdi-pause'));
const getButtonText = computed(() =>
	props.isDownloadsPausedByUser
		? t('components.server-download-status.resume')
		: t('components.server-download-status.pause'),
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
