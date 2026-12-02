<template>
	<div>
		<div
			v-if="loading && startupComplete"
			class="page-load-overlay">
			<Logo
				:size="256"
				class="page-load-overlay-logo" />
		</div>
		<!-- Page Content -->
		<div v-show="!loading">
			<slot />
		</div>
	</div>
</template>

<script setup lang="ts">
const props = withDefaults(defineProps<{ loading?: boolean }>(), {
	loading: true,
});

const startupComplete = ref(false);
// Nuxt normally removes the HTML splash when Vue mounts, before the startup API calls finish.
const releaseSplash = useNuxtApp().deferHydration();
onScopeDispose(releaseSplash);
watch(() => props.loading, (loading) => {
	if (loading) return;
	startupComplete.value = true;
	void releaseSplash();
}, { flush: 'post' });
</script>

<style>
.page-load-overlay {
  z-index: 1;
  position: fixed;
  inset: 0;
  display: flex;
  justify-content: center;
  flex-direction: column;
  align-items: center;
  padding: 1rem;
  text-align: center;
}

.page-load-overlay-logo {
  width: 256px;
  height: 256px;
  animation: rotate-animation 3s cubic-bezier(0.25, 0.46, 0.45, 0.94) infinite;
  margin: 0 auto;
}

@media (prefers-reduced-motion: reduce) {
  .page-load-overlay-logo {
    animation: none;
  }
}

@keyframes rotate-animation {
  from {
    transform: rotateY(0deg);
  }

  to {
    transform: rotateY(359deg);
  }
}
</style>
