<template>
	<QText
		:value="countdown"
		align="center" />
</template>

<script setup lang="ts">
import { get } from '@vueuse/core';

const props = defineProps<{
	value: string;
}>();

const { t } = useI18n();

const totalSeconds = computed(() => {
	if (!props.value) {
		return 0;
	}

	const [hours = '0', minutes = '0', seconds = '0'] = props.value.split(':');
	const total = Number(hours) * 3600 + Number(minutes) * 60 + Number(seconds);
	return Number.isFinite(total) ? Math.max(0, Math.floor(total)) : 0;
});

const { remaining, start, stop } = useCountdown(0);

watch(() => props.value, () => {
	const seconds = get(totalSeconds);
	if (seconds <= 0) {
		stop();
		return;
	}

	start(seconds);
}, { immediate: true });

const countdown = computed(() => {
	if (!props.value) {
		return '-';
	}

	const total = get(remaining);
	if (total <= 0) {
		return '';
	}

	const hours = Math.floor(total / 3600);
	const minutes = Math.floor((total % 3600) / 60);
	const seconds = total % 60;

	if (hours > 0) {
		return t('components.q-countdown.hours-minute-seconds', { hours, minutes, seconds });
	}

	if (minutes > 0) {
		return t('components.q-countdown.minutes-seconds', { minutes, seconds });
	}

	return t('components.q-countdown.seconds', { seconds });
});
</script>
