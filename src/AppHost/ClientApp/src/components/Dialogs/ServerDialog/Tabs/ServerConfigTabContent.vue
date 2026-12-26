<template>
	<template v-if="plexServer">
		<!-- Enabled -->
		<HelpRow
			class="server-config-row"
			label="Enabled"
			title="Enable this Plex server"
			text="Disabled servers are excluded from queries/syncs and hidden from normal views.">
			<QToggle
				data-cy="server-enabled-toggle"
				size="lg"
				:model-value="serverStore.getServer(plexServer.id)!.isEnabled"
				:disable="confirmHideDialog"
				:aria-busy="confirmHideDialog"
				@update:model-value="dialogStore.openDialog(DialogType.ServerHideConfirmationDialog)">
				<QSpinner v-if="confirmHideDialog" color="primary" size="sm" />
			</QToggle>
		</HelpRow>

		<!-- Owned -->
		<HelpRow
			class="server-config-row"
			label="Owned"
			title="Mark server as owned"
			text="Owned servers are excluded from Sonarr/Radarr source candidate lists.">
			<QToggle
				size="lg"
				data-cy="server-owned-toggle"
				:model-value="serverStore.getServer(plexServer.id)!.owned"
				:disable="savingOwned"
				:aria-busy="savingOwned"
				@update:model-value="onServerOwnedChanged">
				<QSpinner v-if="savingOwned" color="primary" size="sm" />
			</QToggle>
		</HelpRow>

		<!-- Stream Downloader -->
		<HelpRow
			class="server-config-row"
			:label="$t('help.server-dialog.server-config.allow-stream-downloader.label')"
			:title="$t('help.server-dialog.server-config.allow-stream-downloader.title')"
			:text="$t('help.server-dialog.server-config.allow-stream-downloader.text')">
			<QToggle
				size="lg"
				data-cy="server-stream-downloader-toggle"
				:model-value="allowStreamDownloader"
				@update:model-value="onAllowStreamDownloaderChanged" />
		</HelpRow>

		<!-- Pause / Resume Downloads -->
		<HelpRow
			class="server-config-row"
			:label="$t('components.server-download-status.settings-label')"
			:title="$t('components.server-download-status.settings-title')"
			:text="$t('components.server-download-status.settings-text')">
			<ServerDownloadStatus
				:plex-server-id="plexServer.id"
				:is-downloads-paused-by-user="plexServer.isDownloadsPausedByUser"
				:download-schedule-status="plexServer.downloadScheduleStatus" />
		</HelpRow>

		<!-- Download Schedule -->
		<div class="server-config-row q-mt-md">
			<ServerDownloadScheduleEditor
				:key="plexServer.machineIdentifier"
				:plex-server="plexServer"
				@saved="onScheduleSaved" />
		</div>

		<!-- Download Speed Limit -->
		<HelpRow
			class="server-config-row"
			:label="$t('help.server-dialog.server-config.download-speed-limit.label')"
			:title="$t('help.server-dialog.server-config.download-speed-limit.title')"
			:text="$t('help.server-dialog.server-config.download-speed-limit.text')">
			<DownloadLimitInput :machine-identifier="plexServer.machineIdentifier" />
		</HelpRow>
	</template>

	<QAlert
		v-else
		type="error">
		{{ $t('components.server-dialog.tabs.server-config.plex-server-was-null') }}
	</QAlert>
	<!-- Hide Server Confirm Dialog -->
	<ConfirmationDialog
		:confirm-loading="confirmHideDialog"
		:name="DialogType.ServerHideConfirmationDialog"
		:title="$t('confirmation.disable-server.title')"
		:text="$t('confirmation.disable-server.text')"
		class="q-mr-md"
		@confirm="onDisableServer" />
</template>

<script setup lang="ts">
import Log from 'consola';
import type { PlexServerDTO } from '@dto';
import { set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { finalize } from 'rxjs';
import { useDialogStore, useServerStore, useSettingsStore } from '@store';
import { DialogType } from '@enums';

const props = defineProps<{
	plexServer: PlexServerDTO | null;
}>();

const confirmHideDialog = ref(false);
const savingOwned = ref(false);

const settingsStore = useSettingsStore();
const serverStore = useServerStore();
const dialogStore = useDialogStore();
const telemetry = useTelemetry();

const allowStreamDownloader = computed(
	() => settingsStore.getServerSettings(props.plexServer?.machineIdentifier)?.allowStreamDownloader ?? false,
);

function onAllowStreamDownloaderChanged(value: boolean) {
	if (!props.plexServer) {
		Log.error('props.plexServer is null');
		return;
	}

	settingsStore.updateAllowStreamDownloader(props.plexServer.machineIdentifier, value);
	telemetry.serverStreamDownloaderChanged(props.plexServer.id);
}
function onDisableServer() {
	if (!props.plexServer) {
		Log.error('props.plexServer is null');
		return;
	}

	set(confirmHideDialog, true);

	useSubscription(serverStore.setServerEnabled(props.plexServer.id, false)
		.pipe(finalize(() => set(confirmHideDialog, false)))
		.subscribe((result) => {
			if (!result.isSuccess)
				return;
			dialogStore.closeDialog(DialogType.ServerHideConfirmationDialog);
			dialogStore.closeDialog(DialogType.ServerSettingsDialog);
		}));
}
function onServerOwnedChanged(value: boolean) {
	if (!props.plexServer) {
		Log.error('props.plexServer is null');
		return;
	}

	set(savingOwned, true);
	useSubscription(serverStore.setServerOwned(props.plexServer.id, value)
		.pipe(finalize(() => set(savingOwned, false)))
		.subscribe());
}
function onScheduleSaved() {
	if (!props.plexServer) return;
	useSubscription(serverStore.refreshPlexServer(props.plexServer.id).subscribe());
}
</script>

<style lang="scss">
@media (min-width: $breakpoint-lg-min) {
  .server-config-row {
    > .help-row-label,
    > .help-row-default-slot {
      flex: 0 0 50%;
      max-width: 50%;
    }
  }
}
</style>
