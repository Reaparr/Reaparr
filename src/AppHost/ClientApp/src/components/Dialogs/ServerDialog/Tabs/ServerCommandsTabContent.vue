<template>
	<HelpRow
		class="server-command-row"
		:label="$t('help.server-dialog.server-commands.inspect-server.label')"
		:title="$t('help.server-dialog.server-commands.inspect-server.title')"
		:text="$t('help.server-dialog.server-commands.inspect-server.text')">
		<BaseButton
			:disabled="syncLoading || deleteLoading"
			class="server-command-button"
			:loading="inspectLoading"
			:label="$t('general.commands.inspect-server')"
			@click="inspectServer" />
	</HelpRow>
	<HelpRow
		class="server-command-row"
		:label="$t('help.server-dialog.server-commands.sync-server-libraries.label')"
		:title="$t('help.server-dialog.server-commands.sync-server-libraries.title')"
		:text="$t('help.server-dialog.server-commands.sync-server-libraries.text')">
		<BaseButton
			:disabled="inspectLoading || deleteLoading"
			class="server-command-button"
			:loading="syncLoading"
			:label="$t('general.commands.sync-server-libraries')"
			@click="dialogStore.openDialog(DialogType.RefreshMediaDialog)" />
	</HelpRow>
	<HelpRow
		class="server-command-row"
		:label="$t('help.server-dialog.server-commands.delete-server.label')"
		:title="$t('help.server-dialog.server-commands.delete-server.title')"
		:text="$t('help.server-dialog.server-commands.delete-server.text')">
		<DeleteButton
			cy="delete-server-button"
			:disabled="inspectLoading || syncLoading"
			:loading="deleteLoading"
			class="server-command-button"
			:label="$t('general.commands.delete-server')"
			@click="dialogStore.openDialog(DialogType.ServerDeleteConfirmationDialog)" />
	</HelpRow>
	<RefreshModeDialog
		scope="server"
		:server-name="serverStore.getServerName(plexServerId)"
		@select="syncServerLibraries" />
	<ConfirmationDialog
		:confirm-loading="deleteLoading"
		:disable-cancel="deleteLoading"
		:name="DialogType.ServerDeleteConfirmationDialog"
		:title="$t('confirmation.delete-server.title')"
		:text="$t('confirmation.delete-server.text')"
		:warning="$t('confirmation.delete-server.warning')"
		:confirm-label="$t('general.commands.delete-server')"
		class="q-mr-md"
		@confirm="deleteServer" />
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { finalize } from 'rxjs/operators';
import { DialogType } from '@enums';
import { plexServerApi } from '@api';
import { useAlertStore, useDialogStore, useServerStore } from '@store';
import { ref, onUnmounted, watch } from '#imports';

const props = defineProps<{
	plexServerId: number;
	isVisible: boolean;
}>();

const syncLoading = ref(false);
const inspectLoading = ref(false);
const deleteLoading = ref(false);

const dialogStore = useDialogStore();
const serverStore = useServerStore();
const alertStore = useAlertStore();
const { t } = useI18n();
const telemetry = useTelemetry();

function syncServerLibraries(forceMediaRefresh: boolean): void {
	const plexServerId = props.plexServerId;
	telemetry.serverRefreshRequested(plexServerId, forceMediaRefresh);
	set(syncLoading, true);
	useSubscription(
		plexServerApi
			.syncPlexServerMediaEndpoint(plexServerId, {
				forceLibrarySync: true,
				forceMediaRefresh,
			})
			.subscribe({
				next: (result) => {
					set(syncLoading, false);
					if (!result.isSuccess) {
						return;
					}
					dialogStore.closeDialog(DialogType.ServerSettingsDialog);
					dialogStore.openSyncServerMediaDialog(plexServerId);
				},
				error: () => {
					set(syncLoading, false);
				},
			}),
	);
}
function inspectServer(): void {
	set(inspectLoading, true);
	telemetry.serverInspectionRequested(props.plexServerId);
	useSubscription(
		plexServerApi.queueInspectPlexServerJobEndpoint(props.plexServerId).subscribe({
			next: (result) => {
				set(inspectLoading, false);
				if (result.isSuccess) showSuccessNotification(t('general.commands.inspection-requested'), 2000);
			},
			error: () => set(inspectLoading, false),
		}),
	);
}
function deleteServer(): void {
	if (get(deleteLoading)) {
		return;
	}
	set(deleteLoading, true);
	useSubscription(
		serverStore.deleteServer(props.plexServerId).pipe(
			finalize(() => set(deleteLoading, false)),
		).subscribe((result) => {
			if (!result.isSuccess && !serverStore.isDeleted(props.plexServerId)) {
				alertStore.showAlert({
					id: 0,
					title: t('confirmation.delete-server.error-title'),
					text: result.errors?.map((error) => error.message).join('\n') || t('confirmation.delete-server.error-text'),
				});
			}
		}),
	);
}

function closeServerDialogs(): void {
	dialogStore.closeDialog(DialogType.ServerDeleteConfirmationDialog);
	dialogStore.closeDialog(DialogType.ServerSettingsDialog);
}

watch(
	() => serverStore.getServer(props.plexServerId),
	(server) => {
		if (props.plexServerId > 0 && server === null) {
			closeServerDialogs();
		}
	},
);

onUnmounted(() => {
	set(syncLoading, false);
	set(inspectLoading, false);
	set(deleteLoading, false);
});
</script>

<style lang="scss">
@media (max-width: $breakpoint-sm-max) {
  .server-command-button {
    min-height: 44px;
  }
}

@media (min-width: $breakpoint-lg-min) {
  .server-command-row {
    > .help-row-label,
    > .help-row-default-slot {
      flex: 0 0 50%;
      max-width: 50%;
    }
  }
}
</style>
