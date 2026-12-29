<template>
	<q-chip
		:clickable="clickable"
		:color="color"
		:size="size ?? 'md'"
		:icon="icon"
		:dense="dense"
		class="q-glow-chip"
		:class="{ 'q-glow-chip--background': hasBackground, 'q-glow-chip--default': !size && !dense }"
		:data-cy="cy"
		outline>
		<QText
			bold="medium"
			:text-color="textColor"
			:value="value" />
		<q-tooltip
			v-if="tooltip"
			anchor="top middle"
			self="bottom middle">
			{{ tooltip }}
		</q-tooltip>
	</q-chip>
</template>

<script lang="ts" setup>
import type { NamedColor } from 'quasar';

withDefaults(defineProps<{
	value: string | number;
	color?: NamedColor;
	textColor?: NamedColor;
	size?: string;
	icon?: string;
	dense?: boolean;
	clickable?: boolean;
	hasBackground?: boolean;
	cy?: string;
	tooltip?: string;
}>(), {
	color: 'primary',
	dense: false,
	clickable: false,
	hasBackground: false,
	cy: undefined,
});
</script>

<style lang="scss">
@use '@/assets/scss/variables' as *;

.q-chip.q-glow-chip {
  border-width: 2px;
  box-shadow: 0 0 10px 2px currentColor;

  &--default {
    min-height: 32px;
    padding-inline: 14px;
  }

  &--background {
    background-color: $dark-xl-background-color !important;
  }
}
</style>
