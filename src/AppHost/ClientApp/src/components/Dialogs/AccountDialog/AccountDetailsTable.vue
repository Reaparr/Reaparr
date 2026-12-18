<template>
	<q-markup-table
		class="account-details-table ph-no-capture"
		:data-cy="cy"
		wrap-cells>
		<tbody>
			<tr>
				<td class="account-details-table__label">
					<QText :value="$t('components.account-token-validate-dialog.column.title')" />
				</td>
				<td data-cy="account-details-title">
					<QText :value="accountDialogStore.title || '-'" />
				</td>
			</tr>
			<tr>
				<td class="account-details-table__label">
					<QText :value="$t('components.account-token-validate-dialog.column.username')" />
				</td>
				<td data-cy="account-details-username">
					<QText :value="accountDialogStore.username || '-'" />
				</td>
			</tr>
			<tr>
				<td class="account-details-table__label">
					<QText :value="$t('components.account-token-validate-dialog.column.email')" />
				</td>
				<td data-cy="account-details-email">
					<QText :value="accountDialogStore.email || '-'" />
				</td>
			</tr>
			<tr v-if="showValidatedAt">
				<td class="account-details-table__label">
					<QText :value="$t('components.account-subscription.column.validated-at')" />
				</td>
				<td data-cy="account-details-validated-at">
					<QDateTime
						v-if="accountDialogStore.isValidated && accountDialogStore.validatedAt"
						short-date
						time
						:text="accountDialogStore.validatedAt" />
					<QText
						v-else
						:value="$t('general.commands.not-validated')" />
				</td>
			</tr>
			<tr>
				<td class="account-details-table__label">
					<QText :value="$t('components.account-subscription.column.pass')" />
				</td>
				<td data-cy="account-subscription-pass">
					<div
						v-if="loading"
						class="row items-center q-gutter-xs"
						data-cy="account-subscription-loading">
						<QSpinnerDots
							color="primary"
							size="20px"
							aria-hidden="true" />
						<QText :value="$t('components.account-subscription.loading')" />
					</div>
					<QGlowChip
						v-else
						size="sm"
						:color="passChip.color"
						:tooltip="passChip.tooltip"
						:value="passChip.value"
						:cy="`account-subscription-pass-chip-${passChip.cy}`" />
				</td>
			</tr>
			<tr>
				<td class="account-details-table__label">
					<QText :value="$t('components.account-subscription.column.status')" />
				</td>
				<td data-cy="account-subscription-status">
					<div
						v-if="loading"
						class="row items-center q-gutter-xs">
						<QSpinnerDots
							color="primary"
							size="20px"
							aria-hidden="true" />
						<QText :value="$t('components.account-subscription.loading')" />
					</div>
					<QText
						v-else
						:value="statusText" />
				</td>
			</tr>
			<tr v-if="!loading && planText">
				<td class="account-details-table__label">
					<QText :value="$t('components.account-subscription.column.plan')" />
				</td>
				<td data-cy="account-subscription-plan">
					<QText :value="planText" />
				</td>
			</tr>
			<tr v-if="!loading && accountDialogStore.subscribedAt">
				<td class="account-details-table__label">
					<QText :value="$t('components.account-subscription.column.subscribed-at')" />
				</td>
				<td data-cy="account-subscription-subscribed-at">
					<QDateTime
						short-date
						:text="accountDialogStore.subscribedAt" />
				</td>
			</tr>
		</tbody>
	</q-markup-table>
</template>

<script setup lang="ts">
import { useAccountDialogStore } from '@store';

withDefaults(defineProps<{
	loading?: boolean;
	showValidatedAt?: boolean;
	cy?: string;
}>(), {
	loading: false,
	showValidatedAt: false,
	cy: 'account-details-table',
});

const accountDialogStore = useAccountDialogStore();
const { getSubscriptionPassChip, getSubscriptionStatusText, getSubscriptionPlanText } = usePlexSubscriptionDisplay();

const passChip = computed(() => getSubscriptionPassChip(accountDialogStore));
const statusText = computed(() => getSubscriptionStatusText(accountDialogStore.subscriptionStatus));
const planText = computed(() => getSubscriptionPlanText(accountDialogStore));
</script>

<style lang="scss">
@use '@/assets/scss/variables.scss' as *;

.account-details-table {
  &__label {
    width: 35%;
    font-weight: 500;
  }
}
</style>
