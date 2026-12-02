<template>
	<QCardDialog
		min-width="50vw"
		max-width="50vw"
		:name="DialogType.MediaSelectionDialog"
		:loading="applying"
		@closed="closed$.next()"
		@opened="onOpen()">
		<template #title>
			{{
				$t('components.media-selection-dialog.title', {
					min: selectedRange.min,
					max: selectedRange.max,
				})
			}}
		</template>
		<!--	Help text	-->
		<template #default>
			<div class="media-selection-content">
				<p
					v-if="loadError"
					role="alert">
					{{ $t('components.media-selection-dialog.load-error') }}
				</p>
				<QRow
					justify="center"
					align="center"
					class="q-pt-lg">
					<QCol
						cols="11"
						class="q-my-md">
						<q-range
							v-model="selectedRange"
							:min="1"
							:max="mediaOverviewStore.totalCount"
							:step="1"
							track-size="5px"
							thumb-size="35px"
							label-always
							drag-range
							color="red" />
					</QCol>
				</QRow>
				<QRow
					justify="between"
					class="media-selection-adjustments">
					<QCol
						v-for="column in rangeFields"
						:key="column"
						cols="auto"
						class="media-selection-adjustment q-mx-xs">
						<table>
							<tbody>
								<tr>
									<td colspan="2">
										<q-input
											v-model.number="selectedRange[column]"
											type="number"
											outlined
											style="max-width: 200px" />
									</td>
								</tr>
								<tr
									v-for="index in [1, 10, 100, 1000, 10000]"
									:key="index">
									<td>
										<BaseButton
											:label="`-${index}`"
											block
											@click="adjustValue(column, -1 * index)" />
									</td>
									<td>
										<BaseButton
											:label="`+${index}`"
											block
											@click="adjustValue(column, index)" />
									</td>
								</tr>
							</tbody>
						</table>
					</QCol>
				</QRow>
			</div>
		</template>
		<!--	Close action	-->
		<template #actions="{ close }">
			<QRow justify="between">
				<QCol cols="2">
					<BaseButton
						:label="$t('general.commands.close')"
						block
						@click="close" />
				</QCol>
				<QCol cols="2">
					<BaseButton
						:label="$t('general.commands.set-selection')"
						:disable="!validRange || applying"
						cy="apply-media-selection-range"
						color="positive"
						block
						@click="setSelection(close)" />
				</QCol>
			</QRow>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { finalize, Subject, takeUntil } from 'rxjs';
import { DialogType } from '@enums';
import { useMediaOverviewStore } from '@store';
import { clamp } from 'lodash-es';

type RangeField = typeof rangeFields[number];

const rangeFields = ['min', 'max'] as const;

const selectedRange = ref({
	min: 1,
	max: 1,
});

const mediaOverviewStore = useMediaOverviewStore();

const applying = ref(false);
const loadError = ref(false);
const closed$ = new Subject<void>();
const validRange = computed(() => {
	const { min, max } = get(selectedRange);
	return Number.isSafeInteger(min) && Number.isSafeInteger(max) && min >= 1 && min <= max && max <= mediaOverviewStore.totalCount;
});

function adjustValue(type: RangeField, value: number) {
	let minValue = 1;
	let maxValue = mediaOverviewStore.totalCount;
	switch (type) {
		case 'min':
			minValue = 1;
			maxValue = get(selectedRange).max;
			break;
		case 'max':
			minValue = get(selectedRange).min;
			maxValue = mediaOverviewStore.totalCount;
			break;
	}
	get(selectedRange)[type] = clamp(get(selectedRange)[type] + value, minValue, maxValue);
}
function setSelection(close: () => void) {
	if (get(applying) || !get(validRange)) return;
	set(applying, true);
	set(loadError, false);
	const { min, max } = get(selectedRange);
	useSubscription(mediaOverviewStore.setSelectionRange(min, max).pipe(takeUntil(closed$), finalize(() => set(applying, false))).subscribe((ok) => {
		if (ok) close();
		else set(loadError, true);
	}));
}
function onOpen(): void {
	set(loadError, false);
	set(selectedRange, {
		min: 1,
		max: mediaOverviewStore.totalCount,
	});
}
</script>

<style lang="scss">
@media (max-width: $breakpoint-xs-max) {
  .media-selection-adjustments {
    gap: 0.5rem;
  }

  .media-selection-adjustment table {
    width: 100%;
  }
}

@media (max-width: $breakpoint-xs-max) {
  .media-selection-adjustments {
    flex-direction: column;
  }

  .media-selection-adjustment {
    width: 100%;
    max-width: 100%;
    margin-inline: 0;

    .q-field {
      max-width: none !important;
    }

    .q-btn {
      min-height: 44px;
    }
  }
}
</style>
