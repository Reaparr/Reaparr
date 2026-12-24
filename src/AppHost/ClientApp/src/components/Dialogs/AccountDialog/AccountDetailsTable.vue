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
					<QGlowChip
						size="sm"
						:color="passChip.color"
						:value="passChip.value"
						:cy="`account-subscription-pass-chip-${passChip.cy}`" />
				</td>
			</tr>
		</tbody>
	</q-markup-table>
</template>

<script setup lang="ts">
import { useAccountDialogStore } from '@store';

withDefaults(defineProps<{
	showValidatedAt?: boolean;
	cy?: string;
}>(), {
	showValidatedAt: false,
	cy: 'account-details-table',
});

const accountDialogStore = useAccountDialogStore();
const { getSubscriptionPassChip } = usePlexSubscriptionDisplay();

const passChip = computed(() => getSubscriptionPassChip(accountDialogStore.subscriptionStatus));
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
