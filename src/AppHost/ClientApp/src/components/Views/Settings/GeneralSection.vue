<template>
	<QSection :header="$t('pages.settings.ui.general-settings.header')">
		<div class="q-mt-md">
			<!--	Toggle Animated Background	-->
			<HelpRow
				:label="$t('help.settings.ui.general-settings.toggle-animated-background.label')"
				:title="$t('help.settings.ui.general-settings.toggle-animated-background.title')"
				:text="$t('help.settings.ui.general-settings.toggle-animated-background.text')">
				<q-toggle
					v-model:model-value="settingsStore.generalSettings.disableAnimatedBackground"
					size="lg"
					data-cy="toggle-animated-background"
					@update:model-value="onGeneralSettingChanged" />
			</HelpRow>
			<HelpRow
				v-for="(help, category) in categories"
				:key="category"
				v-bind="help">
				<q-select
					:model-value="settingsStore.getNameMode(category)"
					:options="nameModeOptions"
					emit-value
					map-options
					:aria-label="help.label"
					:data-cy="`${category}-name-mode`"
					@update:model-value="onNameModeChanged(category, $event)" />
			</HelpRow>
		</div>
	</QSection>
</template>

<script setup lang="ts">
import { useSettingsStore, type NameCategory, type NameMode } from '@store';

const { t } = useI18n();
const telemetry = useTelemetry();
const settingsStore = useSettingsStore();

const categories = computed(() => ({
	account: {
		label: t('help.settings.ui.general-settings.mask-plex-accounts.label'),
		title: t('help.settings.ui.general-settings.mask-plex-accounts.title'),
		text: t('help.settings.ui.general-settings.mask-plex-accounts.text'),
	},
	server: {
		label: t('help.settings.ui.general-settings.mask-plex-servers.label'),
		title: t('help.settings.ui.general-settings.mask-plex-servers.title'),
		text: t('help.settings.ui.general-settings.mask-plex-servers.text'),
	},
	library: {
		label: t('help.settings.ui.general-settings.mask-plex-libraries.label'),
		title: t('help.settings.ui.general-settings.mask-plex-libraries.title'),
		text: t('help.settings.ui.general-settings.mask-plex-libraries.text'),
	},
}));
const nameModeOptions = computed(() => [
	{ label: t('general.name-modes.real'), value: 'real' as const },
	{ label: t('general.name-modes.masked'), value: 'masked' as const },
	{ label: t('general.name-modes.aliases'), value: 'alias' as const },
]);

function onNameModeChanged(category: NameCategory, mode: NameMode): void {
	settingsStore.setNameMode(category, mode);
	telemetry.debugSettingsChanged();
}

function onGeneralSettingChanged(): void {
	telemetry.generalSettingsChanged();
}
</script>
