<template>
	<QSection data-cy="settings-analytics-section">
		<template #header>
			{{ t('pages.settings.advanced.analytics.header') }}
		</template>
		<q-toggle
			data-cy="share-usage-and-error-reports"
			:label="t('pages.settings.advanced.analytics.label')"
			:model-value="!settings.generalSettings.telemetryDisabledByEnvironment && settings.generalSettings.shareUsageAndErrorReports"
			:disable="settings.generalSettings.telemetryDisabledByEnvironment"
			size="lg"
			@update:model-value="settings.generalSettings.shareUsageAndErrorReports = $event" />
		<p class="q-mb-none">
			{{ t('pages.settings.advanced.analytics.description') }}
		</p>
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
