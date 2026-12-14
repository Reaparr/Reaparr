import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { nextTick, ref } from 'vue';
import { set } from '@vueuse/core';
import { useMediaFilterFavorites } from '@composables';
import { MediaMetaDataTypes } from '@enums';

function createMemoryStorage(): Storage {
	const store = new Map<string, string>();
	return {
		get length() {
			return store.size;
		},
		clear: () => store.clear(),
		getItem: (key) => store.get(key) ?? null,
		key: (index) => Array.from(store.keys())[index] ?? null,
		removeItem: (key) => {
			store.delete(key);
		},
		setItem: (key, value) => {
			store.set(key, String(value));
		},
	};
}

describe('useMediaFilterFavorites()', () => {
	beforeEach(() => {
		vi.stubGlobal('localStorage', createMemoryStorage());
	});

	afterEach(() => {
		vi.unstubAllGlobals();
	});

	test('Should share language favorites across audio and subtitle menus while keeping other categories separate', () => {
		// Arrange
		const category = ref(MediaMetaDataTypes.AudioLanguage);
		const { isFavorite, toggleFavorite, pinFavorites } = useMediaFilterFavorites(category);
		const languages = [
			{ id: 'eng', name: 'English' },
			{ id: 'nld', name: 'Dutch' },
		];

		// Act
		toggleFavorite(languages[1]!);
		set(category, MediaMetaDataTypes.SubtitleLanguage);

		// Assert
		expect(isFavorite(languages[1]!)).toBe(true);
		expect(pinFavorites(languages).map((option) => option.id)).toEqual(['nld', 'eng']);
		set(category, MediaMetaDataTypes.LyricsLanguage);
		expect(isFavorite(languages[1]!)).toBe(true);

		// Act
		set(category, MediaMetaDataTypes.Genres);

		// Assert
		expect(isFavorite({ id: 1, name: 'Dutch' })).toBe(false);
	});

	test('Should pin non-language options by name so favorites survive re-synced IDs and unpin when toggled off', async () => {
		// Arrange
		const category = ref(MediaMetaDataTypes.Roles);
		const first = useMediaFilterFavorites(category);
		const initialRoles = [
			{ id: 1, name: 'Ada' },
			{ id: 2, name: 'Zoe' },
		];

		// Act
		first.toggleFavorite(initialRoles[1]!);
		await nextTick();
		const reloaded = useMediaFilterFavorites(category);
		const resyncedRoles = [
			{ id: 99, name: 'Ada' },
			{ id: 1, name: 'Zoe' },
		];

		// Assert
		expect(reloaded.isFavorite(resyncedRoles[1]!)).toBe(true);
		expect(reloaded.isFavorite(resyncedRoles[0]!)).toBe(false);
		expect(reloaded.pinFavorites(resyncedRoles).map((option) => option.name)).toEqual(['Zoe', 'Ada']);

		// Act
		reloaded.toggleFavorite(resyncedRoles[1]!);

		// Assert
		expect(reloaded.isFavorite(resyncedRoles[1]!)).toBe(false);
		expect(reloaded.pinFavorites(resyncedRoles).map((option) => option.name)).toEqual(['Ada', 'Zoe']);
	});
});
