<template>
	<QSection data-cy="settings-analytics-section">
		<template #header>
			{{ t('pages.settings.advanced.analytics.header') }}
		</template>
		<HelpRow
			:label="t('pages.settings.advanced.analytics.label')"
			:title="t('help.settings.advanced.analytics-section.reporting.title')"
			:text="t('help.settings.advanced.analytics-section.reporting.text')">
			<q-toggle
				data-cy="share-usage-and-error-reports"
				:aria-label="t('pages.settings.advanced.analytics.label')"
				:model-value="!settings.generalSettings.telemetryDisabledByEnvironment && settings.generalSettings.shareUsageAndErrorReports"
				:disable="settings.generalSettings.telemetryDisabledByEnvironment"
				size="lg"
				@update:model-value="settings.generalSettings.shareUsageAndErrorReports = $event" />
		</HelpRow>
		<p v-if="settings.generalSettings.telemetryDisabledByEnvironment" class="q-mb-none text-warning">
			{{ t('pages.settings.advanced.analytics.forced-off') }}
		</p>
	</QSection>
</template>

<script setup lang="ts">
import { useSettingsStore } from '@store';

const settings = useSettingsStore();
const { t } = useI18n();
</script>
