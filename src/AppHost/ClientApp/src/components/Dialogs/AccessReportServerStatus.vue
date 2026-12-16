<template>
	<button
		type="button"
		class="access-report-status inline-flex items-center q-mx-sm"
		:data-cy="`access-server-status-${serverId}`"
		:aria-label="`${serverLabel}. ${statusLabel}`"
		:aria-describedby="tooltipId"
		@focus="visible = true"
		@blur="visible = false"
		@click.stop="visible = true"
		@keydown.esc.stop="visible = false">
		<q-icon
			class="q-mr-sm"
			name="mdi-server"
			size="28px" />
		<q-icon
			v-if="status === 'failed'"
			name="mdi-alert-circle-outline"
			color="orange"
			size="18px"
			:data-cy="`status-indicator-library-refresh-failed-${serverId}`" />
		<QSpinnerRadio
			v-else-if="status === 'checking'"
			color="primary"
			size="18px"
			:data-cy="`status-indicator-checking-${serverId}`" />
		<span
			v-else
			class="status-indicator"
			:class="{ 'bg-grey-6': status === 'disabled' || status === 'unchecked' }"
			:positive="status === 'online' ? '' : undefined"
			:negative="status === 'offline' ? '' : undefined"
			:data-cy="`status-indicator-${status}`" />
		<q-tooltip
			:id="tooltipId"
			v-model="visible"
			:data-cy="`access-server-tooltip-${serverId}`"
			max-width="min(22rem, 90vw)">
			<div>{{ serverLabel }}</div>
			<div>{{ statusLabel }}</div>
			<div class="row items-center q-gutter-x-xs">
				<span>{{ t('components.server-dialog.tabs.server-data.headers.last-seen-at') }}</span>
				<QDateTime
					v-if="lastSeenAt"
					short-date
					time
					:text="lastSeenAt" />
				<span v-else>{{ t('general.commands.unknown') }}</span>
			</div>
		</q-tooltip>
	</button>
</template>

<script setup lang="ts">
import type { AccessReportStatus } from '@interfaces';

const props = defineProps<{
	serverId: number;
	status: AccessReportStatus;
	lastSeenAt?: string;
}>();

const { t } = useI18n();
const visible = ref(false);
const tooltipId = useId();
const serverLabel = computed(() => t('components.refresh-account-access-dialog.server-id', { id: props.serverId }));
const statusLabel = computed(() => {
	switch (props.status) {
		case 'disabled': return t('components.refresh-account-access-dialog.disabled');
		case 'checking': return t('components.refresh-account-access-dialog.checking');
		case 'offline': return t('components.refresh-account-access-dialog.offline');
		case 'failed': return t('components.refresh-account-access-dialog.library-refresh-failed');
		case 'online': return t('components.refresh-account-access-dialog.online');
		default: return t('components.refresh-account-access-dialog.unchecked');
	}
});
</script>

<style lang="scss">
.access-report-status {
  background: none;
  border: 0;
  color: inherit;
  cursor: help;
  padding: 0;
  vertical-align: middle;
}
</style>
