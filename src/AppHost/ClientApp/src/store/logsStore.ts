import Log from 'consola';
import { acceptHMRUpdate, defineStore } from 'pinia';
import { computed, reactive, shallowRef, toRefs, triggerRef } from 'vue';
import type { Observable, Subscription } from 'rxjs';
import { catchError, map, of, tap } from 'rxjs';
import type { ISetupResult } from '@interfaces';
import { StoreNames } from '@interfaces';
import { cloneDeep } from 'lodash-es';
import { useSignalrStore } from '@store';
import type { LiveLogEventDTO } from '@dto';
import { LogSeverity, SortDirection } from '@dto';
import { debugApi } from '@api';

interface ILogsStoreState {
	searchText: string;
	sortDirection: SortDirection;
	selectedLevels: LogSeverity[];
}

export const useLogsStore = defineStore(StoreNames.LogsStore, () => {
	const defaultState: ILogsStoreState = {
		searchText: '',
		sortDirection: SortDirection.Asc,
		selectedLevels: [LogSeverity.Verbose, LogSeverity.Debug, LogSeverity.Information, LogSeverity.Warning, LogSeverity.Error, LogSeverity.Fatal],
	};

	const state = reactive<ILogsStoreState>(cloneDeep(defaultState));
	const maxEntries = 10_000;
	const logs = shallowRef<LiveLogEventDTO[]>([]);
	let liveSubscription: Subscription | undefined;
	const signalrStore = useSignalrStore();
	const telemetry = useTelemetry();

	function levelClass(level: LogSeverity): string {
		return `live-log-viewer__row--${level.toString().toLowerCase()}`;
	}

	const actions = {
		setup(): Observable<ISetupResult> {
			liveSubscription?.unsubscribe();
			liveSubscription = signalrStore.getLogEvents().pipe(
				tap((entry) => {
					const entries = logs.value;
					if (entries.length && entry.sequence <= entries[entries.length - 1]!.sequence) {
						mergeSnapshot([entry]);
						return;
					}
					if (entries.length === maxEntries) entries.shift();
					entries.push(entry);
					triggerRef(logs);
				}),
			).subscribe();

			return actions.refreshLogs().pipe(
				map((result) => ({ name: StoreNames.LogsStore, isSuccess: result.isSuccess })),
				catchError((error) => {
					Log.error('Failed to load cached logs', error);
					return of({ name: StoreNames.LogsStore, isSuccess: false });
				}),
			);
		},
		refreshLogs() {
			return debugApi.getAllLogsEndpoint().pipe(
				tap((result) => {
					if (result.isSuccess) {
						mergeSnapshot(result.value ?? []);
					}
				}),
			);
		},
		clearLogs(): void {
			telemetry.logsCleared();
			logs.value = [];
		},
		clearSearch(): void {
			telemetry.logSearchCleared();
			state.searchText = '';
		},
		setSearch(value: string): void {
			state.searchText = value;
			if (value.trim()) {
				telemetry.logSearchRequested();
			}
		},
		setSelectedLevels(value: LogSeverity[]): void {
			state.selectedLevels = value;
			telemetry.logLevelsChanged(value.length);
		},
		toggleSortDirection() {
			state.sortDirection = state.sortDirection === SortDirection.Asc ? SortDirection.Desc : SortDirection.Asc;
			telemetry.logSortChanged(state.sortDirection);
		},
		$reset(): void {
			liveSubscription?.unsubscribe();
			Object.assign(state, cloneDeep(defaultState));
			logs.value = [];
		},
	};

	const levelCounts = computed(() => {
		const counts = new Map<LogSeverity, number>();
		for (const { level } of logs.value) counts.set(level, (counts.get(level) ?? 0) + 1);
		return counts;
	});

	const getters = {
		getLogs: computed((): LiveLogEventDTO[] => {
			const query = state.searchText.trim().toLowerCase();
			const levels = new Set(state.selectedLevels);
			const filteredLogs = !query && defaultState.selectedLevels.every((level) => levels.has(level))
				? logs.value.slice()
				: logs.value.filter((entry) => levels.has(entry.level) && (
						!query || entry.message.toLowerCase().includes(query) || entry.exception?.toLowerCase().includes(query)
					));
			return state.sortDirection === SortDirection.Desc ? filteredLogs.reverse() : filteredLogs;
		}),
		levelCount: (value: LogSeverity): number => levelCounts.value.get(value) ?? 0,
	};

	function mergeSnapshot(entries: LiveLogEventDTO[]): void {
		const bySequence = new Map(logs.value.map((entry) => [entry.sequence, entry]));
		for (const entry of entries) bySequence.set(entry.sequence, entry);
		const merged = [...bySequence.values()].sort((left, right) => left.sequence - right.sequence);
		logs.value = merged.length > maxEntries ? merged.slice(-maxEntries) : merged;
	}

	return {
		...toRefs(state),
		logs,
		maxEntries,
		...actions,
		...getters,
		levelClass,
	};
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useLogsStore, import.meta.hot));
}
