<template>
	<QExpansionItem
		icon="mdi-calendar-clock"
		:label="t('components.server-download-schedule.title')"
		:data-cy="'server-download-schedule'"
		@before-show="onBeforeShow">
		<template #header>
			<div
				class="row items-center justify-between full-width q-gutter-sm"
				data-cy="server-download-schedule-toggle">
				<QItemSection>
					<QItemLabel>{{ t('components.server-download-schedule.title') }}</QItemLabel>
					<QItemLabel
						caption
						data-cy="server-download-schedule-summary">
						{{ summary }}
					</QItemLabel>
				</QItemSection>
			</div>
		</template>
		<div
			v-if="editorOpen"
			class="q-pa-md"
			data-cy="server-download-schedule-editor">
			<div class="row q-col-gutter-md">
				<div class="col-12">
					<QToggle
						:model-value="draft.enabled"
						:label="t('components.server-download-schedule.toggle')"
						data-cy="server-download-schedule-enabled"
						@update:model-value="onEnabledChanged" />
					<div class="text-caption text-grey-5 q-mt-xs">
						{{ t('components.server-download-schedule.description') }}
					</div>
					<ul class="text-caption text-grey-5 q-my-sm q-pl-md">
						<li>{{ t('components.server-download-schedule.manual-pause-help') }}</li>
						<li>{{ t('components.server-download-schedule.limits-help') }}</li>
					</ul>
				</div>
				<div class="col-12">
					<div class="text-subtitle2">
						{{ t('components.server-download-schedule.timezone-title') }}
					</div>
					<div
						class="row items-center q-gutter-sm q-mt-xs"
						data-cy="server-download-schedule-detected-timezone">
						<QSpinner
							v-if="locationLoading"
							size="1.2em" />
						<span>{{ detectedTimezoneLabel }}</span>
					</div>
					<div class="row q-col-gutter-sm q-mt-xs items-start">
						<div class="col-12 col-md-8">
							<QSelect
								:model-value="draft.timeZone"
								:options="timeZoneOptions"
								:label="t('components.server-download-schedule.timezone-override')"
								:aria-label="t('components.server-download-schedule.timezone-override')"
								:hint="t('components.server-download-schedule.timezone-help')"
								:placeholder="draft.timeZone === null ? t('components.server-download-schedule.timezone-auto') : t('components.server-download-schedule.timezone-search')"
								outlined
								dense
								use-input
								input-debounce="0"
								clearable
								data-cy="server-download-schedule-timezone"
								@filter="onTimeZoneFilter"
								@update:model-value="onTimeZoneChanged" />
						</div>
						<div class="col-12 col-md-4">
							<QBtn
								flat
								no-caps
								color="primary"
								icon="mdi-refresh"
								:label="t('components.server-download-schedule.timezone-use-auto')"
								:disable="!effectiveDetectedTimeZone"
								data-cy="server-download-schedule-timezone-auto"
								@click="resetToAutomatic" />
						</div>
					</div>
				</div>
				<div class="col-12">
					<div class="row items-center justify-between q-gutter-sm">
						<div class="text-subtitle2">
							{{ t('components.server-download-schedule.windows') }}
						</div>
						<QBtn
							outline
							no-caps
							color="primary"
							icon="mdi-plus"
							:label="t('components.server-download-schedule.add-window')"
							data-cy="server-download-schedule-add-window"
							@click="addWindow" />
					</div>
					<div
						v-if="draft.windows.length === 0"
						class="text-caption text-grey-5 q-mt-sm">
						{{ t('components.server-download-schedule.windows-empty') }}
					</div>
					<div
						v-for="(windowItem, index) in draft.windows"
						:key="windowItem.id"
						class="background-md rounded-borders q-pa-sm q-mt-sm"
						:data-cy="`server-download-schedule-window-${index}`">
						<div class="row items-center justify-between q-gutter-sm q-mb-xs">
							<strong>{{ t('components.server-download-schedule.window', { index: index + 1 }) }}</strong>
							<QBtn
								flat
								dense
								no-caps
								color="negative"
								icon="mdi-delete-outline"
								:label="t('components.server-download-schedule.remove')"
								:aria-label="t('components.server-download-schedule.remove-window', { index: index + 1 })"
								:data-cy="`server-download-schedule-window-${index}-remove`"
								@click="removeWindow(index)" />
						</div>
						<div class="row q-col-gutter-sm">
							<div class="col-12 col-md-6">
								<QSelect
									:model-value="windowItem.days"
									:options="weekdayOptions"
									:label="t('components.server-download-schedule.days')"
									:aria-label="`${t('components.server-download-schedule.days')} ${t('components.server-download-schedule.window', { index: index + 1 })}`"
									multiple
									emit-value
									map-options
									use-chips
									outlined
									dense
									:error="showValidation && hasDaysError(windowItem)"
									:data-cy="`server-download-schedule-window-${index}-days`"
									@update:model-value="onDaysChanged(windowItem, $event)">
									<template #selected-item="scope">
										<QGlowChip
											:value="scope.opt.label"
											removable
											class="no-shadow"
											:tabindex="scope.tabindex"
											@remove="scope.removeAtIndex(scope.index)" />
									</template>
								</QSelect>
							</div>
							<div class="col-6 col-md-3">
								<QInput
									v-model="windowItem.from"
									outlined
									dense
									maxlength="5"
									inputmode="numeric"
									autocomplete="off"
									:placeholder="t('components.server-download-schedule.time-placeholder')"
									:label="t('components.server-download-schedule.from')"
									:aria-label="`${t('components.server-download-schedule.from')} ${t('components.server-download-schedule.window', { index: index + 1 })}`"
									:error="showValidation && hasFromError(windowItem)"
									:data-cy="`server-download-schedule-window-${index}-from`" />
							</div>
							<div class="col-6 col-md-3">
								<QInput
									v-model="windowItem.until"
									outlined
									dense
									maxlength="5"
									inputmode="numeric"
									autocomplete="off"
									:placeholder="t('components.server-download-schedule.time-placeholder')"
									:label="t('components.server-download-schedule.until')"
									:aria-label="`${t('components.server-download-schedule.until')} ${t('components.server-download-schedule.window', { index: index + 1 })}`"
									:error="showValidation && hasUntilError(windowItem)"
									:data-cy="`server-download-schedule-window-${index}-until`" />
							</div>
						</div>
					</div>
					<div class="text-caption text-grey-5 q-mt-sm">
						{{ t('components.server-download-schedule.time-help') }}
					</div>
				</div>
				<div
					v-if="showValidation && validationErrors.length"
					class="col-12">
					<QAlert
						color="negative"
						text-color="white"
						role="alert"
						data-cy="server-download-schedule-errors">
						<ul class="q-my-none q-pl-md">
							<li
								v-for="error in validationErrors"
								:key="error">
								{{ error }}
							</li>
						</ul>
					</QAlert>
				</div>
				<div class="col-12 row items-center q-gutter-sm">
					<QBtn
						color="primary"
						no-caps
						:loading="saving"
						:disable="saving"
						:label="saving ? t('components.server-download-schedule.saving') : t('components.server-download-schedule.save')"
						data-cy="server-download-schedule-save"
						@click="saveSchedule" />
				</div>
				<div
					v-if="saveSucceeded"
					class="col-12">
					<QAlert
						color="positive"
						text-color="white"
						role="status"
						data-cy="server-download-schedule-saved">
						{{ t('components.server-download-schedule.saved') }}
					</QAlert>
				</div>
				<div
					v-if="saveFailed"
					class="col-12">
					<QAlert
						color="negative"
						text-color="white"
						role="alert"
						data-cy="server-download-schedule-save-error">
						{{ t('components.server-download-schedule.save-error') }}
					</QAlert>
				</div>
			</div>
		</div>
	</QExpansionItem>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { catchError, finalize, of } from 'rxjs';
