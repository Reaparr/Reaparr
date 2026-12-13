<template>
	<q-header class="app-bar">
		<q-toolbar
			v-if="$q.screen.gt.sm"
			class="app-bar">
			<q-toolbar-title>
				<q-btn
					flat
					dense
					:data-cy="'navigation-drawer-toggle'"
					:icon="showNavigationDrawerState ? 'mdi-arrow-collapse-left' : 'mdi-arrow-collapse-right'"
					class="q-mr-sm"
					@click.stop="showNavigationDrawer" />
				<q-btn
					to="/"
					flat
					class="q-pa-sm">
					<div
						class="row items-center no-wrap"
						style="height: 2rem;">
						<img
							src="/img/logo/reaparr-full.svg"
							alt="Reaparr"
							style="height: 125%; width: auto;">
						<img
							src="/img/logo/reaparr-title.svg"
							alt="Reaparr"
							style="height: 100%; width: auto; margin-left: 0.5rem; margin-top: 3px;">
					</div>
				</q-btn>
				<!-- Copy Version Number -->
				<IconButton
					class="q-pa-none"
					@click="copy(globalStore.version)">
					<q-icon name="mdi-alpha-v-circle-outline" />
					<q-tooltip
						anchor="bottom middle"
						self="top middle"
						:offset="[10, 10]">
						{{ $t('components.app-bar.copy-version', { version: globalStore.version }) }}
					</q-tooltip>
				</IconButton>
				<!-- Update Button -->
				<q-btn
					flat
					no-caps
					:round="!updateStore.hasUpdateAvailable"
					:icon="updateStore.updateCheckError ? 'mdi-alert-circle-outline' : 'mdi-download-circle-outline'"
					:aria-label="updateLabel"
					class="update-button q-mr-sm"
					data-cy="update-button"
					:class="{ 'update-button--available': updateStore.hasUpdateAvailable, 'text-warning': updateStore.updateCheckError }"
					@click="openUpdateDialog">
					<span
						v-if="updateStore.hasUpdateAvailable"
						class="q-ml-xs update-button__version"
						data-cy="update-version">{{ availableLabel }}</span>
					<q-tooltip
						anchor="bottom middle"
						self="top middle"
						:offset="[10, 10]">
						{{ updateLabel }}
					</q-tooltip>
				</q-btn>
			</q-toolbar-title>

			<ExternalLink href="https://github.com/Reaparr/Reaparr">
				<IconButton
					icon="mdi-github"
					style="padding: 0.5rem" />
			</ExternalLink>

			<IconButton
				style="padding: 0.5rem"
				@click="dialogStore.openDialog(DialogType.DiscordServerInviteDialog)">
				<DiscordIcon />
			</IconButton>

			<!-- Background Activity Toggle -->
			<BackgroundActivityToggleButton />

			<!-- Account Selector -->
			<AccountSelector />

			<!-- Notifications Selector -->
			<NotificationButton @toggle="showNotificationsDrawer" />
		</q-toolbar>

		<q-toolbar
			v-else
			class="app-bar__toolbar">
			<q-btn
				flat
				dense
				round
				data-cy="navigation-drawer-toggle"
				:aria-label="$t('components.app-bar.navigation-menu')"
				:aria-expanded="showNavigationDrawerState"
				aria-controls="navigation-drawer"
				:icon="showNavigationDrawerState ? 'mdi-arrow-collapse-left' : 'mdi-menu'"
				@click.stop="showNavigationDrawer" />

			<q-btn
				to="/"
				flat
				class="app-bar__brand q-pa-xs"
				aria-label="Reaparr">
				<img
					src="/img/logo/reaparr-full.svg"
					alt=""
					class="app-bar__logo">
				<img
					src="/img/logo/reaparr-title.svg"
					alt="Reaparr"
					class="app-bar__title-logo">
			</q-btn>

			<q-space />

			<q-btn-dropdown
				class="app-bar__overflow"
				flat
				round
				dense
				data-cy="more-actions"
				:aria-label="overflowLabel">
				<template #label>
					<q-icon name="mdi-dots-vertical" />
					<q-badge
						v-if="updateStore.hasUpdateAvailable || updateStore.updateCheckError"
						:key="updateStore.newestVersion"
						floating
						rounded
						:color="updateStore.hasUpdateAvailable ? 'positive' : 'warning'"
						class="app-bar__update-badge"
						data-cy="mobile-update-badge" />
				</template>
				<q-list>
					<q-item
						v-close-popup
						clickable
						@click="copy(globalStore.version)">
						<q-item-section avatar>
							<q-icon name="mdi-alpha-v-circle-outline" />
						</q-item-section>
						<q-item-section>
							{{ $t('components.app-bar.copy-version', { version: globalStore.version }) }}
						</q-item-section>
					</q-item>
					<q-item
						v-close-popup
						clickable
						data-cy="update-menu-item"
						@click="openUpdateDialog">
						<q-item-section avatar>
							<q-icon name="mdi-download-circle-outline" />
						</q-item-section>
						<q-item-section>{{ updateLabel }}</q-item-section>
					</q-item>
					<q-item
						clickable
						tag="a"
						href="https://github.com/Reaparr/Reaparr"
						target="_blank"
						@click="openGithub">
						<q-item-section avatar>
							<q-icon name="mdi-github" />
						</q-item-section>
						<q-item-section>{{ githubLabel }}</q-item-section>
					</q-item>
					<q-item
						v-close-popup
						clickable
						@click="dialogStore.openDialog(DialogType.DiscordServerInviteDialog)">
						<q-item-section avatar>
							<DiscordIcon />
						</q-item-section>
						<q-item-section>{{ discordLabel }}</q-item-section>
					</q-item>
				</q-list>
			</q-btn-dropdown>

			<BackgroundActivityToggleButton />
			<AccountSelector />
			<NotificationButton @toggle="showNotificationsDrawer" />
		</q-toolbar>
	</q-header>
