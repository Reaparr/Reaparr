<template>
	<div
		v-if="summary"
		class="server-queue-summary row items-center"
		:class="{ 'server-queue-summary--compact': compact }"
		:data-cy="`server-queue-summary-${serverId}`">
		<span
			v-if="compact"
			role="img"
			:aria-label="downloaded">{{ sizes.received }} / {{ sizes.total }}</span>
		<span v-else>{{ downloaded }}</span>
		<span
			tabindex="0"
			:class="{ 'text-positive': complete }"
			:aria-description="t('components.downloads-table.queue.tooltip')"
			@focus="tooltip?.show()"
			@blur="tooltip?.hide()"
			@keydown.esc="tooltip?.hide()">
			{{ eta }}
			<QTooltip ref="tooltip" max-width="20rem">
				{{ t('components.downloads-table.queue.tooltip') }}
			</QTooltip>
		</span>
	</div>
</template>

<script setup lang="ts">
import { get } from '@vueuse/core';
import type { QTooltip } from 'quasar';
import prettyBytes from 'pretty-bytes';
import { useDownloadStore } from '@store';

const props = defineProps<{ serverId: number; compact?: boolean }>();
const { t, locale } = useI18n();
const downloadStore = useDownloadStore();
const tooltip = ref<QTooltip>();
const summary = computed(() => downloadStore.getServerQueueSummary(props.serverId));
const sizes = computed(() => {
	const queue = get(summary);
	const options = { locale: get(locale) };
	return {
		received: prettyBytes(queue?.received ?? 0, options),
		total: prettyBytes(queue?.total ?? 0, options),
	};
});
const downloaded = computed(() => t('components.downloads-table.queue.downloaded', get(sizes)));
const complete = computed(() => {
	const queue = get(summary);
	return queue && queue.total > 0 && queue.received === queue.total;
});
const units = computed(() => {
	const format = (unit: string) => new Intl.NumberFormat(get(locale), { style: 'unit', unit, unitDisplay: 'narrow' }).format;
	return { hours: format('hour'), minutes: format('minute'), seconds: format('second') };
});
const eta = computed(() => {
	const queue = get(summary);
	if (get(complete)) return t('components.downloads-table.queue.complete');
	if (!queue?.seconds) return t('components.downloads-table.queue.unknown');
	const { hours, minutes, seconds } = get(units);
	const h = Math.floor(queue.seconds / 3600);
	const m = Math.floor(queue.seconds / 60) % 60;
	const s = queue.seconds % 60;
	const time = h ? [hours(h), m && minutes(m)] : [m && minutes(m), s && seconds(s)];
	const formatted = time.filter(Boolean).join(' ');
	return queue.ifResumed
		? t('components.downloads-table.queue.if-resumed', { time: formatted })
		: t('components.downloads-table.queue.eta', { time: formatted });
});
</script>

<style lang="scss">
.server-queue-summary {
  gap: 0.125rem 1rem;
  font-variant-numeric: tabular-nums;
  max-width: 100%;
  overflow-wrap: anywhere;

  &--compact {
    gap: 0.125rem 0.625rem;
    font-size: 0.8125rem;
    line-height: 1.3;
  }
}
</style>