import { useServerStore, useSettingsStore } from '@store';
import type { PlexServerDTO, ServerDownloadSchedule, ServerDownloadWindow } from '@dto';

interface DraftWindow {
	id: number;
	days: number[];
	from: string;
	until: string;
}

interface DraftSchedule {
	enabled: boolean;
	timeZone: string | null;
	windows: DraftWindow[];
}

const props = defineProps<{
	plexServer: PlexServerDTO;
}>();

const emit = defineEmits<{
	saved: [];
}>();

const settingsStore = useSettingsStore();
const serverStore = useServerStore();
const { t } = useI18n();

const allTimeZones = [...new Set(['UTC', ...Intl.supportedValuesOf('timeZone')])].sort((a, b) => a.localeCompare(b));
const knownTimeZoneSet = new Set(allTimeZones);

let nextWindowId = 1;
const draft = reactive(createDraft());

function createDraft(): DraftSchedule {
	const saved = settingsStore.getServerSettings(props.plexServer.machineIdentifier)?.downloadSchedule;
	return {
		enabled: saved?.enabled ?? false,
		timeZone: saved?.timeZone ?? null,
		windows: (saved?.windows ?? []).map((window) => ({
			id: nextWindowId++,
			days: [...window.days],
			from: formatMinutes(window.fromMinute),
			until: formatMinutes(window.untilMinute),
		})),
	};
}

