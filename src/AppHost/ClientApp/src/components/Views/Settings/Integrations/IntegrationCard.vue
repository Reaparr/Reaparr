<template>
	<OverviewCard
		mode="edit"
		class="integration-card"
		cy="integration-card"
		:aria-label="integration.name"
		:icon="integrationIcon"
		:title="integration.name"
		:subtitle="integration.baseUrl"
		:chips="integrationChips"
		@click="open" />
</template>

<script setup lang="ts">
import { IntegrationType, type IntegrationSummary } from '@dto';

const props = defineProps<{ integration: IntegrationSummary }>();
const { t } = useI18n();
const integrationChips = computed(() => {
	const item = props.integration;
	if (!item.enabled) return [{ color: 'grey' as const, value: t('general.commands.disabled') }];
	return item.configured
		? [{ color: 'positive' as const, value: t('help.settings.integrations.notifications.configured') }]
		: [{ color: 'warning' as const, value: t('help.settings.integrations.notifications.not-configured') }];
});
const integrationIcon = computed(() => {
	switch (props.integration.type) {
		case IntegrationType.Apprise: return 'apprise';
		case IntegrationType.Webhook: return 'webhook';
		case IntegrationType.Radarr: return 'radarr';
		case IntegrationType.Sonarr: return 'sonarr';
		default: return undefined;
	}
});

function open(): void {
	emit('edit', props.integration);
}

const emit = defineEmits<{
	(e: 'edit', integration: IntegrationSummary): void;
}>();
</script>
