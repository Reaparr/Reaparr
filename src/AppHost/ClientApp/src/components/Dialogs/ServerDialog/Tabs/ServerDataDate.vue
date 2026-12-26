<template>
	<tr
		:class="{ 'cursor-pointer': text }"
		:title="text ? t('components.server-dialog.tabs.server-data.toggle-date') : undefined"
		@click="text && (relative = !relative)">
		<th scope="row">
			<span>{{ label }}</span>
			<slot />
		</th>
		<td :data-cy="cy">
			<button
				v-if="text"
				type="button"
				class="server-date cursor-pointer">
				<span v-if="relative">{{ relativeTime(text) }}</span>
				<QDateTime
					v-else
					align="right"
					short-date
					:time="time"
					:text="text" />
			</button>
			<span v-else>{{ t('general.commands.unknown') }}</span>
		</td>
	</tr>
</template>

<script setup lang="ts">
defineProps<{
	label: string;
	text?: string | null;
	time?: boolean;
	cy?: string;
	relativeTime: (text: string) => string;
}>();
const { t } = useI18n();
const relative = ref(false);
</script>

<style scoped>
.server-date {
  padding: 0;
  border: 0;
  background: none;
  color: inherit;
  font: inherit;
  text-align: end;
}

tr:is(:hover, :focus-within) .server-date { text-decoration: underline dotted; }
</style>