const editorOpen = ref(false);
const showValidation = ref(false);
const saving = ref(false);
const saveSucceeded = ref(false);
const saveFailed = ref(false);
const locationRequested = ref(false);
const locationLoading = ref(false);
const detectedTimeZone = ref<string | null>(null);
const timeZoneFilter = ref('');

const weekdayOptions = computed(() => [
	t('components.download-schedule.monday'), t('components.download-schedule.tuesday'), t('components.download-schedule.wednesday'),
	t('components.download-schedule.thursday'), t('components.download-schedule.friday'), t('components.download-schedule.saturday'), t('components.download-schedule.sunday'),
].map((label, index) => ({ value: index + 1, label })));

const summary = computed(() => draft.enabled
	? t('components.server-download-schedule.summary-enabled', { count: draft.windows.length })
	: t('components.server-download-schedule.summary-disabled'));

const effectiveDetectedTimeZone = computed<string | null>(() => {
	if (settingsStore.shouldMaskServerNames) return null;
	const detected = get(detectedTimeZone);
	return isKnownTimeZone(detected) ? detected : null;
});

const detectedTimezoneLabel = computed(() => {
	if (get(locationLoading)) return t('components.server-download-schedule.timezone-loading');
	if (settingsStore.shouldMaskServerNames) return t('components.server-download-schedule.timezone-masked');
	const detected = get(effectiveDetectedTimeZone);
	if (detected) return t('components.server-download-schedule.timezone-detected', { timezone: detected });
	return t('components.server-download-schedule.timezone-unavailable');
});

const timeZoneOptions = computed<string[]>(() => {
	const filter = get(timeZoneFilter).trim().toLowerCase();
	const extras = [get(effectiveDetectedTimeZone), draft.timeZone]
		.filter((zone): zone is string => zone !== null && !knownTimeZoneSet.has(zone));
	const options = extras.length ? [...new Set([...allTimeZones, ...extras])].sort((a, b) => a.localeCompare(b)) : allTimeZones;
	if (!filter) return options;
	return options.filter((zone) => zone.toLowerCase().includes(filter));
});

const validationErrors = computed<string[]>(() => {
	const errors: string[] = [];
	const override = draft.timeZone;
	if (draft.enabled) {
		if (override) {
			if (!isKnownTimeZone(override)) errors.push(t('components.server-download-schedule.error-timezone-invalid'));
		} else if (!get(effectiveDetectedTimeZone)) {
			errors.push(t('components.server-download-schedule.error-timezone-required'));
		}
		if (draft.windows.length === 0) errors.push(t('components.server-download-schedule.error-window-required'));
	} else if (override && !isKnownTimeZone(override)) {
		errors.push(t('components.server-download-schedule.error-timezone-invalid'));
	}

	draft.windows.forEach((windowItem, index) => {
		const number = index + 1;
		if (windowItem.days.length === 0) {
			errors.push(t('components.server-download-schedule.error-days-required', { index: number }));
		}
		const from = parseMinute(windowItem.from, false);
		const until = parseMinute(windowItem.until, true);
		if (from === null) {
			errors.push(t('components.server-download-schedule.error-from-invalid', { index: number }));
		}
		if (until === null) {
			errors.push(t('components.server-download-schedule.error-until-invalid', { index: number }));
		}
		if (from !== null && until !== null && from === until) {
			errors.push(t('components.server-download-schedule.error-equal-times', { index: number }));
		}
	});
	return errors;
});

