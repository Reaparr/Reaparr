<template>
	<q-btn
		dense
		round
		flat
		icon="mdi-bell"
		:aria-label="visibleCount ? $t('components.app-bar.notifications-count', { count: visibleCount }) : $t('components.app-bar.notifications')"
		data-cy="notifications-button"
		@click="toggleNotificationDrawer">
		<QGlowBadge
			v-if="visibleCount"
			color="positive"
			:value="visibleCount" />
	</q-btn>
</template>

<script setup lang="ts">
import { useNotificationsStore } from '@store';

const notificationsStore = useNotificationsStore();
const visibleCount = computed(() => notificationsStore.getVisibleNotifications.length);

function toggleNotificationDrawer() {
	emit('toggle');
}

const emit = defineEmits<{ (e: 'toggle'): void }>();
</script>
