<template>
	<OverviewCard
		mode="edit"
		class="integration-card"
		cy="integration-card"
		:aria-label="integration.name"
		:aria-description="integrationChips[0]?.value"
		:icon="integrationIcon"
		:title="integration.name"
		:subtitle="integration.baseUrl"
		:chips="integrationChips"
		@click="open" />
</template>

<script setup lang="ts">
import { IntegrationType, TestConnectionStatus, type IntegrationSummary } from '@dto';

const props = defineProps<{ integration: IntegrationSummary }>();
const { t } = useI18n();
const integrationChips = computed(() => {
	const item = props.integration;
	if (!item.enabled) return [{ color: 'grey' as const, value: t('general.commands.disabled') }];
	if (!item.configured) return [{ color: 'warning' as const, value: t('help.settings.integrations.notifications.not-configured') }];
	if (item.type !== IntegrationType.Apprise && item.type !== IntegrationType.Webhook) {
		return [{ color: 'positive' as const, value: t('help.settings.integrations.notifications.configured') }];
	}
	const check = item.startupCheck;
	if (!check) return [{ color: 'grey' as const, value: t('help.settings.integrations.notifications.unchecked') }];
	if (check.status === TestConnectionStatus.Success) {
		return [{ color: 'positive' as const, value: t('help.settings.integrations.notifications.reachable') }];
	}
	if (check.status === TestConnectionStatus.Unknown) {
		return [{ color: 'grey' as const, value: t('help.settings.integrations.notifications.head-unsupported') }];
	}
	return [{ color: 'negative' as const, value: check.httpStatusCode ? `HEAD: HTTP ${check.httpStatusCode}` : t('help.settings.integrations.notifications.check-failed') }];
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
