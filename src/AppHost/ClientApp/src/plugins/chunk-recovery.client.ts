import { defineNuxtPlugin, useRouter, useRuntimeConfig } from '#app';

export default defineNuxtPlugin((nuxtApp) => {
	const router = useRouter();
	const { buildId, baseURL } = useRuntimeConfig().app;
	const key = `reaparr:chunk-recovery:${baseURL}`;
	let navigating = false;

	// Nuxt already retries failed route imports at the intended destination.
	router.beforeEach(() => {
		navigating = true;
	});
	router.afterEach(() => {
		navigating = false;
	});
	router.onError(() => {
		navigating = false;
	});

	nuxtApp.hook('app:chunkError', () => {
		if (navigating || !navigator.onLine) return;
		try {
			if (sessionStorage.getItem(key) === buildId) return;
			sessionStorage.setItem(key, buildId);
		} catch {
			// Without a durable guard, a broken chunk could cause an endless reload loop.
			return;
		}
		window.location.reload();
	});
});
