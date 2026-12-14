import { get, useLocalStorage } from '@vueuse/core';
import { partition } from 'lodash-es';
import type { MaybeRefOrGetter } from 'vue';
import { MediaMetaDataTypes } from '@enums';

export interface IMediaFilterOption {
	id: number | string;
	name: string;
}

const STORAGE_KEY = 'reaparr:media-filter-favorites';

export function useMediaFilterFavorites(category: MaybeRefOrGetter<MediaMetaDataTypes>) {
	const favorites = useLocalStorage(STORAGE_KEY, new Set<string>(), { writeDefaults: false });

	const prefix = computed(() => {
		const active = toValue(category);
		return [MediaMetaDataTypes.AudioLanguage, MediaMetaDataTypes.SubtitleLanguage, MediaMetaDataTypes.LyricsLanguage].includes(active)
			? 'language:'
			: `${active}:name:`;
	});

	const favoriteValues = computed(() => {
		const currentPrefix = get(prefix);
		const values = new Set<string>();
		for (const key of get(favorites)) {
			if (key.startsWith(currentPrefix)) {
				values.add(key.slice(currentPrefix.length));
			}
		}
		return values;
	});

	function favoriteValue({ id, name }: IMediaFilterOption): string {
		return typeof id === 'string' ? id : name;
	}

	function isFavorite(option: IMediaFilterOption): boolean {
		return get(favoriteValues).has(favoriteValue(option));
	}

	function toggleFavorite(option: IMediaFilterOption): void {
		const saved = get(favorites);
		const key = get(prefix) + favoriteValue(option);
		if (!saved.delete(key)) {
			saved.add(key);
		}
	}

	function pinFavorites(options: IMediaFilterOption[]): IMediaFilterOption[] {
		const saved = get(favoriteValues);
		if (!saved.size) {
			return options;
		}
		const [pinned, rest] = partition(options, (option) => saved.has(favoriteValue(option)));
		return pinned.concat(rest);
	}

	return {
		isFavorite,
		toggleFavorite,
		pinFavorites,
	};
}
