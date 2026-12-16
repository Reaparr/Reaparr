<template>
	<q-tooltip>
		{{ statusLabel }}
	</q-tooltip>
	<QSpinnerRadio
		v-if="checking && !disabled"
		v-bind="$attrs"
		color="primary"
		size="1em"
		:data-cy="cy ? `status-indicator-checking-${cy}` : 'status-indicator-checking'" />
	<span
		v-else
		v-bind="$attrs"
		class="status-indicator"
		:class="{ 'bg-grey-6': disabled || value === null }"
		:positive="status === 'online' ? '' : undefined"
		:negative="value === false && !disabled ? '' : undefined"
		:data-cy="cy ? `status-indicator-${status}-${cy}` : `status-indicator-${status}`" />
</template>

<script setup lang="ts">
const props = withDefaults(defineProps<{
	value: boolean | null;
	cy?: string;
	checking?: boolean;
	disabled?: boolean;
}>(), {
	cy: undefined,
	checking: false,
	disabled: false,
});

const { t } = useI18n();
const status = computed(() => props.disabled ? 'disabled' : props.checking ? 'checking' : props.value === null ? 'unchecked' : props.value ? 'online' : 'offline');
const statusLabel = computed(() => {
	switch (status.value) {
		case 'disabled': return t('components.q-status.disabled');
		case 'checking': return t('components.q-status.checking');
		case 'unchecked': return t('components.q-status.unchecked');
		case 'online': return t('components.q-status.server-connectable');
		default: return t('components.q-status.server-unconnectable');
	}
});
</script>