watch(draft, () => {
	if (get(saving)) return;
	set(saveSucceeded, false);
	set(saveFailed, false);
}, { deep: true });

function isKnownTimeZone(value: string | null | undefined): value is string {
	if (!value) return false;
	if (knownTimeZoneSet.has(value)) return true;
	try {
		new Intl.DateTimeFormat('en-US', { timeZone: value }).format();
		return true;
	} catch {
		return false;
	}
}

function formatMinutes(minute: number): string {
	const hours = Math.floor(minute / 60);
	const minutes = minute % 60;
	return `${String(hours).padStart(2, '0')}:${String(minutes).padStart(2, '0')}`;
}

function parseMinute(value: string, allowEndOfDay: boolean): number | null {
	const trimmed = value.trim();
	if (allowEndOfDay && trimmed === '24:00') return 1440;
	const match = /^([01]\d|2[0-3]):([0-5]\d)$/.exec(trimmed);
	if (!match) return null;
	return Number(match[1]) * 60 + Number(match[2]);
}

function hasDaysError(windowItem: DraftWindow): boolean {
	return windowItem.days.length === 0;
}

function hasFromError(windowItem: DraftWindow): boolean {
	const from = parseMinute(windowItem.from, false);
	const until = parseMinute(windowItem.until, true);
	return from === null || (until !== null && from === until);
}

function hasUntilError(windowItem: DraftWindow): boolean {
	const from = parseMinute(windowItem.from, false);
	const until = parseMinute(windowItem.until, true);
	return until === null || (from !== null && until === from);
}

function onBeforeShow(): void {
	set(editorOpen, true);
	if (get(locationRequested) || settingsStore.shouldMaskServerNames) return;
	set(locationRequested, true);
	set(locationLoading, true);
	useSubscription(serverStore.getServerLocation(props.plexServer.id).pipe(
		catchError(() => of(null)),
		finalize(() => set(locationLoading, false)),
	).subscribe((result) => {
		const zone = result?.isSuccess ? result.value?.timeZone : null;
		set(detectedTimeZone, isKnownTimeZone(zone) ? zone : null);
	}));
}

function onEnabledChanged(value: boolean): void {
	draft.enabled = Boolean(value);
	if (value) set(showValidation, true);
}

function onTimeZoneFilter(value: string, update: (callback: () => void) => void): void {
	update(() => set(timeZoneFilter, value));
}

function onTimeZoneChanged(value: string | null | undefined): void {
	draft.timeZone = typeof value === 'string' && value.length > 0 ? value : null;
	set(timeZoneFilter, '');
}

function resetToAutomatic(): void {
	if (!get(effectiveDetectedTimeZone)) return;
	draft.timeZone = null;
	set(timeZoneFilter, '');
}

function onDaysChanged(windowItem: DraftWindow, value: unknown): void {
	if (!Array.isArray(value)) return;
	windowItem.days = value.filter((day): day is number => typeof day === 'number').sort((a, b) => a - b);
}

function addWindow(): void {
	draft.windows.push({
		id: nextWindowId++,
		days: [1],
		from: '00:00',
		until: '06:00',
	});
}

function removeWindow(index: number): void {
	draft.windows.splice(index, 1);
}

function buildSchedule(): ServerDownloadSchedule {
	const windows: ServerDownloadWindow[] = draft.windows.map((windowItem) => ({
		days: [...windowItem.days].sort((a, b) => a - b),
		fromMinute: parseMinute(windowItem.from, false) ?? 0,
		untilMinute: parseMinute(windowItem.until, true) ?? 0,
	}));
	return {
		enabled: draft.enabled,
		timeZone: draft.timeZone,
		windows,
	};
}

function saveSchedule(): void {
	set(showValidation, true);
	if (get(saving) || get(validationErrors).length > 0) return;

	const schedule = buildSchedule();
	set(saveSucceeded, false);
	set(saveFailed, false);
	set(saving, true);
	useSubscription(settingsStore.saveServerDownloadSchedule(props.plexServer.machineIdentifier, schedule).pipe(
		catchError(() => of(false)),
		finalize(() => set(saving, false)),
	).subscribe((success) => {
		if (success) {
			set(saveSucceeded, true);
			emit('saved');
		} else set(saveFailed, true);
	}));
}
</script>