</template>

<script setup lang="ts">
import { useGlobalStore, useDialogStore, useUpdateStore } from '@store';
import { DialogType } from '@enums';
import { get, useClipboard } from '@vueuse/core';

const props = defineProps<{
	showNavigationDrawerState?: boolean;
}>();

const githubLabel = 'GitHub';
const discordLabel = 'Discord';

const telemetry = useTelemetry();
const globalStore = useGlobalStore();
const dialogStore = useDialogStore();
const updateStore = useUpdateStore();
const $q = useQuasar();
const { copy } = useClipboard({ legacy: true });
const { t } = useI18n();
const availableLabel = computed(() => t('components.app-bar.update-available', { version: updateStore.newestVersion }));
const updateLabel = computed(() => {
	if (updateStore.updateCheckError) {
		const failed = t('components.update-available-dialog.failed');
		return updateStore.hasUpdateAvailable ? `${get(availableLabel)} · ${failed}` : failed;
	}
	if (updateStore.hasUpdateAvailable) return get(availableLabel);
	return updateStore.isChecking ? t('components.update-available-dialog.checking') : t('components.app-bar.updates');
});
const overflowLabel = computed(() => {
	const more = t('components.app-bar.more-actions');
	return updateStore.hasUpdateAvailable || updateStore.updateCheckError ? `${more}: ${get(updateLabel)}` : more;
});

function showNavigationDrawer(): void {
	telemetry.navigationDrawerToggled(props.showNavigationDrawerState === true);
	emit('show-navigation');
}
function showNotificationsDrawer(): void {
	emit('show-notifications');
}
function openUpdateDialog(): void {
	telemetry.updateOpened();
	dialogStore.openDialog(DialogType.UpdateAvailableDialog);
}
function openGithub(): void {
	telemetry.githubOpened();
}

const emit = defineEmits<{
	(e: 'show-navigation' | 'show-notifications'): void;
}>();
</script>

<style lang="scss">
@use '@/assets/scss/variables' as *;

@media (max-width: $breakpoint-sm-max) {
  .app-bar {
    z-index: 4000;
  }
}

// Keep the mounted mobile toolbar sized until Quasar switches to the desktop toolbar.
.app-bar__toolbar {
  min-width: 0;
  gap: 0.25rem;
}

.app-bar__toolbar .q-btn {
  min-width: 44px !important;
  min-height: 44px !important;
}

.app-bar__brand {
  min-width: 0;
}

.app-bar__logo {
  height: 2.5rem;
  width: auto;
}

.app-bar__title-logo {
  height: 2rem;
  width: auto;
  margin-left: 0.5rem;
}

.app-bar__overflow {
  display: inline-flex;
}

.app-bar .q-toolbar__title {
  container-type: inline-size;
}

@container (max-width: 580px) {
  .update-button__version {
    display: none;
  }
}

.app-bar .update-button--available {
  border: 1px solid var(--q-positive);
  border-radius: 2rem;
  padding: 0.25rem 0.75rem;
  background: $dark-md-background-color;
  box-shadow: 0 0 8px rgba($positive-dark-btn-color, 0.45);
}

.app-bar .app-bar__update-badge {
  top: 0;
  right: 0;
  width: 0.75rem;
  height: 0.75rem;
  min-height: 0;
  padding: 0;
  border: 1px solid white;
}

@media (prefers-reduced-motion: no-preference) {
  .app-bar .update-button--available {
    animation: update-button-pulse 2.4s ease-in-out infinite;
  }

  .app-bar__overflow .app-bar__update-badge.bg-positive {
    animation: update-pulse 1.2s ease-out 3;
  }
}

@keyframes update-button-pulse {
  50% {
    background-color: rgba($positive-dark-btn-color, 0.35);
    box-shadow: 0 0 12px 2px rgba($positive-dark-btn-color, 0.85);
  }
}

@keyframes update-pulse {
  from { box-shadow: 0 0 0 0 rgba($positive-dark-btn-color, 0.9); }
  to { box-shadow: 0 0 0 0.65rem transparent; }
}

@media (max-width: $breakpoint-xs-max) {
  .app-bar__title-logo {
    display: none;
  }

  .app-bar__logo {
    height: 2rem;
  }

  .app-bar__toolbar {
    padding-inline: 0.25rem;
  }

}

body {
  &.body--dark {
    .app-bar {
      background: rgba(255, 0, 0, 0.2) !important;
    }
  }

  &.body--light {
    .app-bar {
      background: rgba(255, 0, 0, 1) !important;
    }
  }
}
</style>
