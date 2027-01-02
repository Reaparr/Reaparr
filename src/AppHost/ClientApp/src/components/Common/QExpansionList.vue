<template>
	<q-list>
		<template v-for="(item, index) in items">
			<!-- Grouped items -->
			<q-expansion-item
				v-if="item.children && item.children.length > 0"
				:key="`true-${index}`"
				group="expansion"
				:icon="item.icon"
				:label="item.title"
				expand-icon="mdi-chevron-down">
				<q-item
					v-for="(child, j) in item.children"
					:key="j"
					v-ripple
					clickable
					:to="child.link"
					active-class="text-red">
					<q-item-section avatar>
						<q-icon :name="child.icon" />
					</q-item-section>
					<q-item-section>{{ child.title }}</q-item-section>
					<q-item-section
						v-if="child.warning"
						side>
						<span
							role="img"
							:data-cy="child.warning.cy"
							:aria-label="child.warning.label"
							class="navigation-warning">
							<q-icon name="mdi-alert" size="sm" />
							<q-tooltip>{{ child.warning.label }}</q-tooltip>
						</span>
					</q-item-section>
				</q-item>
			</q-expansion-item>
			<!-- Single item  -->
			<q-item
				v-else
				:key="`false-${index}`"
				v-ripple
				clickable
				:to="item.link">
				<q-item-section avatar>
					<q-icon :name="item.icon" />
				</q-item-section>
				<q-item-section>{{ item.title }}</q-item-section>
				<!-- Badge -->
				<q-item-section
					v-if="item && item.type === 'badge'"
					side>
					<QGlowChip
						v-if="item.count && item.count > 0"
						color="primary"
						:value="item.count" />
				</q-item-section>
			</q-item>
		</template>
	</q-list>
</template>

<script setup lang="ts">
import type { QExpansionListProps } from '@interfaces/components/QExpansionListProps';

withDefaults(defineProps<{ items?: QExpansionListProps[] }>(), {
	items: () => [],
});
</script>

<style lang="scss" scoped>
.navigation-warning {
  color: $warning;
  filter: drop-shadow(0 0 4px currentColor);
}

.body--light .navigation-warning {
  color: $orange-10;
}
</style>
