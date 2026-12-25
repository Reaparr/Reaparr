<template>
	<QCol cols="auto">
		<BaseButton
			:cy="`resume-server-${plexServerId}`"
			icon="mdi-play"
			:label="t('components.server-download-status.resume')"
			:aria-label="t('components.downloads-table.toggle-server', { action: t('components.server-download-status.resume'), serverName: serverStore.getServerName(plexServerId) })"
			:disabled="resuming"
			:loading="resuming"
			@click.stop="resume" />
	</QCol>
</template>

<script setup lang="ts">
import { finalize } from 'rxjs';
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { useServerStore } from '@store';
import { showErrorNotification } from '@composables';

const props = defineProps<{
	plexServerId: number;
}>();

const { t } = useI18n();
const serverStore = useServerStore();

const resuming = ref(false);

function resume(): void {
	if (get(resuming)) return;
	set(resuming, true);
	useSubscription(serverStore.setServerPaused(props.plexServerId, false)
		.pipe(finalize(() => set(resuming, false)))
		.subscribe((result) => {
			if (!result.isSuccess) {
				showErrorNotification(t('components.server-download-status.resume-failed', { serverName: serverStore.getServerName(props.plexServerId) }), 5000);
			}
		}));
}
</script>
